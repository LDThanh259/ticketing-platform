import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { HOME_SECTIONS, HomePage } from './HomePage';
import { fetchHomeApiEvents } from './homeApi';
import type { PublicEventDto } from '../shared/catalogApi';

const fetchStub = vi.fn<typeof fetch>();
let triggerIntersect: ((isIntersecting?: boolean) => void) | undefined;
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return {
    id: 'concert', title: 'API concert', categorySlug: 'live-music', categoryName: 'Nhạc sống', mode: 1,
    bannerMediaId: 'banner', startAt: '2026-08-28T13:00:00Z', endAt: '2026-08-28T15:00:00Z', status: 2,
    shows: [{ id: 'show', startAt: '2026-08-28T13:00:00Z', endAt: '2026-08-28T15:00:00Z', status: 0,
      ticketTypes: [{ id: 'ticket', name: 'General', price: 250000, capacity: 100, minPerOrder: 1,
        maxPerOrder: 4, saleStartAt: '2026-08-01T00:00:00Z', saleEndAt: '2026-08-28T13:00:00Z', status: 1 }] }],
    ...overrides,
  };
}
function respond(events: PublicEventDto[], pageNumber = 1, hasNext = false) {
  return new Response(JSON.stringify({ success: true, data: {
    items: events, totalCount: hasNext ? events.length + 1 : events.length, pageNumber, pageSize: 20,
    totalPages: hasNext ? pageNumber + 1 : pageNumber, hasNext, hasPrevious: pageNumber > 1,
  } }), { headers: { 'Content-Type': 'application/json' } });
}
function mount(url = '/') {
  return render(<MemoryRouter initialEntries={[url]}><Routes>
    <Route path="/event/:id" element={<p>Event detail destination</p>} />
    <Route path="*" element={<HomePage />} />
  </Routes></MemoryRouter>);
}
beforeEach(() => {
  vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-08-20T00:00:00Z'));
  fetchStub.mockReset();
  triggerIntersect = undefined;
  vi.stubGlobal('fetch', fetchStub);
  vi.stubGlobal('IntersectionObserver', class {
    constructor(callback: IntersectionObserverCallback) {
      triggerIntersect = (isIntersecting = true) => callback([{ isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
    }
    observe() {}
    disconnect() {}
    unobserve() {}
  });
});
afterEach(() => vi.unstubAllGlobals());

// Test này render 3 nhóm category qua nhiều lượt fetch tuần tự nên chậm hơn hẳn
// mặt bằng (748ms khi chạy riêng, có thể vượt 5s khi cả suite chạy song song trên
// máy chậm). Nâng timeout riêng thay vì nới timeout toàn cục để timeout mặc định
// vẫn bắt được các test bị treo thật.
it('renders only real public API cards in honest categories, including Completed and uncategorized', async () => {
  const feed = [
    event(),
    event({ id: 'done', title: 'API finished', categorySlug: 'sport', categoryName: 'Thể thao', status: 3 }),
    event({ id: 'none', title: 'API uncategorized', categorySlug: undefined, categoryName: undefined }),
  ];
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('uncategorized') === 'true') return respond([feed[2]]);
    if (params.get('category') === 'live-music') return respond([feed[0]]);
    if (params.get('category') === 'sport') return respond([feed[1]]);
    return respond(feed);
  });
  mount();
  expect(screen.getByRole('status')).toHaveTextContent('Đang tải sự kiện');
  expect(await screen.findByRole('heading', { name: 'Nhạc sống' })).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Thể thao' })).toBeInTheDocument();
  expect(await screen.findByRole('heading', { name: 'Chưa phân loại' })).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { name: 'API concert' }).length).toBeGreaterThan(0);
  expect(screen.getAllByRole('heading', { name: 'API finished' }).length).toBeGreaterThan(0);
  expect(screen.getAllByRole('heading', { name: 'API uncategorized' }).length).toBeGreaterThan(0);
  expect(screen.queryByText(/SAY HI|Grab|HDBank/i)).not.toBeInTheDocument();
  expect(screen.getAllByAltText('API concert')[0]).toHaveAttribute('src', expect.stringContaining('/api/media/banner/download'));
  // Thẻ giá nay mang nhãn tiền tệ đầy đủ (khoảng trắng trước ₫ là U+00A0 nên phải regex).
  expect(screen.getAllByText(/250\.000\s*₫/).length).toBeGreaterThan(0);
  expect(screen.getAllByRole('link', { name: 'Xem thêm' }).map((link) => link.getAttribute('href')))
    .toContain('/catalog?category=live-music');
  expect(fetchStub).toHaveBeenCalled();
  expect(fetchStub.mock.calls[0][0]).toMatch(/\/api\/catalog\/events\?/);
  fireEvent.click(screen.getAllByRole('link', { name: /API concert/ })[0]);
  expect(screen.getByText('Event detail destination')).toBeInTheDocument();
}, 15000);

it('fetches each semantic home section independently and exposes matching more links', async () => {
  const categoryEvent = event({ id: 'category-event', title: 'Category event' });
  const uncategorizedEvent = event({
    id: 'uncategorized-event',
    title: 'Uncategorized event',
    categorySlug: undefined,
    categoryName: undefined,
    categories: [],
  });
  fetchStub.mockImplementation(async (input) => {
    const requestUrl = new URL(String(input), 'http://localhost');
    const params = requestUrl.searchParams;
    if (params.get('featured') === 'true') return respond([event({ id: 'special-event', title: 'Special event' })]);
    if (params.get('sort') === 'trending') return respond([event({ id: 'trending-event', title: 'Trending event' })]);
    if (params.get('uncategorized') === 'true') return respond([uncategorizedEvent]);
    if (params.get('category') === 'live-music') return respond([categoryEvent]);
    if (params.has('from') && params.has('to')) return respond([event({ id: 'weekend-event', title: 'Weekend event' })]);
    return respond([categoryEvent, uncategorizedEvent]);
  });

  mount();
  // Featured events now also feed the hero slide, so the title appears twice
  // (hero banner + "Sự kiện đặc biệt" carousel) instead of once.
  expect((await screen.findAllByText('Special event')).length).toBeGreaterThan(0);
  expect(await screen.findByText('Trending event')).toBeInTheDocument();
  expect(await screen.findByText('Weekend event')).toBeInTheDocument();
  expect((await screen.findAllByText('Uncategorized event')).length).toBeGreaterThan(0);

  const requests = fetchStub.mock.calls.map(([input]) => new URL(String(input), 'http://localhost'));
  expect(requests.some((request) => request.searchParams.get('featured') === 'true')).toBe(true);
  expect(requests.some((request) => request.searchParams.get('sort') === 'trending')).toBe(true);
  expect(requests.some((request) => request.searchParams.get('uncategorized') === 'true')).toBe(true);
  expect(requests.some((request) => request.searchParams.get('category') === 'live-music')).toBe(true);
  const weekendQuery = HOME_SECTIONS.find((section) => section.kind === 'date-range')?.query;
  const weekendRequest = requests.find((request) => request.searchParams.has('from') && request.searchParams.has('to'));
  expect(weekendRequest?.searchParams.get('from')).toBe(weekendQuery?.from);
  expect(weekendRequest?.searchParams.get('to')).toBe(weekendQuery?.to);

  const moreLinks = screen.getAllByRole('link', { name: 'Xem thêm' }).map((link) => link.getAttribute('href'));
  expect(moreLinks).toContain('/catalog?featured=true');
  expect(moreLinks).toContain('/catalog?sort=trending');
  expect(moreLinks).toContain(`/catalog?from=${weekendQuery?.from}&to=${weekendQuery?.to}`);
  expect(moreLinks).toContain('/catalog?uncategorized=true');
  expect(moreLinks).toContain('/catalog?category=live-music');
});

it('preserves the live-first, ending-soon order returned by every home section API', async () => {
  const now = Date.now();
  const live = (id: string, title: string, end: number) => event({
    id, title, startAt: new Date(now - 60_000).toISOString(), endAt: new Date(end).toISOString(),
    shows: [{ id: `show-${id}`, status: 1, startAt: new Date(now - 60_000).toISOString(),
      endAt: new Date(end).toISOString(), ticketTypes: [] }],
  });
  const titles = ['Live ending soon', 'Live ending later', 'Upcoming event'];
  const ordered = [
    live('soon', titles[0], now + 60_000),
    live('later', titles[1], now + 120_000),
    event({ id: 'future', title: titles[2], startAt: new Date(now + 3600_000).toISOString(), endAt: new Date(now + 7200_000).toISOString() }),
  ];
  fetchStub.mockImplementation(async () => respond(ordered));
  mount();
  await waitFor(() => {
    for (const section of HOME_SECTIONS) {
      const heading = screen.getByRole('heading', { name: new RegExp(section.title) });
      const container = heading.closest('section')!;
      expect(within(container).getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual(titles);
    }
  });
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
  expect(screen.queryByRole('link', { name: 'Xem tất cả sự kiện' })).not.toBeInTheDocument();
  view.unmount();
  mount('/?q=CONCERT');
  expect((await screen.findAllByText('API concert')).length).toBeGreaterThan(0);
  expect(screen.getByRole('link', { name: 'Xem tất cả sự kiện' })).toHaveAttribute('href', '/catalog?q=CONCERT');
});

it('shows one search empty state only after an empty API response finishes loading', async () => {
  let finishRequest!: (response: Response) => void;
  fetchStub.mockReturnValueOnce(new Promise<Response>((resolve) => { finishRequest = resolve; }));
  mount('/?q=absent');

  expect(screen.getByRole('status')).toHaveTextContent('Đang tải sự kiện');
  expect(screen.queryByText('Không tìm thấy sự kiện phù hợp')).not.toBeInTheDocument();
  expect(screen.queryByText('Chưa có sự kiện')).not.toBeInTheDocument();

  await act(async () => finishRequest(respond([])));

  expect(screen.getAllByText('Không tìm thấy sự kiện phù hợp')).toHaveLength(1);
  expect(screen.queryByText('Chưa có sự kiện')).not.toBeInTheDocument();
  expect(screen.queryByText('Vui lòng quay lại sau.')).not.toBeInTheDocument();
});

it('shows a search request error without claiming that there are no matching events', async () => {
  fetchStub.mockRejectedValueOnce(new Error('offline'));
  mount('/?q=absent');

  expect(await screen.findByRole('alert')).toHaveTextContent('Không thể tải dữ liệu');
  expect(screen.queryByText('Không tìm thấy sự kiện phù hợp')).not.toBeInTheDocument();
  expect(screen.queryByText('Chưa có sự kiện')).not.toBeInTheDocument();
});

it('renders a multi-category event in every configured slug section', async () => {
  fetchStub.mockResolvedValueOnce(respond([event({
    categories: [
      { slug: 'live-music', name: 'Nhạc sống' },
      { slug: 'festival-market', name: 'Lễ hội & Hội chợ' },
    ],
  })]));
  mount();
  expect(await screen.findByRole('heading', { name: 'Nhạc sống' })).toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Lễ hội & Hội chợ' })).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { name: 'API concert' }).length).toBeGreaterThanOrEqual(2);
  expect(screen.getAllByRole('link', { name: 'Xem thêm' }).map((link) => link.getAttribute('href')))
    .toContain('/catalog?category=festival-market');
});

it('homeApi uses the public DTO mapper, retains categories and propagates errors', async () => {
  fetchStub.mockResolvedValueOnce(respond([event({ categorySlug: undefined, categoryName: undefined, status: 3 })]));
  const controller = new AbortController();
  const result = await fetchHomeApiEvents({ signal: controller.signal });
  expect(result.items[0]).toMatchObject({ id: 'concert', category: 'Chưa phân loại', status: 3, priceFrom: Number.NaN, location: 'Sự kiện online' });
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

it('loads the next home page on infinite scroll and appends unique events', async () => {
  fetchStub
    .mockResolvedValueOnce(respond([event()], 1, true))
    .mockResolvedValueOnce(respond([event({ id: 'second', title: 'Second API event', categorySlug: 'workshop', categoryName: 'Hội thảo & Workshop' })], 2, false));
  mount();
  expect((await screen.findAllByRole('heading', { name: 'API concert' })).length).toBeGreaterThan(0);

  await act(async () => triggerIntersect?.());

  expect((await screen.findAllByRole('heading', { name: 'Second API event' })).length).toBeGreaterThan(0);
  const pageTwoRequest = fetchStub.mock.calls.find(([input]) => String(input).includes('page=2'));
  expect(pageTwoRequest?.[0]).toMatch(/page=2/);
  expect(pageTwoRequest?.[0]).toMatch(/pageSize=20/);
});

it('labels a trending card with the currency the API returned, not a hardcoded ₫', async () => {
  // Thẻ "Sự kiện xu hướng" từng nối chữ "đ" vào `price.toLocaleString('vi-VN')`, nên một
  // sự kiện bán USD sẽ hiện "500đ" — nhãn sai. Giá phải mang theo currency từ Catalog.
  fetchStub.mockResolvedValueOnce(respond([event({
    currency: 'USD',
    shows: [{
      id: 'show', startAt: '2026-08-28T13:00:00Z', endAt: '2026-08-28T15:00:00Z', status: 0,
      ticketTypes: [{ id: 'ticket', name: 'General', price: 50, capacity: 100, minPerOrder: 1,
        maxPerOrder: 4, saleStartAt: '2026-08-01T00:00:00Z', saleEndAt: '2026-08-28T13:00:00Z', status: 1 }],
    }],
  })]));
  mount();

  await screen.findAllByRole('heading', { name: 'API concert' });

  // 50 USD = 50,00 US$ — không phải "50đ".
  expect(screen.getAllByText(/50,00\s*US\$/).length).toBeGreaterThan(0);
  expect(screen.queryByText(/50đ/)).not.toBeInTheDocument();
});

it('marks a completed event as ended and shows the venue address instead of the placeholder', async () => {
  // Sự kiện Completed vẫn được BE trả về; thẻ phải nói rõ "Đã kết thúc" và địa điểm
  // phải là venueSnapshot thật, không phải "Địa điểm sẽ cập nhật" cho mọi thẻ.
  fetchStub.mockImplementation(async () => respond([event({
    id: 'done', title: 'API finished', mode: 0, status: 3,
    venueSnapshot: {
      id: 'venue', name: 'Nhà hát Lớn', addressDetail: '1 Tràng Tiền',
      ward: 'Tràng Tiền', district: 'Hoàn Kiếm', province: 'Hà Nội',
    },
  })]));
  mount();

  expect((await screen.findAllByText('Đã kết thúc')).length).toBeGreaterThan(0);
  expect(screen.queryByText(/Địa điểm sẽ cập nhật/)).not.toBeInTheDocument();
  // Địa chỉ trên card là bản rút gọn: tên địa điểm · quận/huyện (không kèm số nhà/đường).
  expect(screen.getAllByText(/Nhà hát Lớn · Hoàn Kiếm/).length).toBeGreaterThan(0);
  expect(screen.queryByText(/1 Tràng Tiền/)).not.toBeInTheDocument();
});

it('falls back to VND on the trending card when a legacy event has no currency', async () => {
  fetchStub.mockResolvedValueOnce(respond([event()])); // không có `currency`
  mount();

  await screen.findAllByRole('heading', { name: 'API concert' });

  expect(screen.getAllByText(/250\.000\s*₫/).length).toBeGreaterThan(0);
});

it('renders fast home sections without waiting for the slowest section', async () => {
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('featured') === 'true') return new Promise<Response>(() => {});
    if (params.get('sort') === 'trending') return respond([event({ title: 'Fast trending event' })]);
    return respond([event()]);
  });
  mount();
  expect(await screen.findByText('Fast trending event')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Xem tất cả sự kiện' })).toBeInTheDocument();
});

it('does not refetch home sections when appending a page and retries the same failed page', async () => {
  let failSecondPage = true;
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('page') === '2') {
      if (failSecondPage) throw new Error('offline');
      return respond([event({ id: 'second', title: 'Second page event' })], 2);
    }
    return respond([event()], 1, true);
  });
  mount();
  await screen.findAllByRole('heading', { name: 'API concert' });
  await waitFor(() => expect(fetchStub).toHaveBeenCalledTimes(HOME_SECTIONS.length + 1));
  const sectionCalls = () => fetchStub.mock.calls.filter(([input]) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    return params.has('category') || params.has('from') || params.has('sort') || params.has('featured') || params.has('uncategorized');
  }).length;
  const calls = sectionCalls();
  await act(async () => triggerIntersect?.());
  expect(await screen.findByRole('alert')).toHaveTextContent('Không tải thêm được sự kiện');
  expect(screen.getAllByRole('heading', { name: 'API concert' }).length).toBeGreaterThan(0);
  failSecondPage = false;
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  await screen.findAllByRole('heading', { name: 'Second page event' });
  expect(sectionCalls()).toBe(calls);
  expect(fetchStub.mock.calls.filter(([input]) => new URL(String(input), 'http://localhost').searchParams.get('page') === '2')).toHaveLength(2);
});

it('hero slides use featured events first, then fall back to trending, then the general feed', async () => {
  const featured = event({ id: 'hero-featured', title: 'Featured hero event' });
  const trending = event({ id: 'hero-trending', title: 'Trending hero event' });
  const feed = event({ id: 'hero-feed', title: 'Feed hero event' });
  const heroImages = () => screen.getAllByRole('img').filter((img) => img.getAttribute('width') === '960').map((img) => img.getAttribute('alt'));
  const slideTitles = () => screen.getAllByRole('heading', { level: 3 }).filter((h) => within(h.closest('section')!).queryByRole('link', { name: /Xem chi tiết/ })).map((h) => h.textContent);

  // Featured present: the slide mirrors the featured pool, not the feed/trending pools.
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('featured') === 'true') return respond([featured]);
    if (params.get('sort') === 'trending') return respond([trending]);
    return respond([feed]);
  });
  const first = mount();
  await waitFor(() => expect(slideTitles()).toEqual(['Featured hero event']));
  first.unmount();

  // No featured events: the slide falls back to the trending pool.
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('featured') === 'true') return respond([]);
    if (params.get('sort') === 'trending') return respond([trending]);
    return respond([feed]);
  });
  const second = mount();
  await waitFor(() => expect(slideTitles()).toEqual(['Trending hero event']));
  expect(heroImages()).not.toContain('Feed hero event');
  second.unmount();

  // Neither featured nor trending: the slide falls back to the general feed.
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('featured') === 'true' || params.get('sort') === 'trending') return respond([]);
    return respond([feed]);
  });
  const third = mount();
  await waitFor(() => expect(slideTitles()).toEqual(['Feed hero event']));
  third.unmount();
}, 30000);

it('does not flash feed banners while the featured preview is still pending', async () => {
  let finishFeatured!: (response: Response) => void;
  const featured = event({ id: 'slow-featured', title: 'Slow featured event' });
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    if (params.get('featured') === 'true') return new Promise<Response>((resolve) => { finishFeatured = resolve; });
    if (params.get('sort') === 'trending') return respond([event({ id: 'fast-trending', title: 'Fast trending event' })]);
    return respond([event({ id: 'fast-feed', title: 'Fast feed event' })]);
  });
  mount();
  // Feed and trending are ready, featured is not: no slide titles at all yet.
  expect(await screen.findByText('Fast trending event')).toBeInTheDocument();
  expect(screen.queryByRole('link', { name: 'Xem chi tiết' })).not.toBeInTheDocument();

  await act(async () => finishFeatured(respond([featured])));

  await waitFor(() => expect(screen.getByRole('link', { name: 'Xem chi tiết' })).toBeInTheDocument());
  // Featured pool feeds both the hero slide and the "Sự kiện đặc biệt" carousel.
  expect(screen.getAllByRole('heading', { name: 'Slow featured event' }).length).toBeGreaterThan(0);
  // The feed event still renders in its category sections (mock returns it for
  // every section), but it must not appear as a hero slide.
  expect(screen.getAllByRole('link', { name: 'Xem chi tiết' }).map((link) => link.getAttribute('href'))).not.toContain('/event/fast-feed');
}, 15000);

it('allows manual home pagination when IntersectionObserver is unavailable', async () => {
  vi.stubGlobal('IntersectionObserver', undefined);
  fetchStub.mockImplementation(async (input) => {
    const params = new URL(String(input), 'http://localhost').searchParams;
    return params.get('page') === '2'
      ? respond([event({ id: 'second', title: 'Manual next page' })], 2)
      : respond([event()], 1, true);
  });
  mount();
  fireEvent.click(await screen.findByRole('button', { name: 'Tải thêm' }));
  expect((await screen.findAllByRole('heading', { name: 'Manual next page' })).length).toBeGreaterThan(0);
});
