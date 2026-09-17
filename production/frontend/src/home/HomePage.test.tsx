import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { HomePage } from './HomePage';
import { fetchHomeApiEvents } from './homeApi';
import type { PublicEventDto } from '../shared/catalogApi';

const fetchStub = vi.fn<typeof fetch>();
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return {
    id: 'concert', title: 'API concert', category: 'Music', mode: 1,
    bannerMediaId: 'banner', startAt: '2026-08-28T13:00:00Z', endAt: '2026-08-28T15:00:00Z', status: 2,
    shows: [{ id: 'show', startAt: '2026-08-28T13:00:00Z', endAt: '2026-08-28T15:00:00Z', status: 0,
      ticketTypes: [{ id: 'ticket', name: 'General', price: 250000, capacity: 100, minPerOrder: 1,
        maxPerOrder: 4, saleStartAt: '2026-08-01T00:00:00Z', saleEndAt: '2026-08-28T13:00:00Z', status: 1 }] }],
    ...overrides,
  };
}
function respond(events: PublicEventDto[]) {
  return new Response(JSON.stringify({ success: true, data: events }), { headers: { 'Content-Type': 'application/json' } });
}
function mount(url = '/') {
  return render(<MemoryRouter initialEntries={[url]}><Routes>
    <Route path="/event/:id" element={<p>Event detail destination</p>} />
    <Route path="*" element={<HomePage />} />
  </Routes></MemoryRouter>);
}
beforeEach(() => { fetchStub.mockReset(); vi.stubGlobal('fetch', fetchStub); });
afterEach(() => vi.unstubAllGlobals());

it('renders only real public API cards in honest categories, including Completed and uncategorized', async () => {
  fetchStub.mockResolvedValueOnce(respond([
    event(), event({ id: 'done', title: 'API finished', category: 'Astronomy', status: 3 }),
    event({ id: 'none', title: 'API uncategorized', category: undefined }),
  ]));
  mount();
  expect(screen.getByRole('status')).toHaveTextContent('Đang tải sự kiện');
  expect(await screen.findByRole('heading', { name: 'Music' })).toBeInTheDocument();
  expect(within(screen.getByRole('region', { name: 'Astronomy' })).getByText('API finished')).toBeInTheDocument();
  expect(within(screen.getByRole('region', { name: 'Chưa phân loại' })).getByText('API uncategorized')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent))
    .toEqual(['API concert', 'API finished', 'API uncategorized']);
  expect(screen.queryByText(/trending|mở bán|cuối tuần|Grab|HDBank/i)).not.toBeInTheDocument();
  expect(screen.getByAltText('API concert')).toHaveAttribute('src', expect.stringContaining('/api/media/banner/download'));
  expect(screen.getAllByText('250.000đ')).toHaveLength(3);
  expect(fetchStub).toHaveBeenCalledTimes(1);
  expect(fetchStub.mock.calls[0][0]).toMatch(/\/api\/catalog\/events$/);
  fireEvent.keyDown(screen.getByRole('button', { name: /API concert/ }), { key: 'Enter' });
  expect(screen.getByText('Event detail destination')).toBeInTheDocument();
});

it('shows a safe error and retries the real endpoint without mock fallback', async () => {
  fetchStub.mockRejectedValueOnce(new Error('secret connection string')).mockResolvedValueOnce(respond([]));
  mount();
  expect(await screen.findByRole('alert')).toHaveTextContent('Không thể tải dữ liệu');
  expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
  expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  expect(await screen.findByText('Chưa có sự kiện')).toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(2);
});

it('restores q from the URL, filters every group, and shows a no-match state', async () => {
  fetchStub.mockImplementation(async () => respond([event()]));
  const view = mount('/?q=absent');
  expect(await screen.findByText('Không tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  view.unmount();
  mount('/?q=CONCERT');
  expect(await screen.findByText('API concert')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Xem tất cả sự kiện' })).toHaveAttribute('href', '/catalog?q=CONCERT');
});

it('homeApi uses the public DTO mapper, retains categories and propagates errors', async () => {
  fetchStub.mockResolvedValueOnce(respond([event({ category: '  ', status: 3 })]));
  const controller = new AbortController();
  const result = await fetchHomeApiEvents(controller.signal);
  expect(result[0]).toMatchObject({ id: 'concert', category: 'Chưa phân loại', status: 3, priceFrom: 250000, location: 'Sự kiện online' });
  expect(fetchStub.mock.calls[0][1]?.signal).toBe(controller.signal);
  fetchStub.mockRejectedValueOnce(new Error('offline'));
  await expect(fetchHomeApiEvents()).rejects.toThrow();
});

it('aborts a pending request on unmount', () => {
  fetchStub.mockReturnValueOnce(new Promise(() => {}));
  const view = mount();
  const signal = fetchStub.mock.calls[0][1]?.signal;
  expect(signal?.aborted).toBe(false);
  view.unmount();
  expect(signal?.aborted).toBe(true);
});
