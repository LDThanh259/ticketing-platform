import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import EventDetailPage, { EventBookingPage } from './EventDetailPage';
import { SafeDescription } from './SafeDescription';

const realtime = vi.hoisted(() => ({ options: [] as Array<{ onChange: (change: { targetType: 'Bucket' | 'Seat'; targetId: string; newStatus: string; availableCount?: number | null; version: number }) => void }> }));
// Trang dùng `useAuth()` chỉ để biết có cần đăng nhập trước khi giữ chỗ; các test
// này tập trung vào render nên giả lập session thay vì bọc AuthProvider.
vi.mock('../shared/auth', () => ({ useAuth: () => ({ isAuthenticated: true }) }));
vi.mock('../map/VenueSeatingMapView', () => ({ default: () => <p>Public map geometry</p> }));
vi.mock('../shared/realtime/availabilityRealtime', () => ({ createAvailabilityRealtime: (options: { onChange: (change: { targetType: 'Bucket' | 'Seat'; targetId: string; newStatus: string; availableCount?: number | null; version: number }) => void }) => { realtime.options.push(options); return { start: async () => { throw new Error('realtime unavailable in page tests'); }, stop: async () => undefined, switchShow: async () => undefined, resync: async () => undefined }; } }));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); realtime.options = []; });
const event = {
  id: 'public-event', title: 'Public concert', status: 2, mode: 0, venueId: 'venue',
  startAt: '2026-10-01T10:00:00Z', endAt: '2026-10-01T12:00:00Z',
  shows: [{ id: 'show', status: 0, startAt: '2026-10-01T10:00:00Z', endAt: '2026-10-01T12:00:00Z',
    ticketTypes: [{ id: 'ticket', name: 'Standard', price: 100, status: 0, minPerOrder: 1, maxPerOrder: 4 }] }],
  categories: [{ slug: 'live-music', name: 'Nhạc sống' }],
};
function response(data: unknown, status = 200) {
  return new Response(JSON.stringify({ success: status === 200, data }), { status, headers: { 'Content-Type': 'application/json' } });
}
function Controls() { const navigate = useNavigate(); return <button onClick={() => navigate('/event/next')}>Next event</button>; }
function open(initialEntry = '/event/public-event') {
  return render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <Controls />
      <Routes>
        <Route path="/event/:id" element={<EventDetailPage />} />
        <Route path="/event/:id/booking" element={<EventBookingPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

it('renders the event venue snapshot without reading the shared venue', async () => {
  const fetch = vi.fn(async (url: string) => url.includes('/events/')
    ? response({ ...event, venueSnapshot: { id: 'venue', name: 'Original Hall', addressDetail: 'Original address' } })
    : response(null, 404));
  vi.stubGlobal('fetch', fetch);
  open();
  expect((await screen.findAllByText('Original Hall')).length).toBeGreaterThan(0);
  expect(fetch.mock.calls.some(([url]) => url.includes('/catalog/venues/'))).toBe(false);
});

it('renders the public DTO without organizer ID; optional reads cannot hide tickets', async () => {
  const fetch = vi.fn(async (url: string) => url.includes('/events/') ? response(event) : response(null, 404));
  vi.stubGlobal('fetch', fetch);
  open();
  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
  expect(screen.getByText('Nhạc sống')).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Standard' })).toBeInTheDocument();
  expect(screen.getAllByText(/100\s*₫/)).toHaveLength(2);
  expect(screen.getByText('Ban tổ chức đang cập nhật')).toBeInTheDocument();
  // Chưa có snapshot tồn kho nên chưa hiện CTA mua vé.
  expect(screen.queryByRole('button', { name: 'Mua vé ngay' })).not.toBeInTheDocument();
  // Sơ đồ ghế đã được ẩn trên trang chi tiết sự kiện cho tất cả sự kiện
  expect(screen.queryByRole('heading', { name: 'Sơ đồ địa điểm' })).not.toBeInTheDocument();
  expect(screen.queryByText(/Sơ đồ chưa có/)).not.toBeInTheDocument();
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/map/venues/venue'))).toBe(false);
});

it('renders the assigned immutable map for the selected show', async () => {
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/availability')) return response({ showId: 'show', snapshotVersion: 1, serverTime: '2026-10-01T10:00:00Z', seats: [], buckets: [] });
    if (url.endsWith('/api/catalog/shows/show/map')) return response({
      venueId: 'venue', sections: [{ id: 'section-public', name: 'A', type: 0, points: [], gaCapacity: 10, seatCount: 0, rows: [] }],
    });
    return url.includes('/events/') ? response(event) : response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open('/event/public-event/booking');

  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
  await vi.waitFor(() => expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/map'))).toBe(true));
  await act(async () => { await new Promise<void>((resolve) => window.setTimeout(resolve, 50)); });
  expect(await screen.findByText('Public map geometry')).toBeInTheDocument();
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/map'))).toBe(true);
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/legacy-map'))).toBe(false);
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/map/versions/map-version-public'))).toBe(false);
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/map/venues/venue'))).toBe(false);
});

it('falls back to the explicit legacy/unassigned map after snapshot 404 and labels its mutable semantics', async () => {
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/availability')) return response({ showId: 'show', snapshotVersion: 1, serverTime: '2026-10-01T10:00:00Z', seats: [], buckets: [] });
    if (url.endsWith('/api/catalog/shows/show/legacy-map')) return response({
      venueId: 'venue', sections: [{ id: 'section-legacy', name: 'Legacy A', type: 0, points: [], gaCapacity: 10, seatCount: 0, rows: [] }],
    });
    if (url.endsWith('/api/catalog/shows/show/map')) return response(null, 404);
    return url.includes('/events/') ? response(event) : response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open('/event/public-event/booking');

  await vi.waitFor(() => expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/legacy-map'))).toBe(true));
  await act(async () => { await new Promise<void>((resolve) => window.setTimeout(resolve, 50)); });
  expect(await screen.findByText('Public map geometry')).toBeInTheDocument();
  expect(screen.getByText(/bản trực tiếp.*không phải ảnh chụp bất biến/i)).toBeInTheDocument();
  expect(screen.getByText(/legacy\/chưa gán.*không giới hạn theo tuổi sự kiện/i)).toBeInTheDocument();
  const urls = fetch.mock.calls.map(([url]) => url);
  const snapshotIndex = urls.findIndex((url) => url.endsWith('/api/catalog/shows/show/map'));
  const legacyIndex = urls.findIndex((url) => url.endsWith('/api/catalog/shows/show/legacy-map'));
  expect(snapshotIndex).toBeGreaterThanOrEqual(0);
  expect(legacyIndex).toBeGreaterThan(snapshotIndex);
  expect(fetch).toHaveBeenCalledWith(
    expect.stringMatching(/\/api\/catalog\/shows\/show\/legacy-map$/),
    expect.objectContaining({ cache: 'no-store' }),
  );
});

it('does not use the legacy path when the immutable snapshot request fails', async () => {
  let resolveSnapshot!: (value: Response) => void;
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/api/catalog/shows/show/map')) {
      return new Promise<Response>((resolve) => { resolveSnapshot = resolve; });
    }
    if (url.endsWith('/api/catalog/shows/show/legacy-map')) return response({
      venueId: 'venue', sections: [{ id: 'section-legacy', name: 'Legacy A', type: 0, points: [], gaCapacity: 10, seatCount: 0, rows: [] }],
    });
    return url.includes('/events/') ? response(event) : response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open('/event/public-event/booking');

  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
  await vi.waitFor(() => expect(resolveSnapshot).toBeTypeOf('function'));
  await act(async () => { resolveSnapshot(response(null, 500)); });

  expect(await screen.findByText(/Sơ đồ chưa có/)).toBeInTheDocument();
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/legacy-map'))).toBe(false);
});

it('ignores a deferred legacy response after the event changes', async () => {
  let resolveLegacy!: (value: Response) => void;
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/events/next')) return response({ ...event, id: 'next-event', title: 'Next concert', mode: 1, venueId: null });
    if (url.endsWith('/api/catalog/shows/show/legacy-map')) {
      return new Promise<Response>((resolve) => { resolveLegacy = resolve; });
    }
    if (url.endsWith('/api/catalog/shows/show/map')) return response(null, 404);
    return url.includes('/events/') ? response(event) : response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open('/event/public-event/booking');

  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
  await vi.waitFor(() => expect(resolveLegacy).toBeTypeOf('function'));
  fireEvent.click(screen.getByRole('button', { name: 'Next event' }));
  expect(await screen.findByRole('heading', { name: 'Next concert' })).toBeInTheDocument();
  await act(async () => { resolveLegacy(response({ venueId: 'venue', sections: [] })); });

  expect(screen.queryByText('Public map geometry')).not.toBeInTheDocument();
  expect(screen.queryByText(/bản trực tiếp/)).not.toBeInTheDocument();
});

it('loads availability for the selected show, clamps GA quantity after stock changes and enforces order limits', async () => {
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/availability')) return response({ showId: 'show', snapshotVersion: 8, serverTime: '2026-10-01T10:00:00Z', seats: [], buckets: [{ id: 'bucket-id', ticketTypeId: 'ticket', version: 1, available: 2 }] });
    if (url.includes('/events/')) return response({ ...event, shows: [{ ...event.shows[0], ticketTypes: [{ ...event.shows[0].ticketTypes[0], status: 1, maxPerOrder: 4 }] }] });
    return response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open();
  expect(await screen.findByText(/phiên bản 8/)).toBeInTheDocument();
  expect(screen.getByText('Còn 2 vé')).toBeInTheDocument();
  const add = screen.getByRole('button', { name: 'Tăng Standard' });
  expect(add).toBeEnabled();
  fireEvent.click(add);
  fireEvent.click(add);
  expect(screen.getByText('2', { selector: 'span' })).toBeInTheDocument();
  act(() => realtime.options[realtime.options.length - 1]?.onChange({ targetType: 'Bucket', targetId: 'bucket-id', newStatus: 'Available', availableCount: 1, version: 2 }));
  expect(screen.getByText('1', { selector: 'span' })).toBeInTheDocument();
  expect(add).toBeDisabled();
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/inventory/shows/show/availability'))).toBe(true);
});

it('discards old-show availability selections when selectedShow changes', async () => {
  const secondShow = { ...event.shows[0], id: 'show-2', ticketTypes: [{ ...event.shows[0].ticketTypes[0], status: 1, maxPerOrder: 4 }] };
  const fetch = vi.fn(async (url: string) => {
    if (url.endsWith('/availability')) {
      const showId = url.includes('/show-2/') ? 'show-2' : 'show';
      return response({ showId, snapshotVersion: 1, serverTime: '2026-10-01T10:00:00Z', seats: [], buckets: [{ id: `bucket-${showId}`, ticketTypeId: 'ticket', version: 1, available: 4 }] });
    }
    if (url.includes('/events/')) return response({ ...event, shows: [...event.shows, secondShow].map((show) => ({ ...show, ticketTypes: [{ ...show.ticketTypes[0], status: 1, maxPerOrder: 4 }] })) });
    return response(null, 404);
  });
  vi.stubGlobal('fetch', fetch);
  open();
  const add = await screen.findByRole('button', { name: 'Tăng Standard' });
  fireEvent.click(add);
  expect(screen.getByText('1', { selector: 'span' })).toBeInTheDocument();
  fireEvent.change(screen.getByRole('combobox', { name: 'Suất diễn' }), { target: { value: 'show-2' } });
  expect(await screen.findByText(/phiên bản 1/)).toBeInTheDocument();
  expect(screen.getByText('0', { selector: 'span' })).toBeInTheDocument();
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/shows/show-2/availability'))).toBe(true);
});

it('shows media placeholders when anonymous media delivery fails or is absent', async () => {
  vi.stubGlobal('fetch', vi.fn(async () => response({ ...event, bannerMediaId: 'banner' })));
  open();
  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
  const poster = screen.getByRole('img', { name: 'Public concert' });
  expect(poster.tagName).toBe('IMG');
  fireEvent.error(poster);
  expect(screen.getByRole('img', { name: 'Public concert' })).toHaveTextContent('🎟️');
});

it.each([404, 200])('shows distinct not-found for missing or non-public event (%s)', async (status) => {
  vi.stubGlobal('fetch', vi.fn(async () => response({ ...event, status: 0 }, status)));
  open();
  expect(await screen.findByRole('heading', { name: /404/ })).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Quay lại danh sách' })).not.toBeInTheDocument();
  expect(screen.queryByText('Public concert')).not.toBeInTheDocument();
});

it('keeps API failure separate from 404 and retries without leaking server errors', async () => {
  const fetch = vi.fn().mockResolvedValueOnce(response(null, 500)).mockImplementation(async () => response({ ...event, venueId: null }));
  vi.stubGlobal('fetch', fetch);
  open();
  fireEvent.click(await screen.findByRole('button', { name: 'Thử lại' }));
  expect(await screen.findByRole('heading', { name: 'Public concert' })).toBeInTheDocument();
});

it('renders description from the API with formatting but no untrusted DOM attributes', async () => {
  // Inert markers test the allowlist, not executable exploit code.
  const description = '<p id="internal-marker" style="color:red" onclick="marker"><strong>API description</strong><a href="/untrusted">link text</a><iframe title="untrusted"></iframe><script type="application/json">{"marker":true}</script></p>';
  vi.stubGlobal('fetch', vi.fn(async () => response({ ...event, venueId: null, description, organizerId: 'private-actor', bankAccountNumber: 'private-bank' })));
  const view = open();
  expect(await screen.findByText('API description')).toHaveProperty('tagName', 'STRONG');
  expect(view.container.querySelector('script, iframe, [onclick], [style], #internal-marker')).toBeNull();
  expect(view.container.querySelector('a[href="/untrusted"]')).toBeNull();
  expect(view.container).not.toHaveTextContent('private-actor');
  expect(view.container).not.toHaveTextContent('private-bank');
});

it('allowlists descriptions independently of backend/editor sanitization', () => {
  const view = render(<SafeDescription value={'<h2>Heading</h2><p>Text<br>next <em>emphasis</em></p><svg><text>discard</text></svg><img src="/marker" onerror="marker"><object>discard</object>'} />);
  expect(screen.getByRole('heading', { name: 'Heading' })).toBeInTheDocument();
  expect(view.container.querySelector('svg, img, object, [onerror]')).toBeNull();
  expect(view.container).not.toHaveTextContent('discard');
});

it('does not apply stale optional venue responses after event ID changes', async () => {
  let resolveVenue!: (value: Response) => void;
  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url.includes('/venues/venue') && url.includes('/catalog/')) return new Promise<Response>((resolve) => { resolveVenue = resolve; });
    if (url.endsWith('/events/next')) return Promise.resolve(response({ ...event, title: 'Next concert', venueId: null }));
    return Promise.resolve(url.includes('/events/') ? response(event) : response(null, 404));
  }));
  open();
  await screen.findByRole('heading', { name: 'Public concert' });
  fireEvent.click(screen.getByRole('button', { name: 'Next event' }));
  await screen.findByRole('heading', { name: 'Next concert' });
  await act(async () => resolveVenue(response({ id: 'venue', name: 'Old venue' })));
  expect(screen.queryByText(/Old venue/)).not.toBeInTheDocument();
});
