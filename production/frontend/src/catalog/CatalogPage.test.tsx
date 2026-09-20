import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import CatalogPage from './CatalogPage';
import type { PublicEventDto } from '../shared/catalogApi';

const fetchStub = vi.fn<typeof fetch>();
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return { id: 'one', title: 'API concert', category: 'Music', mode: 1, startAt: '2026-08-28T13:00:00Z',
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
beforeEach(() => { fetchStub.mockReset(); vi.stubGlobal('fetch', fetchStub); });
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
  fireEvent.click(screen.getByRole('button', { name: 'Trang sau' }));
  expect(url().searchParams.get('page')).toBe('2');
  expect(await screen.findByText('Event 3')).toBeInTheDocument();
  const savedUrl = url().pathname + url().search;
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(url().searchParams.has('page')).toBe(false);
  expect(fetchStub).toHaveBeenCalledTimes(3);
  expect(fetchStub.mock.calls[0][0]).toMatch(/\/api\/catalog\/events\?/);
  view.unmount();
  mount(savedUrl);
  expect(await screen.findByText('Event 3')).toBeInTheDocument();
  expect(screen.queryByText('Event 1')).not.toBeInTheDocument();
});

it.each([
  ['Tìm kiếm', 'Event 1', 'q'], ['Danh mục', 'Music', 'category'],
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
  expect(fetchStub).toHaveBeenCalledTimes(2);
});

it.each([['999', 100], ['0', 1], ['-4', 1], ['2.5', 12], ['oops', 12]])(
  'normalizes pageSize=%s and out-of-range pages', async (raw, size) => {
    fetchStub.mockResolvedValueOnce(respond([], 999, size, 5));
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
  mount('/catalog?q=MATCH&category=Music&from=2026-08-01&to=2026-08-31');
  await screen.findByText('Match first');
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual(['Match first', 'Match last']);
  expect(screen.getByLabelText('Từ ngày (UTC)')).toHaveAttribute('type', 'date');
  expect(screen.getByLabelText('Đến ngày (UTC)')).toHaveValue('2026-08-31');
});

it.each(['from=2026-08-10&to=2026-08-01', 'from=2026-02-30', 'to=not-a-date'])(
  'rejects invalid URL dates: %s', async (query) => {
    fetchStub.mockResolvedValueOnce(respond(events(1)));
    mount(`/catalog?${query}`);
    expect(screen.getByRole('alert')).toHaveTextContent('Ngày không hợp lệ');
    expect(await screen.findByText('Không tìm thấy sự kiện phù hợp')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  },
);

it('uses server paging beyond the former client cap', async () => {
  fetchStub.mockResolvedValueOnce(respond([event({ id: '501', title: 'Event 501' })], 6, 1, 501));
  mount('/catalog?q=Event+501&page=6&pageSize=1');
  expect(await screen.findByText('Event 501')).toBeInTheDocument();
  expect(screen.getByText(/Tổng cộng 501 sự kiện/)).toBeInTheDocument();
  expect(screen.queryByText(/500/)).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(1);
});

it('filters uncategorized events honestly and searches locations', async () => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const result = url.searchParams.get('q') === 'online'
      ? [event({ title: 'Music event' })]
      : [event({ id: 'none', title: 'No category', category: '' })];
    return respond(result);
  });
  mount(`/catalog?${new URLSearchParams({ category: 'Chưa phân loại' })}`);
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
  expect(await screen.findByText('Không tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(2);
});
