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
function respond(list: PublicEventDto[]) {
  return new Response(JSON.stringify({ success: true, data: list }), { headers: { 'Content-Type': 'application/json' } });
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
  fetchStub.mockImplementation(async () => respond(events(5)));
  const view = mount('/catalog?pageSize=2');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(2);
  expect(screen.queryByText('Event 3')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Trang sau' }));
  expect(url().searchParams.get('page')).toBe('2');
  expect(screen.getByText('Event 3')).toBeInTheDocument();
  const savedUrl = url().pathname + url().search;
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(url().searchParams.has('page')).toBe(false);
  expect(fetchStub).toHaveBeenCalledTimes(1);
  expect(fetchStub.mock.calls[0][0]).toMatch(/\/api\/catalog\/events$/);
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
  fetchStub.mockResolvedValueOnce(respond(events(5)));
  mount('/catalog?page=2&pageSize=2');
  await screen.findByText('Event 3');
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
  expect(url().searchParams.get(key)).toBe(value);
  expect(url().searchParams.get('page')).toBe('1');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(1);
});

it.each([['999', 100], ['0', 1], ['-4', 1], ['2.5', 12], ['oops', 12]])(
  'normalizes pageSize=%s and out-of-range pages', async (raw, size) => {
    fetchStub.mockResolvedValueOnce(respond(events(5)));
    mount(`/catalog?pageSize=${raw}&page=999`);
    await waitFor(() => expect(url().searchParams.get('pageSize')).toBe(String(size)));
    expect(url().searchParams.get('page')).toBe(String(Math.ceil(5 / size)));
    expect(screen.getByLabelText('Số sự kiện mỗi trang')).toHaveValue(size);
    expect(screen.getByRole('button', { name: 'Trang sau' })).toBeDisabled();
  },
);

it('combines URL q/category/from/to with inclusive UTC start-day boundaries', async () => {
  fetchStub.mockResolvedValueOnce(respond([
    event({ id: 'first', title: 'Match first', startAt: '2026-08-01T00:00:00Z' }),
    event({ id: 'last', title: 'Match last', startAt: '2026-08-31T23:59:59.999Z', status: 3 }),
    event({ id: 'offset', title: 'Match offset outside', startAt: '2026-09-01T01:00:00+01:00' }),
    event({ id: 'before', title: 'Match before', startAt: '2026-07-31T23:59:59.999Z' }),
    event({ id: 'other', title: 'Match other category', category: 'Art' }),
    event({ id: 'title', title: 'Different title' }),
  ]));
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

it('caps processing at 500 AFTER downloading and explicitly explains the limitation', async () => {
  fetchStub.mockResolvedValueOnce(respond(events(501)));
  mount('/catalog?q=Event+501');
  expect(await screen.findByText('Không tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(screen.getByText('Đã tải 501 sự kiện; tìm kiếm trong 500 sự kiện.')).toBeInTheDocument();
  expect(screen.getByText(/API vẫn trả về toàn bộ danh sách/)).toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: 'Event 500' } });
  expect(screen.getByText('Event 500')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(1);
});

it('filters uncategorized events honestly and searches locations', async () => {
  fetchStub.mockResolvedValueOnce(respond([
    event({ id: 'none', title: 'No category', category: '' }), event({ title: 'Music event' }),
  ]));
  mount(`/catalog?${new URLSearchParams({ category: 'Chưa phân loại' })}`);
  expect(await screen.findByText('No category')).toBeInTheDocument();
  expect(screen.queryByText('Music event')).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Danh mục'), { target: { value: 'Music' } });
  expect(await screen.findByText('Music event')).toBeInTheDocument();
  expect(screen.queryByText('No category')).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: 'online' } });
  expect(await screen.findByText('Music event')).toBeInTheDocument();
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
