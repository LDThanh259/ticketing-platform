import { Profiler, StrictMode } from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import CatalogPage from './CatalogPage';
import { ScrollToTop } from '../components/scroll/ScrollToTop';
import { clearCatalogSessions } from './catalogSession';
import type { PublicEventDto } from '../shared/catalogApi';

const fetchStub = vi.fn<typeof fetch>();
let triggerIntersect: (() => void) | undefined;
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return {
    id: 'one',
    title: 'API concert',
    categorySlug: 'live-music',
    categoryName: 'Nhạc sống',
    mode: 1,
    startAt: '2026-08-28T13:00:00Z',
    endAt: '2026-08-28T15:00:00Z',
    status: 2,
    shows: [],
    ...overrides,
  };
}
function events(count: number) {
  return Array.from({ length: count }, (_, i) =>
    event({ id: `${i + 1}`, title: `Event ${i + 1}` })
  );
}
function respond(
  list: PublicEventDto[],
  page = 1,
  pageSize = list.length || 1,
  totalCount = list.length
) {
  return new Response(
    JSON.stringify({
      success: true,
      data: {
        items: list,
        totalCount,
        pageNumber: page,
        pageSize,
        totalPages: Math.max(1, Math.ceil(totalCount / pageSize)),
        hasNext: page * pageSize < totalCount,
        hasPrevious: page > 1,
      },
    }),
    { headers: { 'Content-Type': 'application/json' } }
  );
}
function Probe() {
  const location = useLocation();
  const navigate = useNavigate();
  return (
    <>
      <div data-testid="url">
        {location.pathname}
        {location.search}
      </div>
      <button onClick={() => navigate(-1)}>History back</button>
      <button onClick={() => navigate(1)}>History forward</button>
      <button onClick={() => navigate('/catalog?pageSize=2')}>Fresh catalog</button>
    </>
  );
}
function mount(url = '/catalog', strict = false) {
  const content = (
    <MemoryRouter initialEntries={[url]}>
      <ScrollToTop>
        <Probe />
        <Routes>
          <Route path="/catalog" element={<CatalogPage />} />
          <Route path="/event/:id" element={<p>Event detail</p>} />
        </Routes>
      </ScrollToTop>
    </MemoryRouter>
  );
  return render(strict ? <StrictMode>{content}</StrictMode> : content);
}
function url() {
  return new URL(screen.getByTestId('url').textContent!, 'http://localhost');
}
beforeEach(() => {
  clearCatalogSessions();
  fetchStub.mockReset();
  triggerIntersect = undefined;
  vi.stubGlobal('fetch', fetchStub);
  vi.spyOn(window, 'scrollTo').mockImplementation(() => {});
  vi.stubGlobal(
    'IntersectionObserver',
    class {
      private callback: IntersectionObserverCallback;
      constructor(callback: IntersectionObserverCallback) {
        this.callback = callback;
      }
      observe(target: Element) {
        if (
          target.classList.contains('event-skeleton__line') ||
          target.classList.contains('event-skeleton__image')
        )
          return;
        triggerIntersect = () =>
          this.callback(
            [{ isIntersecting: true, target } as IntersectionObserverEntry],
            this as unknown as IntersectionObserver
          );
      }
      disconnect() {}
    }
  );
});
afterEach(() => vi.unstubAllGlobals());

async function intersect() {
  await act(async () => {
    await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
  });
  await act(async () => triggerIntersect?.());
}

function pagedEvents(total = 8) {
  fetchStub.mockImplementation(async (input) => {
    const request = new URL(String(input), 'http://localhost');
    const page = Number(request.searchParams.get('page') ?? 1);
    const size = Number(request.searchParams.get('pageSize') ?? 12);
    return respond(events(total).slice((page - 1) * size, page * size), page, size, total);
  });
}

it('keeps URL and prior cards while loading, then restores the feed on Back and reload', async () => {
  pagedEvents();
  const view = mount('/catalog?pageSize=2');
  await screen.findByText('Event 1');
  await intersect();
  await screen.findByText('Event 3');
  const savedUrl = url().pathname + url().search;
  expect(savedUrl).toBe('/catalog?pageSize=2');
  expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(4);
  const calls = fetchStub.mock.calls.length;
  await act(async () => {
    await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
  });
  vi.mocked(window.scrollTo).mockClear();
  fireEvent.click(screen.getByRole('link', { name: /Event 3 —/ }));
  expect(await screen.findByText('Event detail')).toBeInTheDocument();
  expect(window.scrollTo).toHaveBeenCalledWith({ top: 0, left: 0, behavior: 'instant' });
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  await screen.findByText('Event 3');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  view.unmount();
  const persisted = sessionStorage.getItem('ticketing.catalog.sessions.v3');
  clearCatalogSessions();
  sessionStorage.setItem('ticketing.catalog.sessions.v3', persisted!);
  const firstRender = vi.fn();
  render(
    <MemoryRouter initialEntries={[savedUrl]}>
      <Profiler
        id="catalog"
        onRender={(_, phase) => {
          if (phase === 'mount')
            firstRender(document.querySelectorAll('[data-catalog-event]').length);
        }}
      >
        <CatalogPage />
      </Profiler>
    </MemoryRouter>
  );
  expect(firstRender).toHaveBeenCalledWith(4);
  expect(await screen.findByText('Event 3')).toBeInTheDocument();
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(document.querySelector('.event-skeleton')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(calls);
});

it('automatically loads only two batches and uses the button afterwards without moving scroll', async () => {
  pagedEvents();
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  await intersect();
  await screen.findByText('Event 2');
  await intersect();
  await screen.findByText('Event 3');
  vi.mocked(window.scrollTo).mockClear();
  const calls = fetchStub.mock.calls.length;
  await intersect();
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  expect(screen.queryByText('Event 4')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 4');
  await intersect();
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
  expect(window.scrollTo).not.toHaveBeenCalled();
  expect(url().search).toBe('?pageSize=1');
});

it.each([
  ['Tìm kiếm', 'Event 1', 'q'],
  ['Danh mục', 'live-music', 'category'],
  ['Từ ngày (UTC)', '2026-08-01', 'from'],
  ['Đến ngày (UTC)', '2026-08-31', 'to'],
  ['Số sự kiện mỗi lần tải', '3', 'pageSize'],
])('resets pagination and persists changes to %s', async (label, value, key) => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const page = Number(url.searchParams.get('page') ?? 1);
    const pageSize = Number(url.searchParams.get('pageSize') ?? 12);
    return respond(events(5).slice((page - 1) * pageSize, page * pageSize), page, pageSize, 5);
  });
  mount('/catalog?page=2&pageSize=2');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 3');
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
  await waitFor(() => expect(url().searchParams.get(key)).toBe(value));
  expect(url().searchParams.has('page')).toBe(false);
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  await waitFor(() =>
    expect(
      fetchStub.mock.calls.some(
        ([input]) => new URL(String(input), 'http://localhost').searchParams.get(key) === value
      )
    ).toBe(true)
  );
});

it.each([
  ['999', 100],
  ['0', 1],
  ['-4', 1],
  ['2.5', 12],
  ['oops', 12],
])('normalizes pageSize=%s and out-of-range pages', async (raw, size) => {
  fetchStub.mockImplementation(async () => respond([], 1, size, 5));
  mount(`/catalog?pageSize=${raw}&page=999`);
  await waitFor(() => expect(url().searchParams.get('pageSize')).toBe(String(size)));
  expect(url().searchParams.has('page')).toBe(false);
  expect(screen.getByLabelText('Số sự kiện mỗi lần tải')).toHaveValue(size);
  expect(screen.queryByRole('button', { name: 'Trang sau' })).not.toBeInTheDocument();
});

it('combines URL q/category/from/to with inclusive UTC start-day boundaries', async () => {
  fetchStub.mockResolvedValueOnce(
    respond(
      [
        event({ id: 'first', title: 'Match first', startAt: '2026-08-01T00:00:00Z' }),
        event({ id: 'last', title: 'Match last', startAt: '2026-08-31T23:59:59.999Z', status: 3 }),
      ],
      1,
      12,
      2
    )
  );
  mount('/catalog?q=MATCH&category=live-music&from=2026-08-01&to=2026-08-31');
  await screen.findByText('Match first');
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual([
    'Match first',
    'Match last',
  ]);
  expect(screen.getByLabelText('Từ ngày (UTC)')).toHaveAttribute('type', 'date');
  expect(screen.getByLabelText('Đến ngày (UTC)')).toHaveValue('2026-08-31');
});

it.each([
  ['/catalog?featured=true', 'featured', 'true', 'Sự kiện · Sự kiện đặc biệt'],
  ['/catalog?sort=trending', 'sort', 'trending', 'Sự kiện · Xu hướng'],
  ['/catalog?uncategorized=true', 'uncategorized', 'true', 'Sự kiện · Chưa phân loại'],
  ['/catalog?from=2026-08-29&to=2026-08-31', 'from', '2026-08-29', 'Sự kiện · Theo ngày đã chọn'],
])(
  'passes semantic filter %s to the API and shows its heading',
  async (path, key, value, heading) => {
    fetchStub.mockResolvedValueOnce(respond([event()]));
    mount(path);
    expect(await screen.findByText('API concert')).toBeInTheDocument();
    const requestUrl = new URL(fetchStub.mock.calls[0][0] as string, 'http://localhost');
    expect(requestUrl.searchParams.get(key)).toBe(value);
    if (path.includes('to=')) expect(requestUrl.searchParams.get('to')).toBe('2026-08-31');
    expect(screen.getByRole('heading', { name: heading })).toBeInTheDocument();
  }
);

it('clears semantic filters and categories when selecting a category', async () => {
  fetchStub.mockImplementation(async () => respond([event()]));
  mount('/catalog?featured=true&sort=trending&uncategorized=true&categories=stage-art&page=2');
  await screen.findByText('API concert');
  fireEvent.change(screen.getByLabelText('Danh mục'), { target: { value: 'live-music' } });
  await waitFor(() => expect(url().searchParams.get('category')).toBe('live-music'));
  expect(url().searchParams.has('categories')).toBe(false);
  expect(url().searchParams.has('featured')).toBe(false);
  expect(url().searchParams.has('sort')).toBe(false);
  expect(url().searchParams.has('uncategorized')).toBe(false);
  expect(url().searchParams.has('page')).toBe(false);
  await waitFor(() => expect(fetchStub.mock.calls.length).toBeGreaterThanOrEqual(2));
  const nextRequest = fetchStub.mock.calls
    .map(([input]) => new URL(String(input), 'http://localhost'))
    .find((request) => request.searchParams.get('category') === 'live-music');
  expect(nextRequest).toBeDefined();
  expect(nextRequest?.searchParams.get('category')).toBe('live-music');
  expect(nextRequest?.searchParams.get('page')).toBe('1');
});

it('passes category slugs from URL to the public API and displays response names', async () => {
  fetchStub.mockResolvedValueOnce(
    respond([
      event({
        categories: [
          { slug: 'live-music', name: 'Nhạc sống' },
          { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' },
        ],
      }),
    ])
  );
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
        id: 'live',
        title: 'Live now',
        status: 2,
        startAt: iso(now - 60_000),
        endAt: iso(now + 60_000),
        shows: [
          {
            id: 'show-live',
            status: 1,
            startAt: iso(now - 60_000),
            endAt: iso(now + 60_000),
            ticketTypes: [],
          },
        ],
      }),
    ]);
  });
  mount('/catalog?ongoing=true');
  expect(await screen.findByRole('heading', { name: 'Đang diễn ra' })).toBeInTheDocument();
  expect(screen.getByText('Live now')).toBeInTheDocument();
  expect(screen.getAllByText('Đang diễn ra').length).toBeGreaterThan(0);
  expect(screen.queryByRole('heading', { name: 'Sắp diễn ra' })).not.toBeInTheDocument();
});

it('has no ongoing filter button while retaining lifecycle labels and API order', async () => {
  const now = Date.now();
  const iso = (ms: number) => new Date(ms).toISOString();
  const live = (id: string, title: string, end: number) =>
    event({
      id,
      title,
      startAt: iso(now - 60_000),
      endAt: iso(end),
      shows: [
        {
          id: `show-${id}`,
          status: 1,
          startAt: iso(now - 60_000),
          endAt: iso(end),
          ticketTypes: [],
        },
      ],
    });
  fetchStub.mockResolvedValueOnce(
    respond([
      live('soon', 'Live ending soon', now + 60_000),
      live('later', 'Live ending later', now + 120_000),
      event({
        id: 'future',
        title: 'Upcoming event',
        startAt: iso(now + 3600_000),
        endAt: iso(now + 7200_000),
      }),
    ])
  );
  mount('/catalog?category=live-music');
  await screen.findByText('Live ending soon');
  expect(screen.queryByRole('button', { name: 'Đang diễn ra' })).not.toBeInTheDocument();
  expect(screen.getByRole('heading', { name: 'Đang diễn ra' })).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual([
    'Live ending soon',
    'Live ending later',
    'Upcoming event',
  ]);
  expect(
    new URL(String(fetchStub.mock.calls[0][0]), 'http://localhost').searchParams.has('ongoing')
  ).toBe(false);
});

it('appends infinite-scroll pages and deduplicates event ids', async () => {
  fetchStub
    .mockResolvedValueOnce(respond([event({ id: 'one', title: 'Event 1' })], 1, 1, 2))
    .mockResolvedValueOnce(
      respond(
        [event({ id: 'one', title: 'Event 1 updated' }), event({ id: 'two', title: 'Event 2' })],
        2,
        1,
        2
      )
    );
  mount('/catalog?pageSize=1');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  await intersect();
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(screen.queryByText('Event 1 updated')).not.toBeInTheDocument();
  expect(await screen.findByText('Event 2')).toBeInTheDocument();
  expect(screen.getAllByRole('heading', { level: 3 })).toHaveLength(2);
  expect(fetchStub).toHaveBeenCalledTimes(2);
  expect(
    new URL(fetchStub.mock.calls[1][0] as string, 'http://localhost').searchParams.get('page')
  ).toBe('2');
});

it.each(['from=2026-08-10&to=2026-08-01', 'from=2026-02-30', 'to=not-a-date'])(
  'rejects invalid URL dates: %s',
  async (query) => {
    fetchStub.mockResolvedValueOnce(respond(events(1)));
    mount(`/catalog?${query}`);
    expect(screen.getByRole('alert')).toHaveTextContent('Ngày không hợp lệ');
    expect(await screen.findByText('Chưa tìm thấy sự kiện phù hợp')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  }
);

it('normalizes legacy page links and fetches only page one', async () => {
  pagedEvents(501);
  mount('/catalog?q=Event+501&page=999&pageSize=1');
  expect(await screen.findByText('Event 1')).toBeInTheDocument();
  expect(url().searchParams.has('page')).toBe(false);
  expect(url().searchParams.get('q')).toBe('Event 501');
  expect(
    fetchStub.mock.calls.every(
      ([input]) => new URL(String(input), 'http://localhost').searchParams.get('page') === '1'
    )
  ).toBe(true);
});

it('keeps previous cards on a later request failure and retries the failed page', async () => {
  fetchStub.mockImplementation(async (input) => {
    const page = Number(new URL(String(input), 'http://localhost').searchParams.get('page'));
    if (page === 1) return respond([event({ id: '1', title: 'Event 1' })], 1, 1, 3);
    throw new Error('page 2 unavailable');
  });
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  await intersect();
  await waitFor(() =>
    expect(screen.getByRole('alert')).toHaveTextContent('Danh sách đã tải vẫn còn')
  );
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  const calls = fetchStub.mock.calls.length;
  await intersect();
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  fetchStub.mockResolvedValueOnce(respond([event({ id: '2', title: 'Event 2' })], 2, 1, 3));
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  await screen.findByText('Event 2');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(
    new URL(
      String(fetchStub.mock.calls[fetchStub.mock.calls.length - 1][0]),
      'http://localhost'
    ).searchParams.get('page')
  ).toBe('2');
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

it('filters uncategorized events honestly and searches locations', async () => {
  fetchStub.mockImplementation(async (input) => {
    const url = new URL(String(input), 'http://localhost');
    const result =
      url.searchParams.get('q') === 'online'
        ? [event({ title: 'Music event' })]
        : [
            event({
              id: 'none',
              title: 'No category',
              categorySlug: undefined,
              categoryName: undefined,
            }),
          ];
    return respond(result);
  });
  mount(`/catalog?${new URLSearchParams({ category: '' })}`);
  expect(await screen.findByText('No category')).toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: 'online' } });
  expect(await screen.findByText('Music event')).toBeInTheDocument();
  await waitFor(() => expect(screen.queryByText('No category')).not.toBeInTheDocument());
});

it.each([2, 8, 16])(
  'reserves one catalog card per requested event for pageSize=%i',
  async (pageSize) => {
    let finish!: (response: Response) => void;
    fetchStub.mockReturnValueOnce(
      new Promise<Response>((resolve) => {
        finish = resolve;
      })
    );
    mount(`/catalog?pageSize=${pageSize}`);
    expect(document.querySelectorAll('.event-skeleton__event-card--catalog')).toHaveLength(
      pageSize
    );

    await act(async () => finish(respond(events(pageSize))));
    expect(document.querySelectorAll('[data-catalog-event]')).toHaveLength(pageSize);
    expect(document.querySelector('.event-skeleton')).not.toBeInTheDocument();
  }
);

it('announces loading and the result count in the same region on every search', async () => {
  let finish!: (response: Response) => void;
  fetchStub.mockImplementation(
    () =>
      new Promise<Response>((resolve) => {
        finish = resolve;
      })
  );
  mount();
  const status = screen.getByRole('status');
  let previous = '';
  for (const query of ['', 'music', 'sport']) {
    if (query) {
      fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: query } });
      fireEvent.submit(screen.getByRole('search'));
    }
    await waitFor(() => expect(status).toHaveTextContent('Đang tải sự kiện'));
    expect(status.textContent).not.toBe(previous);
    previous = status.textContent!;
    expect(
      screen.getByText('Đang tải…').closest('[aria-live="polite"], [role="status"]')
    ).toBeNull();
    await act(async () => finish(respond([event()])));
    expect(status).toHaveTextContent(query ? `“${query}” · 1 sự kiện` : '1 sự kiện');
  }
});

it('shows loading, safe error/retry and a real empty response without fallback cards', async () => {
  let failRequest!: (error: Error) => void;
  fetchStub
    .mockReturnValueOnce(
      new Promise<Response>((_, reject) => {
        failRequest = reject;
      })
    )
    .mockResolvedValueOnce(respond([]));
  mount();
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Đang tải sự kiện'));
  expect(document.querySelectorAll('.event-skeleton__event-card--catalog')).toHaveLength(12);
  expect(document.querySelector('.event-skeleton[aria-busy="true"]')).toHaveAttribute(
    'aria-hidden',
    'true'
  );
  await act(async () => failRequest(new Error('secret connection string')));
  expect(await screen.findByRole('alert')).toHaveTextContent('Không thể tải dữ liệu');
  expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  expect(await screen.findByText('Chưa tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(screen.queryByRole('heading', { level: 3 })).not.toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(2);
});

it('handles StrictMode effect replay without losing pages', async () => {
  pagedEvents();
  mount('/catalog?pageSize=1', true);
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 2');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(url().searchParams.has('page')).toBe(false);
});

it('allows only one pending page request even with repeated clicks and intersections', async () => {
  pagedEvents();
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  let finish!: (response: Response) => void;
  fetchStub.mockImplementationOnce(
    () =>
      new Promise<Response>((resolve) => {
        finish = resolve;
      })
  );
  const calls = fetchStub.mock.calls.length;
  await act(async () => {
    triggerIntersect?.();
    triggerIntersect?.();
  });
  // Wait for the restoration frame if the first intersection was intentionally suppressed.
  if (!finish) await intersect();
  const button = screen.getByRole('button', { name: 'Đang tải…' });
  fireEvent.click(button);
  await act(async () => {
    triggerIntersect?.();
    triggerIntersect?.();
  });
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
  await act(async () => finish(respond([event({ id: 'two', title: 'Event 2' })], 2, 1, 2)));
  await screen.findByText('Event 2');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Xem thêm sự kiện' })).not.toBeInTheDocument();
});

it('cancels stale requests and never mixes a previous filter response into the new list', async () => {
  pagedEvents();
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  let finish!: (response: Response) => void;
  let signal: AbortSignal | null | undefined;
  fetchStub.mockImplementationOnce((_input, init) => {
    signal = init?.signal;
    return new Promise<Response>((resolve) => {
      finish = resolve;
    });
  });
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  fetchStub.mockResolvedValueOnce(respond([event({ id: 'filtered', title: 'Filtered result' })]));
  fireEvent.change(screen.getByLabelText('Tìm kiếm'), { target: { value: 'filtered' } });
  await waitFor(() => expect(signal?.aborted).toBe(true));
  expect(screen.queryByText('Event 1')).not.toBeInTheDocument();
  await screen.findByText('Filtered result');
  await act(async () => finish(respond([event({ id: 'stale', title: 'Stale result' })], 2, 1, 3)));
  expect(screen.queryByText('Stale result')).not.toBeInTheDocument();
  expect(screen.getByText('Filtered result')).toBeInTheDocument();
});

it('restores card anchor offset after Back, then continues with the next API page', async () => {
  pagedEvents();
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 2');
  await act(async () => {
    await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
  });
  vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (
    this: HTMLElement
  ) {
    const top =
      this.dataset.catalogEvent === '1' ? -300 : this.dataset.catalogEvent === '2' ? 25 : 0;
    return {
      top,
      bottom: top + 200,
      left: 0,
      right: 200,
      width: 200,
      height: 200,
      x: 0,
      y: top,
      toJSON() {},
    };
  });
  vi.stubGlobal('scrollY', 500);
  fireEvent.scroll(window);
  fireEvent.click(screen.getByRole('link', { name: /Event 2 —/ }));
  await screen.findByText('Event detail');
  vi.stubGlobal('scrollY', 0);
  vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function (
    this: HTMLElement
  ) {
    const top = this.dataset.catalogEvent === '2' ? 525 : 0;
    return {
      top,
      bottom: top + 200,
      left: 0,
      right: 200,
      width: 200,
      height: 200,
      x: 0,
      y: top,
      toJSON() {},
    };
  });
  const calls = fetchStub.mock.calls.length;
  vi.mocked(window.scrollTo).mockClear();
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  await screen.findByText('Event 2');
  await waitFor(() =>
    expect(window.scrollTo).toHaveBeenCalledWith({ top: 500, left: 0, behavior: 'instant' })
  );
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 3');
  expect(
    new URL(
      String(fetchStub.mock.calls[fetchStub.mock.calls.length - 1][0]),
      'http://localhost'
    ).searchParams.get('page')
  ).toBe('3');
});

it('starts a fresh visit to the same catalog URL from page one', async () => {
  pagedEvents();
  mount('/catalog?pageSize=2');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 3');
  fireEvent.click(screen.getByRole('button', { name: 'Fresh catalog' }));
  await waitFor(() => expect(screen.queryByText('Event 3')).not.toBeInTheDocument());
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  await screen.findByText('Event 3');
});

it('refetches expired session data instead of restoring an old list', async () => {
  pagedEvents();
  const view = mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 2');
  view.unmount();
  const now = Date.now();
  vi.spyOn(Date, 'now').mockReturnValue(now + 16 * 60 * 1000);
  const calls = fetchStub.mock.calls.length;
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  expect(screen.queryByText('Event 2')).not.toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
});

it('restores Back navigation from memory if session storage is blocked', async () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw new Error('Blocked');
  });
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
    throw new Error('Quota');
  });
  pagedEvents();
  mount('/catalog?pageSize=1');
  await screen.findByText('Event 1');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Event 2');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  const calls = fetchStub.mock.calls.length;
  fireEvent.click(screen.getByRole('link', { name: /Event 2 —/ }));
  await screen.findByText('Event detail');
  fireEvent.click(screen.getByRole('button', { name: 'History back' }));
  await screen.findByText('Event 2');
  expect(screen.getByText('Event 1')).toBeInTheDocument();
  expect(fetchStub).toHaveBeenCalledTimes(calls);
});

it('renders each lifecycle heading once and preserves ordering within each group across batches', async () => {
  fetchStub
    .mockResolvedValueOnce(
      respond(
        [
          event({
            id: 'first',
            title: 'First from API',
            startAt: '2030-08-31T00:00:00Z',
            endAt: '2030-09-01T00:00:00Z',
            shows: [
              {
                id: 'a',
                startAt: '2030-08-31T00:00:00Z',
                endAt: '2030-09-01T00:00:00Z',
                status: 0,
                ticketTypes: [],
              },
            ],
          }),
          event({
            id: 'second',
            title: 'Second from API',
            startAt: '2030-08-01T00:00:00Z',
            endAt: '2030-08-02T00:00:00Z',
            shows: [
              {
                id: 'b',
                startAt: '2030-08-01T00:00:00Z',
                endAt: '2030-08-02T00:00:00Z',
                status: 0,
                ticketTypes: [],
              },
            ],
          }),
        ],
        1,
        2,
        4
      )
    )
    .mockResolvedValueOnce(
      respond(
        [
          event({ id: 'past', title: 'Past from API', status: 3 }),
          event({
            id: 'last',
            title: 'Last from API',
            startAt: '2030-07-01T00:00:00Z',
            endAt: '2030-07-02T00:00:00Z',
            shows: [
              {
                id: 'c',
                startAt: '2030-07-01T00:00:00Z',
                endAt: '2030-07-02T00:00:00Z',
                status: 0,
                ticketTypes: [],
              },
            ],
          }),
        ],
        2,
        2,
        4
      )
    );
  mount('/catalog?sort=trending&pageSize=2');
  await screen.findByText('Second from API');
  fireEvent.click(screen.getByRole('button', { name: 'Xem thêm sự kiện' }));
  await screen.findByText('Last from API');
  expect(screen.getAllByRole('heading', { level: 3 }).map((node) => node.textContent)).toEqual([
    'First from API',
    'Second from API',
    'Last from API',
    'Past from API',
  ]);
  expect(screen.getAllByRole('heading', { name: 'Sắp diễn ra' })).toHaveLength(1);
  expect(screen.getAllByRole('heading', { name: 'Đã diễn ra' })).toHaveLength(1);
});

it('debounces rapid search edits into one request without adding history entries per character', async () => {
  pagedEvents();
  mount('/catalog');
  await screen.findByText('Event 1');
  const calls = fetchStub.mock.calls.length;
  const input = screen.getByLabelText('Tìm kiếm');
  fireEvent.change(input, { target: { value: 'm' } });
  fireEvent.change(input, { target: { value: 'mu' } });
  fireEvent.change(input, { target: { value: 'music' } });
  expect(input).toHaveValue('music');
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  await waitFor(() => expect(url().searchParams.get('q')).toBe('music'));
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
  expect(
    new URL(
      String(fetchStub.mock.calls[fetchStub.mock.calls.length - 1]?.[0]),
      'http://localhost'
    ).searchParams.get('q')
  ).toBe('music');
  fireEvent.submit(screen.getByRole('search', { name: 'Tìm sự kiện' }));
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
});

it('waits until IME composition finishes before searching', async () => {
  pagedEvents();
  mount();
  await screen.findByText('Event 1');
  const calls = fetchStub.mock.calls.length;
  const input = screen.getByLabelText('Tìm kiếm');
  fireEvent.compositionStart(input);
  fireEvent.change(input, { target: { value: 'âm nhạc' } });
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 400));
  });
  expect(fetchStub).toHaveBeenCalledTimes(calls);
  fireEvent.compositionEnd(input);
  await waitFor(() => expect(url().searchParams.get('q')).toBe('âm nhạc'));
  expect(fetchStub).toHaveBeenCalledTimes(calls + 1);
});

it('offers native event links and leaves modified clicks to the browser', async () => {
  pagedEvents();
  mount();
  const link = await screen.findByRole('link', { name: /Event 1 —/ });
  expect(link).toHaveAttribute('href', '/event/1');
  // Observe native cancellation before preventing jsdom's unsupported navigation.
  let nativePrevented: boolean | undefined;
  const observeClick = (event: MouseEvent) => {
    nativePrevented = event.defaultPrevented;
    event.preventDefault();
  };
  document.addEventListener('click', observeClick);
  fireEvent.click(link, { ctrlKey: true });
  document.removeEventListener('click', observeClick);
  expect(nativePrevented).toBe(false);
  expect(url().pathname).toBe('/catalog');
});
