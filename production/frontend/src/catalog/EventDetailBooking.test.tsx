import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import EventDetailPage, { EventBookingPage } from './EventDetailPage';
import { checkoutStorage } from '../checkout/checkoutStorage';

// Trang công khai dùng `useAuth()`; chỉ cần hai trạng thái phiên này cho flow mua vé.
const auth = vi.hoisted(() => ({ authenticated: true }));
vi.mock('../shared/auth', () => ({ useAuth: () => ({ isAuthenticated: auth.authenticated }) }));

vi.mock('../map/VenueSeatingMapView', () => ({
  default: ({ selectedInventoryUnitIds }: { selectedInventoryUnitIds: string[] }) => (
    <button type="button" onClick={() => document.dispatchEvent(new CustomEvent('pick-seat', { detail: selectedInventoryUnitIds }))}>
      Public map geometry
    </button>
  ),
}));
vi.mock('../shared/realtime/availabilityRealtime', () => ({
  createAvailabilityRealtime: () => ({
    start: async () => { throw new Error('realtime unavailable in page tests'); },
    stop: async () => undefined,
    switchShow: async () => undefined,
    resync: async () => undefined,
  }),
}));

afterEach(() => { cleanup(); vi.unstubAllGlobals(); auth.authenticated = true; });

const EVENT = {
  id: 'public-event', title: 'Public concert', status: 2, mode: 0, venueId: 'venue',
  startAt: '2030-10-01T10:00:00Z', endAt: '2030-10-01T12:00:00Z',
  shows: [{
    id: 'show', status: 0, startAt: '2030-10-01T10:00:00Z', endAt: '2030-10-01T12:00:00Z',
    ticketTypes: [{ id: 'ticket', name: 'Standard', price: 100, status: 1, minPerOrder: 1, maxPerOrder: 4 }],
  }],
  categories: [{ slug: 'live-music', name: 'Nhạc sống' }],
};
const AVAILABILITY = {
  showId: 'show', snapshotVersion: 4, serverTime: '2030-10-01T10:00:00Z',
  seats: [{ id: 'unit-a1', ticketTypeId: 'ticket', seatDefinitionId: 'sd-1', status: 0, version: 1, rowLabel: 'A', seatNumber: '1' }],
  buckets: [{ id: 'bucket-ga', ticketTypeId: 'ticket', version: 1, available: 3 }],
};

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, extra: Record<string, unknown>) =>
  new Response(JSON.stringify({ status, message: 'conflict', correlationId: 'c1', ...extra }), {
    status, headers: { 'Content-Type': 'application/problem+json' },
  });

type FetchImpl = (url: string, init?: RequestInit) => Promise<Response>;
/** Mock đang active — mỗi test tự stub để assert đúng vào lời gọi của mình. */
let fetchMock = vi.fn<FetchImpl>();

function stubFetch(impl: FetchImpl) {
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  fetchMock = vi.fn<FetchImpl>(impl);
  vi.stubGlobal('fetch', fetchMock);
}

const happyPath: FetchImpl = async (url) => {
  if (url.endsWith('/availability')) return raw(AVAILABILITY);
  if (url.endsWith('/api/booking/holds')) {
    return raw({ holdId: 'hold-1', expiresAt: '2030-10-01T10:15:00Z', serverTime: '2030-10-01T10:00:00Z' }, 201);
  }
  if (url.includes('/events/')) return raw({ success: true, data: EVENT });
  return raw(null, 404);
};

let currentPath = '';
let currentSearch = '';
function LocationProbe() {
  const location = useLocation();
  currentPath = location.pathname;
  currentSearch = location.search;
  return null;
}
function open(path = '/event/public-event/booking') {
  currentPath = '';
  currentSearch = '';
  return render(
    <MemoryRouter initialEntries={[path]}>
      <LocationProbe />
      <Routes>
        <Route path="/event/:id" element={<EventDetailPage />} />
        <Route path="/event/:id/booking" element={<EventBookingPage />} />
        <Route path="/auth" element={<p>Sign in</p>} />
        <Route path="/checkout/:holdId" element={<p>Checkout</p>} />
      </Routes>
    </MemoryRouter>,
  );
}

const holdCalls = () => fetchMock.mock.calls.filter(([url]) => String(url).endsWith('/api/booking/holds'));
const bodyOf = (call: unknown[]) => JSON.parse(String((call[1] as RequestInit).body));
const keyOf = (call: unknown[]) => new Headers((call[1] as RequestInit).headers).get('Idempotency-Key');

/** Chọn 1 vé GA để có lựa chọn hợp lệ rồi bấm CTA. */
async function selectGaAndBuy() {
  fireEvent.click(await screen.findByRole('button', { name: 'Tăng Standard' }));
  fireEvent.click(screen.getByRole('button', { name: 'Giữ vé và tiếp tục thanh toán' }));
}

it('creates a real hold from the GA selection and navigates to checkout', async () => {
  stubFetch(happyPath);
  open();

  await selectGaAndBuy();
  await waitFor(() => expect(currentPath).toBe('/checkout/hold-1'));

  expect(bodyOf(holdCalls()[0])).toEqual({ showId: 'show', seats: [], gaItems: [{ bucketId: 'bucket-ga', quantity: 1 }] });
  expect(keyOf(holdCalls()[0])).toBeTruthy();
  // Chỉ lưu resource id để khôi phục — không PII buyer.
  expect(checkoutStorage.hold()).toEqual({ holdId: 'hold-1', showId: 'show', eventId: 'public-event' });
});

it('never creates a hold for an empty selection', async () => {
  stubFetch(happyPath);
  open();
  await screen.findByRole('button', { name: 'Tăng Standard' });

  const cta = screen.getByRole('button', { name: 'Vui lòng chọn vé' });
  expect(cta).toBeDisabled();
  fireEvent.click(cta);
  expect(holdCalls()).toHaveLength(0);
});

it('sends the buyer through the auth flow instead of holding a ticket unauthenticated', async () => {
  stubFetch(happyPath);
  auth.authenticated = false;
  open();
  fireEvent.click(await screen.findByRole('button', { name: 'Tăng Standard' }));
  fireEvent.click(screen.getByRole('button', { name: 'Giữ vé và tiếp tục thanh toán' }));

  expect(holdCalls()).toHaveLength(0);
  // Chuyển tới /auth kèm đường dẫn quay lại, chưa tạo hold.
  await waitFor(() => expect(currentPath).toBe('/auth'));
  expect(currentSearch).toBe('?redirect=%2Fevent%2Fpublic-event%2Fbooking');
});

it('reports an availability conflict and reuses the key only while the payload is unchanged', async () => {
  let attempt = 0;
  stubFetch(async (url) => {
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.endsWith('/api/booking/holds')) {
      attempt += 1;
      return attempt === 1
        ? problem(409, { errorCode: 'INVENTORY_UNAVAILABLE' })
        : raw({ holdId: 'hold-1', expiresAt: '2030-10-01T10:15:00Z', serverTime: '2030-10-01T10:00:00Z' }, 201);
    }
    if (url.includes('/events/')) return raw({ success: true, data: EVENT });
    return raw(null, 404);
  });
  open();

  fireEvent.click(await screen.findByRole('button', { name: 'Tăng Standard' }));
  const cta = screen.getByRole('button', { name: 'Giữ vé và tiếp tục thanh toán' });
  fireEvent.click(cta);
  // Thông báo lỗi xuất hiện ở cả dòng giải thích dưới CTA và khối cảnh báo.
  expect((await screen.findAllByText(/Vé vừa được người khác giữ/)).length).toBeGreaterThan(0);
  // Vẫn ở trang sự kiện: hold thất bại thì không được điều hướng đi nơi khác.
  expect(currentPath).toBe('/event/public-event/booking');

  fireEvent.click(cta);
  await waitFor(() => expect(currentPath).toBe('/checkout/hold-1'));
  const calls = holdCalls();
  expect(calls).toHaveLength(2);
  // Payload không đổi ⇒ cùng key để server xử lý idempotent, không giữ chỗ trùng.
  expect(keyOf(calls[1])).toBe(keyOf(calls[0]));
});

it('sends the buyer to login when the session expires between selection and hold', async () => {
  stubFetch(async (url) => {
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.endsWith('/api/booking/holds')) return raw({ detail: 'unauthorized' }, 401);
    if (url.includes('/events/')) return raw({ success: true, data: EVENT });
    return raw(null, 404);
  });
  open();

  fireEvent.click(await screen.findByRole('button', { name: 'Tăng Standard' }));
  fireEvent.click(screen.getByRole('button', { name: 'Giữ vé và tiếp tục thanh toán' }));

  await waitFor(() => expect(currentPath).toBe('/auth'));
  expect(currentSearch).toBe('?redirect=%2Fevent%2Fpublic-event%2Fbooking');
});

it('allows opening the booking page but blocks checkout when availability failed to load', async () => {
  stubFetch(async (url) => {
    if (url.endsWith('/availability')) return raw({ error: 'boom' }, 500);
    if (url.includes('/events/')) return raw({ success: true, data: EVENT });
    return raw(null, 404);
  });
  open('/event/public-event');

  expect(await screen.findByText(/Không tải được tồn vé/)).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Chọn vé' }));
  await waitFor(() => expect(currentPath).toBe('/event/public-event/booking'));
  expect(await screen.findByText(/Không thể xác nhận tình trạng ghế hiện tại/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Vui lòng chọn vé' })).toBeDisabled();
  expect(holdCalls()).toHaveLength(0);
});

it('blocks ticket selection until inventory is provisioned for the ticket type', async () => {
  stubFetch(async (url) => {
    if (url.endsWith('/availability')) return raw({ showId: 'show', snapshotVersion: 1, serverTime: '2030-10-01T10:00:00Z', seats: [], buckets: [] });
    if (url.includes('/events/')) return raw({ success: true, data: EVENT });
    return raw(null, 404);
  });
  open('/event/public-event');

  expect(await screen.findByText(/Tồn kho cập nhật lúc/)).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Chọn vé' }));
  await waitFor(() => expect(currentPath).toBe('/event/public-event/booking'));
  expect(await screen.findByRole('button', { name: 'Tăng Standard' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Vui lòng chọn vé' })).toBeDisabled();
  expect(holdCalls()).toHaveLength(0);
});
