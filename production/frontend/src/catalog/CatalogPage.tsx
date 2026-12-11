import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CalendarDays, ChevronDown, Clock3, Filter, PlayCircle, Search, X } from 'lucide-react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { catalogApi } from '../shared/catalogApi';
import CatalogEventCard from './CatalogEventCard';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { toDisplayEvent, type CatalogDisplayEvent } from './catalogUtils';
import { EVENT_CATEGORIES } from '../shared/eventCategories';

function boundedInteger(value: string | null, fallback: number, max: number): number {
  const number = Number(value);
  return value?.trim() && Number.isInteger(number)
    ? Math.min(max, Math.max(1, number))
    : fallback;
}

/** Fresh mounts (reload, back navigation, deep links like ?page=N) preload pages 1..N so earlier pages stay visible when scrolling up. */
const INITIAL_PAGE_PRELOAD_LIMIT = 10;

/** Native dates represent inclusive UTC days, not the browser's local timezone. */
function utcDay(value: string | null): string {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '';
  const time = Date.parse(`${value}T00:00:00Z`);
  return Number.isFinite(time) && new Date(time).toISOString().slice(0, 10) === value ? value : '';
}

export default function CatalogPage() {
  const [events, setEvents] = useState<CatalogDisplayEvent[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [pageCount, setPageCount] = useState(1);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [hasNext, setHasNext] = useState(false);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const loadMoreRef = useRef<HTMLDivElement | null>(null);
  const loadedPageRef = useRef(0);
  const queryKeyRef = useRef('');
  const [searchParams, setSearchParams] = useSearchParams();
  const navigate = useNavigate();
  const q = searchParams.get('q') ?? '';
  const category = searchParams.get('category') ?? '';
  const categories = useMemo(
    () => (searchParams.get('categories') ?? '').split(',').map((slug) => slug.trim()).filter(Boolean),
    [searchParams]
  );
  const categoriesKey = categories.join(',');
  const featured = searchParams.get('featured') === 'true';
  const sort = searchParams.get('sort') === 'trending' ? 'trending' as const : undefined;
  const uncategorized = searchParams.get('uncategorized') === 'true';
  const ongoing = searchParams.get('ongoing') === 'true';
  const from = utcDay(searchParams.get('from'));
  const to = utcDay(searchParams.get('to'));
  const pageSize = boundedInteger(searchParams.get('pageSize'), 12, 100);
  const requestedPage = boundedInteger(searchParams.get('page'), 1, 10000);
  const invalidDates = Boolean(
    (searchParams.get('from') && !from) || (searchParams.get('to') && !to) || (from && to && from > to),
  );
  const queryKey = [q, category, categoriesKey, featured, sort, uncategorized, ongoing, from, to, pageSize, invalidDates].join('|');

  useEffect(() => {
    const controller = new AbortController();
    const isNewQuery = queryKeyRef.current !== queryKey;
    const isInitialLoad = queryKeyRef.current === '';
    if (isNewQuery && !isInitialLoad && requestedPage !== 1) {
      const next = new URLSearchParams(searchParams);
      next.set('page', '1');
      setSearchParams(next, { replace: true });
      return () => controller.abort();
    }
    // Trang đã có dữ liệu (Back/Forward, hoặc effect chạy lại): giữ nguyên danh sách
    // đang tải dở. Fetch lại ở đây sẽ thay cả danh sách bằng đúng một trang.
    if (!isNewQuery && !isInitialLoad && requestedPage <= loadedPageRef.current) {
      setLoading(false);
      setLoadingMore(false);
      return () => controller.abort();
    }
    const append = !isNewQuery && requestedPage > 1 && requestedPage > loadedPageRef.current;
    // Mount mới mà URL đã ở trang > 1: tải tuần tự 1..requestedPage
    // (giới hạn INITIAL_PAGE_PRELOAD_LIMIT trang) để các trang trước còn hiển thị
    // khi lướt lên đầu, thay vì chỉ tải đúng trang đích.
    const preloadFromPageOne = isInitialLoad && requestedPage > 1;
    const pagesToLoad: number[] = preloadFromPageOne
      ? Array.from({ length: Math.min(requestedPage, INITIAL_PAGE_PRELOAD_LIMIT) }, (_, index) => index + 1)
      : [requestedPage];
    if (append) setLoadingMore(true);
    else setLoading(true);
    setError(false);
    const fetchPage = (page: number) => catalogApi.getPublicEventsPaged({
      q: q || undefined,
      categorySlug: category || undefined,
      categorySlugs: categories,
      featured,
      sort,
      uncategorized,
      ongoing: ongoing || undefined,
      from: from || undefined,
      to: to || undefined,
      page,
      pageSize,
      signal: controller.signal,
    });
    (async () => {
      const collected: CatalogDisplayEvent[] = [];
      let lastResult: Awaited<ReturnType<typeof fetchPage>> | null = null;
      let loadedThrough = loadedPageRef.current;
      try {
        for (const page of pagesToLoad) {
          if (controller.signal.aborted) return;
          const result = await fetchPage(page);
          if (controller.signal.aborted) return;
          lastResult = result;
          setTotalCount(result.totalCount);
          setPageCount(result.totalPages);
          setHasNext(result.hasNext);
          const nextEvents = (invalidDates ? [] : result.items).map(toDisplayEvent);
          if (preloadFromPageOne) {
            collected.push(...nextEvents);
            loadedThrough = page;
            // Hiển thị dần từng trang đã tải: lướt lên đầu vẫn thấy trang trước.
            setEvents(Array.from(new Map(collected.map((e) => [e.id, e])).values()));
          } else if (append) {
            setEvents((current) => {
              const byId = new Map(current.map((event) => [event.id, event]));
              nextEvents.forEach((event) => byId.set(event.id, event));
              return Array.from(byId.values());
            });
          } else {
            setEvents(nextEvents);
          }
          loadedPageRef.current = page;
          queryKeyRef.current = queryKey;
        }
        if (lastResult) {
          setHasNext(lastResult.hasNext);
          setPageCount(lastResult.totalPages);
        }
      } catch {
        if (controller.signal.aborted) return;
        // Lỗi khi tải trang sau/preload: giữ danh sách đã có (render hiện banner +
        // nút Thử lại) thay vì thay toàn màn hình bằng ErrorState.
        if (preloadFromPageOne && loadedThrough > 0) {
          loadedPageRef.current = loadedThrough;
          queryKeyRef.current = queryKey;
        }
        setError(true);
      } finally {
        if (!controller.signal.aborted) {
          setLoading(false);
          setLoadingMore(false);
        }
      }
    })();
    return () => controller.abort();
  }, [attempt, queryKey, q, category, categories, featured, sort, uncategorized, ongoing, from, to, requestedPage, pageSize, invalidDates, searchParams, setSearchParams]);

  const page = Math.min(requestedPage, Math.max(pageCount, 1));

  // Keep malformed/out-of-range pagination URLs reloadable without adding history entries.
  useEffect(() => {
    if (loading || error) return;
    const next = new URLSearchParams(searchParams);
    if (next.has('page')) next.set('page', String(page));
    if (next.has('pageSize')) next.set('pageSize', String(pageSize));
    if (next.toString() !== searchParams.toString()) setSearchParams(next, { replace: true });
  }, [loading, error, page, pageSize, searchParams, setSearchParams]);

  const updateParam = useCallback((key: string, value: string) => {
    const next = new URLSearchParams(searchParams);
    if (value) next.set(key, value);
    else next.delete(key);
    if (key === 'category') next.delete('categories');
    if (key === 'categories') next.delete('category');
    if (key === 'category') {
      next.delete('featured');
      next.delete('sort');
      next.delete('uncategorized');
      next.delete('ongoing');
    }
    if (key !== 'page') next.set('page', '1');
    setSearchParams(next);
  }, [searchParams, setSearchParams]);

  const loadNextPage = useCallback(() => {
    if (!hasNext || loading || loadingMore || requestedPage >= pageCount) return;
    updateParam('page', String(requestedPage + 1));
  }, [hasNext, loading, loadingMore, requestedPage, pageCount, updateParam]);

  useEffect(() => {
    const target = loadMoreRef.current;
    if (!target || !hasNext || loading || loadingMore || error || typeof IntersectionObserver === 'undefined') return;
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadNextPage();
    }, { rootMargin: '600px 0px' });
    observer.observe(target);
    return () => observer.disconnect();
  }, [hasNext, loading, loadingMore, error, loadNextPage]);

  const activeCategoryNames = [category, ...categories]
    .filter((slug, index, list) => slug && list.indexOf(slug) === index)
    .map((slug) => EVENT_CATEGORIES.find((item) => item.slug === slug)?.name ?? slug)
    .join(', ');
  const sectionHeading = ongoing
    ? 'Đang diễn ra'
    : featured
    ? 'Sự kiện đặc biệt'
    : sort === 'trending'
      ? 'Xu hướng'
      : uncategorized
        ? 'Chưa phân loại'
        : from || to
        ? 'Theo ngày đã chọn'
          : activeCategoryNames;
  const now = Date.now();
  const isOngoingEvent = (event: CatalogDisplayEvent) => event.status === 2
    && event.shows.some((show) => show.status === 1 && Date.parse(show.startAt) <= now && Date.parse(show.endAt) > now);
  const isPastEvent = (event: CatalogDisplayEvent) => event.status === 3 || Date.parse(event.endAt) < now;
  const ongoingEvents = events.filter(isOngoingEvent).sort((a, b) => Date.parse(a.startAt) - Date.parse(b.startAt));
  const upcomingEvents = events.filter((event) => !isPastEvent(event) && !isOngoingEvent(event)).sort((a, b) => Date.parse(a.startAt) - Date.parse(b.startAt));
  const pastEvents = events.filter(isPastEvent).sort((a, b) => Date.parse(b.startAt) - Date.parse(a.startAt));
  const dateLabel = from || to
    ? [from, to].filter(Boolean).map((value) => `${value.slice(8, 10)}/${value.slice(5, 7)}`).join(' – ')
    : 'Tất cả các ngày';
  const hasFilters = Boolean(q || category || categories.length || featured || sort || uncategorized || ongoing || from || to);
  const clearFilters = () => {
    const next = new URLSearchParams(searchParams);
    ['q', 'category', 'categories', 'from', 'to', 'featured', 'sort', 'uncategorized', 'ongoing'].forEach((key) => next.delete(key));
    next.set('page', '1');
    setSearchParams(next);
  };
  return (
    <main className="min-h-full bg-base text-ink">
      <div className="mx-auto w-full max-w-page space-y-8 px-4 py-6 sm:py-8">
        <h1 className="sr-only">Sự kiện{sectionHeading && ` · ${sectionHeading}`}</h1>
        <div className="flex flex-col gap-4 border-b border-border pb-5 md:flex-row md:items-center md:justify-between">
          <p className="text-sm font-semibold text-accent">
            Kết quả tìm kiếm:{' '}
            <span className="font-medium text-ink">{q ? `“${q}”` : `${totalCount} sự kiện`}</span>
          </p>
          <div className="flex flex-wrap items-center gap-2">
            <button type="button" aria-pressed={ongoing} onClick={() => updateParam('ongoing', ongoing ? '' : 'true')} className={`inline-flex min-h-11 items-center gap-2 rounded-full px-4 text-sm font-semibold transition focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent ${ongoing ? 'bg-accent text-black' : 'bg-surface-elevated text-ink hover:bg-surface'}`}>
              <PlayCircle aria-hidden="true" className="h-4 w-4" /> Đang diễn ra
            </button>
            <details className="group relative">
              <summary className="flex min-h-11 cursor-pointer list-none items-center gap-2 rounded-full bg-surface-elevated px-4 text-sm font-semibold text-ink transition hover:bg-surface focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                <CalendarDays aria-hidden="true" className="h-4 w-4" />
                {dateLabel}
                <ChevronDown aria-hidden="true" className="h-4 w-4 text-white/70 transition group-open:rotate-180" />
              </summary>
              <div className="absolute right-0 z-30 mt-2 grid w-72 gap-3 rounded-xl border border-border bg-surface p-4 shadow-card">
                <label className="grid gap-1.5 text-sm font-medium text-ink/80">Từ ngày (UTC)
                  <input type="date" value={from} onChange={(e) => updateParam('from', e.target.value)} className="h-11 min-w-0 rounded-lg border border-border bg-base px-3 text-sm text-ink" />
                </label>
                <label className="grid gap-1.5 text-sm font-medium text-ink/80">Đến ngày (UTC)
                  <input type="date" value={to} onChange={(e) => updateParam('to', e.target.value)} className="h-11 min-w-0 rounded-lg border border-border bg-base px-3 text-sm text-ink" />
                </label>
                <p className="text-xs leading-relaxed text-muted">Lọc theo ngày bắt đầu, tính cả hai ngày đã chọn. Giờ trên thẻ theo thiết bị.</p>
              </div>
            </details>
            <details className="group relative">
              <summary className="flex min-h-11 cursor-pointer list-none items-center gap-2 rounded-full bg-accent px-4 text-sm font-bold text-black transition hover:bg-accent-600 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                <Filter aria-hidden="true" className="h-4 w-4" /> Bộ lọc
                <ChevronDown aria-hidden="true" className="h-4 w-4 text-white/80 transition group-open:rotate-180" />
              </summary>
              <div className="absolute right-0 z-30 mt-2 grid w-[min(20rem,calc(100vw-2rem))] gap-3 rounded-xl border border-border bg-surface p-4 shadow-card">
                <label className="grid gap-1.5 text-sm font-medium text-ink/80">Tìm kiếm
                  <span className="relative">
                    <Search aria-hidden="true" className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
                    <input type="search" value={q} placeholder="Tên sự kiện, nghệ sĩ, địa điểm" onChange={(e) => updateParam('q', e.target.value)} className="h-11 w-full rounded-lg border border-border bg-base pl-10 pr-3 text-sm text-ink outline-none focus:border-accent" />
                  </span>
                </label>
                <label className="grid gap-1.5 text-sm font-medium text-ink/80">Danh mục
                  <select value={category} onChange={(e) => updateParam('category', e.target.value)} className="h-11 w-full rounded-lg border border-border bg-base px-3 text-sm text-ink">
                    <option value="">Tất cả danh mục</option>
                    {category && !EVENT_CATEGORIES.some((item) => item.slug === category) && <option value={category}>{category}</option>}
                    {EVENT_CATEGORIES.map((item) => <option key={item.slug} value={item.slug}>{item.name}</option>)}
                  </select>
                </label>
                <label className="grid gap-1.5 text-sm font-medium text-ink/80">Số sự kiện mỗi trang
                  <input type="number" min={1} max={100} step={1} value={pageSize}
                    onChange={(e) => updateParam('pageSize', String(boundedInteger(e.target.value, 12, 100)))} className="h-11 w-full rounded-lg border border-border bg-base px-3 text-sm text-ink" />
                </label>
                {hasFilters && <button type="button" onClick={clearFilters} className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border border-border px-3 text-sm font-semibold text-muted transition hover:bg-white/5 hover:text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"><X aria-hidden="true" className="h-4 w-4" />Xóa bộ lọc</button>}
              </div>
            </details>
            {activeCategoryNames && <button type="button" onClick={() => {
              const next = new URLSearchParams(searchParams);
              next.delete('category');
              next.delete('categories');
              next.set('page', '1');
              setSearchParams(next);
            }} className="inline-flex min-h-11 items-center gap-2 rounded-full bg-accent px-4 text-sm font-semibold text-black transition hover:bg-accent-600 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
              <X aria-hidden="true" className="h-3.5 w-3.5" />{activeCategoryNames}
            </button>}
          </div>
        </div>
        {invalidDates && <p role="alert" className="-mt-5 text-sm font-medium text-red-400">Ngày không hợp lệ. Chọn ngày bắt đầu không sau ngày kết thúc.</p>}

        {loading && events.length === 0 && <LoadingState label="Đang tải sự kiện..." />}
        {!loading && error && events.length === 0 && <ErrorState onRetry={() => setAttempt((value) => value + 1)} />}
        {error && events.length > 0 && (
          <div role="alert" className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-red-400/30 bg-red-400/10 px-3 py-2 text-sm text-red-100">
            <span>Không tải thêm được sự kiện. Danh sách bên dưới vẫn còn.</span>
            <button type="button" onClick={() => setAttempt((value) => value + 1)} className="font-semibold underline">Thử lại</button>
          </div>
        )}
        {!loading && !error && events.length === 0 && (
          <EmptyState title="Chưa tìm thấy sự kiện phù hợp" hint="Thử đổi danh mục, ngày hoặc từ khóa tìm kiếm nhé." />
        )}
        {events.length > 0 && (
          <div className="space-y-10">
            {ongoingEvents.length > 0 && <section aria-labelledby="ongoing-heading" className="space-y-4">
              <h2 id="ongoing-heading" className="flex items-center gap-2 text-base font-bold text-ink"><PlayCircle aria-hidden="true" className="h-4 w-4 text-accent" />Đang diễn ra</h2>
              <div className="grid grid-cols-1 gap-x-3 gap-y-7 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
                {ongoingEvents.map((event) => <CatalogEventCard key={event.id} event={event} ongoing onSelect={() => navigate(`/event/${event.id}`)} />)}
              </div>
            </section>}
            {upcomingEvents.length > 0 && <section aria-labelledby="upcoming-heading" className="space-y-4">
              <h2 id="upcoming-heading" className="flex items-center gap-2 text-base font-bold text-ink"><Clock3 aria-hidden="true" className="h-4 w-4 text-accent" />Sắp diễn ra</h2>
              <div className="grid grid-cols-1 gap-x-3 gap-y-7 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
                {upcomingEvents.map((event) => <CatalogEventCard key={event.id} event={event} onSelect={() => navigate(`/event/${event.id}`)} />)}
              </div>
            </section>}
            {pastEvents.length > 0 && <section aria-labelledby="past-heading" className="space-y-4 border-t border-border pt-8">
              <h2 id="past-heading" className="flex items-center gap-2 text-base font-bold text-ink"><Clock3 aria-hidden="true" className="h-4 w-4 text-muted" />Đã diễn ra</h2>
              <div className="grid grid-cols-1 gap-x-3 gap-y-7 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
                {pastEvents.map((event) => <CatalogEventCard key={event.id} event={event} past onSelect={() => navigate(`/event/${event.id}`)} />)}
              </div>
            </section>}
            {hasNext && <div className="flex justify-center">
              <button type="button" onClick={loadNextPage} disabled={loadingMore} className="inline-flex min-h-11 items-center gap-2 rounded-lg bg-accent px-6 text-sm font-bold text-black transition hover:bg-accent-600 disabled:opacity-60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent focus-visible:ring-offset-2 focus-visible:ring-offset-base">
                {loadingMore ? 'Đang tải…' : 'Xem thêm sự kiện'}
                <ChevronDown aria-hidden="true" className="h-4 w-4" />
              </button>
            </div>}
            <div ref={loadMoreRef} className="min-h-4 text-center" aria-live="polite">
              {loadingMore && <LoadingState label="Đang tải thêm sự kiện..." />}
            </div>
          </div>
        )}
      </div>
    </main>
  );
}
