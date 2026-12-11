import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import CatalogPage from './CatalogPage';
import type { PublicEventDto } from '../shared/catalogApi';

const fetchStub = vi.fn<typeof fetch>();
let triggerIntersect: (() => void) | undefined;
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return { id: 'one', title: 'API concert', categorySlug: 'live-music', categoryName: 'Nhạc sống', mode: 1, startAt: '2026-08-28T13:00:00Z',
    endAt: '2026-08-28T15:00:00Z', status: 2, shows: [], ...overrides };
}
function events(count: number) {
  return Array.from({ length: count }, (_, i) => event({ id: `${i + 1}`, title: `Event ${i + 1}` }));
}
function respond(list: PublicEventDto[], page = 1, pageSize = list.length || 1, totalCount = list.length) {
  return new Response(JSON.stringify({ success: true, data: {
    items: list, totalCount, pageNumber: page, pageSize,
    totalPages: Math.max(1, Math.ceil(totalCount / pageSize)),
    hasNext: page * pageSize < totalCount, hasPrevious: page > 1,
  } }), { headers: { 'Content-Type': 'application/json' } });
}
function Probe() {
  const location = useLocation();
  const navigate = useNavigate();
  return <><div data-testid="url">{location.pathname}{location.search}</div>
    <button onClick={() => navigate(-1)}>History back</button></>;
}
function mount(url = '/catalog') {
  return render(<MemoryRouter initialEntries={[url]}><Probe /><CatalogPage /></MemoryRouter>);
}
function url() { return new URL(screen.getByTestId('url').textContent!, 'http://localhost'); }
beforeEach(() => {
  fetchStub.mockReset();
  triggerIntersect = undefined;
  vi.stubGlobal('fetch', fetchStub);
  vi.stubGlobal('IntersectionObserver', class {
    constructor(callback: IntersectionObserverCallback) {
      triggerIntersect = () => callback([{ isIntersecting: true } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
    }
    observe() {}
    disconnect() {}
  });
});
afterEach(() => vi.unstubAllGlobals());

it('loads the real unqueried API, pages via URL, and restores back/reload state', async () => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const page = Number(url.searchParams.get('page') ?? 1);
    const pageSize = Number(url.searchParams.get('pageSize') ?? 12);
    return respond(events(5).slice((page - 1) * pageSize, page * pageSize), page, pageSize, 5);
  });
  const view = mount('/catalog?pageSize=2');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(2);
  expect(screen.queryByText('Event 3')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  expect(url().searchParams.get('page')).toBe('2');
  expect(await screen.findByText('Event 3')).toBeInTheDocument();
  const savedUrl = url().pathname + url().search;
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(url().searchParams.has('page')).toBe(false);
  // Quay lại trang đã tải: giữ nguyên danh sách đã có, không gọi API lần nữa
  // (fetch lại sẽ thay cả danh sách bằng đúng trang 1 — đúng lỗi người dùng gặp).
  expect(screen.getByText('Event 3')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(2);
  expect(fetchStub.mock.calls[0][0]).toMatch(/\/api\/catalog\/events\?/);
  view.unmount();
  mount(savedUrl);
  expect(await screen.findByText('Event 3')).toBeInTheDocument();
  // Sau remount (reload/back từ chi tiết), các trang trước trang đích phải còn
  // hiển thị khi lướt lên đầu — preload 1..page thay vì chỉ tải trang đích.
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual(['Event 1', 'Event 2', 'Event 3', 'Event 4']);
});

it.each([
  ['Tìm kiếm', 'Event 1', 'q'], ['Danh mục', 'live-music', 'category'],
  ['Từ ngày (UTC)', '2026-08-01', 'from'], ['Đến ngày (UTC)', '2026-08-31', 'to'],
  ['Số sự kiện mỗi trang', '3', 'pageSize'],
])('resets pagination and persists changes to %s', async (label, value, key) => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const page = Number(url.searchParams.get('page') ?? 1);
    const pageSize = Number(url.searchParams.get('pageSize') ?? 12);
    return respond(events(5).slice((page - 1) * pageSize, page * pageSize), page, pageSize, 5);
  });
  mount('/catalog?page=2&pageSize=2');
  await screen.findByText('Event 3');
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
  expect(url().searchParams.get(key)).toBe(value);
  expect(url().searchParams.get('page')).toBe('1');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  // Mount ?page=2 preload trang 1+2 (2 call), đổi filter về trang 1 thêm 1 call.
  expect(fetchStub).toHaveBeenCalledTimes(3);
});

it.each([['999', 100], ['0', 1], ['-4', 1], ['2.5', 12], ['oops', 12]])(
  'normalizes pageSize=%s and out-of-range pages', async (raw, size) => {
    // Mount ?page=999 preload tuần tự tới 10 trang đầu: mỗi lượt tải cần Response mới
    // (body stream chỉ đọc được một lần).
    fetchStub.mockImplementation(async () => respond([], 1, size, 5));
    mount(`/catalog?pageSize=${raw}&page=999`);
    await waitFor(() => expect(url().searchParams.get('pageSize')).toBe(String(size)));
    expect(url().searchParams.get('page')).toBe(String(Math.ceil(5 / size)));
    expect(screen.getByLabelText('Số sự kiện mỗi trang')).toHaveValue(size);
    expect(screen.queryByRole('button', { name: 'Trang sau' })).not.toBeInTheDocument();
  },
);

it('combines URL q/category/from/to with inclusive UTC start-day boundaries', async () => {
  fetchStub.mockResolvedValueOnce(respond([
    event({ id: 'first', title: 'Match first', startAt: '2026-08-01T00:00:00Z' }),
    event({ id: 'last', title: 'Match last', startAt: '2026-08-31T23:59:59.999Z', status: 3 }),
  ], 1, 12, 2));
  mount('/catalog?q=MATCH&category=live-music&from=2026-08-01&to=2026-08-31');
  await screen.findByText('Match first');
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual(['Match last', 'Match first']);
  expect(screen.getByLabelText('Từ ngày (UTC)')).toHaveAttribute('type', 'date');
  expect(screen.getByLabelText('Đến ngày (UTC)')).toHaveValue('2026-08-31');
});

it.each([
  ['/catalog?featured=true', 'featured', 'true', 'Sự kiện · Sự kiện đặc biệt'],
  ['/catalog?sort=trending', 'sort', 'trending', 'Sự kiện · Xu hướng'],
  ['/catalog?uncategorized=true', 'uncategorized', 'true', 'Sự kiện · Chưa phân loại'],
  ['/catalog?from=2026-08-29&to=2026-08-31', 'from', '2026-08-29', 'Sự kiện · Theo ngày đã chọn'],
])('passes semantic filter %s to the API and shows its heading', async (path, key, value, heading) => {
  fetchStub.mockResolvedValueOnce(respond([event()]));
  mount(path);
  expect(await screen.findByText('API concert')).toBeInTheDocument();
  const requestUrl = new URL(fetchStub.mock.calls[0][0] as string, 'http://localhost');
  expect(requestUrl.searchParams.get(key)).toBe(value);
  if (path.includes('to=')) expect(requestUrl.searchParams.get('to')).toBe('2026-08-31');
  expect(screen.getByRole('heading', { name: heading })).toBeInTheDocument();
});

it('clears semantic filters and categories when selecting a category', async () => {
  fetchStub.mockResolvedValue(respond([event()]));
  mount('/catalog?featured=true&sort=trending&uncategorized=true&categories=stage-art&page=2');
  await screen.findByText('API concert');
  fireEvent.change(screen.getByLabelText('Danh mục'), { target: { value: 'live-music' } });
  await waitFor(() => expect(url().searchParams.get('category')).toBe('live-music'));
  expect(url().searchParams.has('categories')).toBe(false);
  expect(url().searchParams.has('featured')).toBe(false);
  expect(url().searchParams.has('sort')).toBe(false);
  expect(url().searchParams.has('uncategorized')).toBe(false);
  expect(url().searchParams.get('page')).toBe('1');
  await waitFor(() => expect(fetchStub.mock.calls.length).toBeGreaterThanOrEqual(2));
  const nextRequest = fetchStub.mock.calls
    .map(([input]) => new URL(String(input), 'http://localhost'))
    .find((request) => request.searchParams.get('category') === 'live-music');
  expect(nextRequest).toBeDefined();
  expect(nextRequest?.searchParams.get('category')).toBe('live-music');
  expect(nextRequest?.searchParams.get('page')).toBe('1');
});

it('passes category slugs from URL to the public API and displays response names', async () => {
  fetchStub.mockResolvedValueOnce(respond([event({
    categories: [
      { slug: 'live-music', name: 'Nhạc sống' },
      { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' },
    ],
  })]));
  mount('/catalog?categories=live-music,stage-art');
  expect(await screen.findByText('API concert')).toBeInTheDocument();
  const requestUrl = new URL(fetchStub.mock.calls[0][0] as string, 'http://localhost');
  expect(requestUrl.searchParams.get('categories')).toBe('live-music,stage-art');
  expect(requestUrl.searchParams.has('categoryName')).toBe(false);
  expect(screen.getByRole('heading', { name: /Nhạc sống/ })).toBeInTheDocument();
});

it('filters ongoing events via ongoing=true and groups them separately', async () => {
  const now = Date.now();
  const iso = (ms: number) => new Date(ms).toISOString();
  fetchStub.mockImplementation(async (input) => {
    const requestUrl = new URL(String(input), 'http://localhost');
    expect(requestUrl.searchParams.get('ongoing')).toBe('true');
    return respond([
      event({
        id: 'live', title: 'Live now', status: 2,
        startAt: iso(now - 60_000), endAt: iso(now + 60_000),
        shows: [{ id: 'show-live', status: 1, startAt: iso(now - 60_000), endAt: iso(now + 60_000), ticketTypes: [] }],
      }),
    ]);
  });
  mount('/catalog?ongoing=true');
  expect(await screen.findByRole('heading', { name: 'Đang diễn ra' })).toBeInTheDocument();
  expect(screen.getByText('Live now')).toBeInTheDocument();
  expect(screen.getAllByText('Đang diễn ra').length).toBeGreaterThan(0);
  expect(screen.queryByRole('heading', { name: 'Sắp diễn ra' })).not.toBeInTheDocument();
});

it('toggles the ongoing filter from the catalog toolbar', async () => {
  fetchStub.mockImplementation(async (input) => {
    const requestUrl = new URL(String(input), 'http://localhost');
    const page = Number(requestUrl.searchParams.get('page') ?? 1);
    const pageSize = Number(requestUrl.searchParams.get('pageSize') ?? 12);
    return respond(events(5).slice((page - 1) * pageSize, page * pageSize), page, pageSize, 5);
  });
  mount('/catalog');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: /Đang diễn ra/ }));
  expect(url().searchParams.get('ongoing')).toBe('true');
  expect(url().searchParams.get('page')).toBe('1');
  fireEvent.click(screen.getByRole('button', { name: /Đang diễn ra/ }));
  expect(url().searchParams.get('ongoing')).toBeNull();
});

it('appends infinite-scroll pages and deduplicates event ids', async () => {
  fetchStub
    .mockResolvedValueOnce(respond([event({ id: 'one', title: 'Event 1' })], 1, 1, 2))
    .mockResolvedValueOnce(respond([
      event({ id: 'one', title: 'Event 1 updated' }),
      event({ id: 'two', title: 'Event 2' }),
    ], 2, 1, 2));
  mount('/catalog?pageSize=1');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  await act(async () => triggerIntersect?.());
  expect(await screen.findByText('Event 1 updated')).toBeInTheDocument();
  expect(await screen.findByText('Event 2')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(2);
  expect(fetchStub).toHaveBeenCalledTimes(2);
  expect(new URL(fetchStub.mock.calls[1][0] as string, 'http://localhost').searchParams.get('page')).toBe('2');
});

it.each(['from=2026-08-10&to=2026-08-01', 'from=2026-02-30', 'to=not-a-date'])(
  'rejects invalid URL dates: %s', async (query) => {
    fetchStub.mockResolvedValueOnce(respond(events(1)));
    mount(`/catalog?${query}`);
    expect(screen.getByRole('alert')).toHaveTextContent('Ngày không hợp lệ');
    expect(await screen.findByText('Chưa tìm thấy sự kiện phù hợp')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  },
);

it('uses server paging beyond the former client cap', async () => {
  fetchStub.mockImplementation(async (input) => {
    const requestUrl = new URL(String(input), 'http://localhost');
    const page = Number(requestUrl.searchParams.get('page') ?? 1);
    return respond([event({ id: String(100 + page), title: `Event ${100 + page}` })], page, 1, 501);
  });
  mount('/catalog?q=Event+501&page=6&pageSize=1');
  expect(await screen.findByText('Event 106')).toBeInTheDocument();
  // Deep-link ?page=6 preload tuần tự 1..6 để lướt lên thấy các trang trước.
  expect(await screen.findByText('Event 101')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(6);
  const pages = fetchStub.mock.calls.map(([input]) => new URL(String(input), 'http://localhost').searchParams.get('page'));
  expect(pages).toEqual(['1', '2', '3', '4', '5', '6']);
  expect(screen.queryByText(/500/)).not.toBeInTheDocument();
});

it('keeps already loaded pages when a later preload page fails', async () => {
  fetchStub
    .mockResolvedValueOnce(respond([event({ id: '1', title: 'Event 1' })], 1, 1, 3))
    .mockRejectedValueOnce(new Error('page 2 unavailable'));
  mount('/catalog?pageSize=1&page=2');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('Danh sách bên dưới vẫn còn'));
  expect(screen.getByText('Event 1')).toBeInTheDocument();
});

it('filters uncategorized events honestly and searches locations', async () => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const result = url.searchParams.get('q') === 'online'
      ? [event({ title: 'Music event' })]
      : [event({ id: 'none', title: 'No category', categorySlug: undefined, categoryName: undefined })];
    return respond(result);
  });
  mount(`/catalog?${new URLSearchParams({ category: '' })}`);
  expect(await screen.findByText('No category')).toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: 'online' } });
  expect(await screen.findByText('Music event')).toBeInTheDocument();
  await waitFor(() => expect(screen.queryByText('No category')).not.toBeInTheDocument());
});

it('shows loading, safe error/retry and a real empty response without fallback cards', async () => {
  fetchStub.mockRejectedValueOnce(new Error('secret connection string')).mockResolvedValueOnce(respond([]));
  mount();
  expect(screen.getByRole('status')).toHaveTextContent('Đang tải sự kiện');
  expect(await screen.findByRole('alert')).toHaveTextContent('Không thể tải dữ liệu');
  expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  expect(await screen.findByText('Chưa tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(2);
});
