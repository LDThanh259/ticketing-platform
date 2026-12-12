import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import EventDetailPage, { EventBookingPage } from './EventDetailPage';
import { SafeDescription } from './SafeDescription';
import { formatEventTimeRange } from './catalogUtils';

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
  // Sơ đồ đã chuyển sang màn booking: màn chi tiết không gọi /map hay /legacy-map.
  await act(async () => { await new Promise<void>((resolve) => window.setTimeout(resolve, 50)); });
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/map'))).toBe(false);
  expect(fetch.mock.calls.some(([url]) => url.endsWith('/api/catalog/shows/show/legacy-map'))).toBe(false);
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

it('falls back to the explicit legacy/unassigned map after snapshot 404', async () => {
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
  // Không còn dải cảnh báo "legacy/chưa gán": bản đồ dự phòng vẫn dùng nhưng không
  // dán nhãn kỹ thuật lên màn hình khách.
  expect(screen.queryByText(/tương thích legacy/i)).not.toBeInTheDocument();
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

// Đã bỏ 2 test về sơ đồ ghế + tồn kho trên /event/:id (clamp số lượng GA, bỏ lựa
// chọn khi đổi suất diễn): section đó bị ẩn có chủ ý, xem comment trong
// EventDetailPage.tsx. Luồng tương tự hiện chạy ở /event/:id/booking.

it('does not show expand toggle for short descriptions', async () => {
  const fetch = vi.fn(async () => response({ ...event, description: '<p>Ngắn gọn.</p>' }));
  vi.stubGlobal('fetch', fetch);
  open();
  expect(await screen.findByText('Ngắn gọn.')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: /Xem thêm/ })).not.toBeInTheDocument();
});

it('expands and collapses long descriptions', async () => {
  // jsdom không có layout thật: ép scrollHeight/lineHeight để mô tả dài bị coi là tràn.
  const original = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollHeight');
  Object.defineProperty(HTMLElement.prototype, 'scrollHeight', { configurable: true, get: () => 1000 });
  const originalGetComputedStyle = window.getComputedStyle;
  window.getComputedStyle = ((el: Element) => el instanceof HTMLElement && el.innerHTML.includes('Dòng mô tả') ? { lineHeight: '20px' } as CSSStyleDeclaration : originalGetComputedStyle(el)) as typeof window.getComputedStyle;
  const longDescription = `<p>${Array.from({ length: 30 }, (_, i) => `Dòng mô tả ${i + 1}`).join('<br>')}</p>`;
  const fetch = vi.fn(async () => response({ ...event, description: longDescription }));
  vi.stubGlobal('fetch', fetch);
  try {
    open();
    const toggle = await screen.findByRole('button', { name: /Xem thêm/ });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    fireEvent.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: /Thu gọn/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Thu gọn/ }));
    expect(screen.getByRole('button', { name: /Xem thêm/ })).toHaveAttribute('aria-expanded', 'false');
  } finally {
    window.getComputedStyle = originalGetComputedStyle;
    if (original) Object.defineProperty(HTMLElement.prototype, 'scrollHeight', original);
    else delete (HTMLElement.prototype as { scrollHeight?: number }).scrollHeight;
  }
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

it('orders shows ongoing/upcoming/past and ticket types by ascending price', async () => {
  const now = Date.now();
  const iso = (offsetMs: number) => new Date(now + offsetMs).toISOString();
  const hour = 60 * 60 * 1000;
  const day = 24 * hour;
  const makeShow = (id: string, status: number, startMs: number, endMs: number) => ({
    id, status, startAt: iso(startMs), endAt: iso(endMs),
    ticketTypes: [
      { id: `${id}-vip`, name: 'VIP', price: 500000, status: 1, minPerOrder: 1, maxPerOrder: 4 },
      { id: `${id}-standard`, name: 'Standard', price: 200000, status: 1, minPerOrder: 1, maxPerOrder: 4 },
      { id: `${id}-early`, name: 'Early bird', price: 100000, status: 1, minPerOrder: 1, maxPerOrder: 4 },
    ],
  });
  // Payload cố tình sai thứ tự: đã qua ở đầu, sắp diễn ra ở giữa.
  const unordered = {
    ...event,
    shows: [
      makeShow('past-recent', 2, -day, -day + 2 * hour),
      makeShow('upcoming-far', 0, 3 * day, 3 * day + 2 * hour),
      makeShow('live-scheduled', 0, -hour, 2 * hour),
      makeShow('upcoming-near', 0, day, day + 2 * hour),
      makeShow('past-older', 2, -5 * day, -5 * day + 2 * hour),
    ],
  };
  const fetch = vi.fn(async (url: string) => url.includes('/events/') ? response(unordered) : response(null, 404));
  vi.stubGlobal('fetch', fetch);
  open();

  await screen.findByRole('heading', { name: 'Public concert' });
  const select = await screen.findByLabelText('Suất diễn');
  const optionTexts = Array.from((select as HTMLSelectElement).options).map((option) => option.textContent);
  expect(select).toHaveValue('live-scheduled');
  expect(optionTexts).toEqual([
    formatEventTimeRange(iso(-hour), iso(2 * hour)),
    formatEventTimeRange(iso(day), iso(day + 2 * hour)),
    formatEventTimeRange(iso(3 * day), iso(3 * day + 2 * hour)),
    formatEventTimeRange(iso(-day), iso(-day + 2 * hour)),
    formatEventTimeRange(iso(-5 * day), iso(-5 * day + 2 * hour)),
  ]);

  // Vé của suất đang chọn sắp theo giá tăng dần.
  const ticketHeadings = ['Early bird', 'Standard', 'VIP'].map((name) => screen.getByRole('heading', { name }));
  expect(ticketHeadings[0].compareDocumentPosition(ticketHeadings[2]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(ticketHeadings[1].compareDocumentPosition(ticketHeadings[2]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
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
