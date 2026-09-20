import { useCallback, useEffect, useRef, useState } from 'react';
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
  const categories = (searchParams.get('categories') ?? '').split(',').map((slug) => slug.trim()).filter(Boolean);
  const featured = searchParams.get('featured') === 'true';
  const sort = searchParams.get('sort') === 'trending' ? 'trending' as const : undefined;
  const uncategorized = searchParams.get('uncategorized') === 'true';
  const from = utcDay(searchParams.get('from'));
  const to = utcDay(searchParams.get('to'));
  const pageSize = boundedInteger(searchParams.get('pageSize'), 12, 100);
  const requestedPage = boundedInteger(searchParams.get('page'), 1, 10000);
  const invalidDates = Boolean(
    (searchParams.get('from') && !from) || (searchParams.get('to') && !to) || (from && to && from > to),
  );
  const queryKey = [q, category, categories.join(','), featured, sort, uncategorized, from, to, pageSize, invalidDates].join('|');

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
    const append = !isNewQuery && requestedPage > 1 && requestedPage > loadedPageRef.current;
    if (append) setLoadingMore(true);
    else setLoading(true);
    setError(false);
    catalogApi.getPublicEventsPaged({
      q: q || undefined,
      categorySlug: category || undefined,
      categorySlugs: categories,
      featured,
      sort,
      uncategorized,
      from: from || undefined,
      to: to || undefined,
      page: requestedPage,
      pageSize,
      signal: controller.signal,
    })
      .then((result) => {
        if (controller.signal.aborted) return;
        setTotalCount(result.totalCount);
        setPageCount(result.totalPages);
        setHasNext(result.hasNext);
        const nextEvents = (invalidDates ? [] : result.items).map(toDisplayEvent);
        setEvents((current) => {
          if (!append) return nextEvents;
          const byId = new Map(current.map((event) => [event.id, event]));
          nextEvents.forEach((event) => byId.set(event.id, event));
          return Array.from(byId.values());
        });
        loadedPageRef.current = requestedPage;
        queryKeyRef.current = queryKey;
      })
      .catch(() => { if (!controller.signal.aborted) setError(true); })
      .finally(() => {
        if (controller.signal.aborted) return;
        setLoading(false);
        setLoadingMore(false);
      });
    return () => controller.abort();
  }, [attempt, queryKey, q, category, categories.join(','), featured, sort, uncategorized, from, to, requestedPage, pageSize, invalidDates]);

  const page = Math.min(requestedPage, Math.max(pageCount, 1));

  // Keep malformed/out-of-range pagination URLs reloadable without adding history entries.
  useEffect(() => {
    if (loading || error) return;
    const next = new URLSearchParams(searchParams);
    if (next.has('page')) next.set('page', String(page));
    if (next.has('pageSize')) next.set('pageSize', String(pageSize));
    if (next.toString() !== searchParams.toString()) setSearchParams(next, { replace: true });
  }, [loading, error, page, pageSize, searchParams, setSearchParams]);

  function updateParam(key: string, value: string) {
    const next = new URLSearchParams(searchParams);
    if (value) next.set(key, value);
    else next.delete(key);
    if (key === 'category') next.delete('categories');
    if (key === 'categories') next.delete('category');
    if (key === 'category') {
      next.delete('featured');
      next.delete('sort');
      next.delete('uncategorized');
    }
    if (key !== 'page') next.set('page', '1');
    setSearchParams(next);
  }

  const loadNextPage = useCallback(() => {
    if (!hasNext || loading || loadingMore || requestedPage >= pageCount) return;
    updateParam('page', String(requestedPage + 1));
  }, [hasNext, loading, loadingMore, requestedPage, pageCount, searchParams, setSearchParams]);

  useEffect(() => {
    const target = loadMoreRef.current;
    if (!target || !hasNext || loading || loadingMore || error || typeof IntersectionObserver === 'undefined') return;
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadNextPage();
    }, { rootMargin: '600px 0px' });
    observer.observe(target);
    return () => observer.disconnect();
  }, [hasNext, loading, loadingMore, error, loadNextPage]);

  const inputClass = 'rounded-lg border border-border bg-surface px-3 py-2 text-ink';
  const activeCategoryNames = [category, ...categories]
    .filter((slug, index, list) => slug && list.indexOf(slug) === index)
    .map((slug) => EVENT_CATEGORIES.find((item) => item.slug === slug)?.name ?? slug)
    .join(', ');
  const sectionHeading = featured
    ? 'Sự kiện đặc biệt'
    : sort === 'trending'
      ? 'Xu hướng'
      : uncategorized
        ? 'Chưa phân loại'
        : from && to
          ? 'Cuối tuần này'
          : activeCategoryNames;
  return (
    <div className="min-h-full bg-base">
      <div className="mx-auto w-full max-w-page space-y-6 px-4 py-8">
        <header>
          <h1 className="text-2xl font-black text-ink">Sự kiện{sectionHeading && ` · ${sectionHeading}`}</h1>
          <p className="mt-2 text-sm text-muted">Khám phá sự kiện đã công bố và đã kết thúc.</p>
          <p className="mt-2 text-sm text-muted">
            Lọc và phân trang bằng API server. Kết quả được trả về đã lọc theo bộ tiêu chí.
          </p>
          {!loading && !error && <p className="mt-2 text-sm text-muted">Tổng cộng {totalCount} sự kiện; hiển thị {events.length} sự kiện trên trang này.</p>}
        </header>

        <div className="flex flex-wrap items-end gap-3">
          <label className="flex flex-col gap-1 text-sm text-muted">
            Tìm kiếm
            <input type="search" value={q} onChange={(e) => updateParam('q', e.target.value)} className={inputClass} />
          </label>
          <label className="flex flex-col gap-1 text-sm text-muted">
            Danh mục
            <select value={category} onChange={(e) => updateParam('category', e.target.value)} className={inputClass}>
              <option value="">Tất cả</option>
              {category && !EVENT_CATEGORIES.some((item) => item.slug === category) && <option value={category}>{category}</option>}
              {EVENT_CATEGORIES.map((item) => <option key={item.slug} value={item.slug}>{item.name}</option>)}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm text-muted">
            Từ ngày (UTC)
            <input type="date" value={from} onChange={(e) => updateParam('from', e.target.value)} className={inputClass} />
          </label>
          <label className="flex flex-col gap-1 text-sm text-muted">
            Đến ngày (UTC)
            <input type="date" value={to} onChange={(e) => updateParam('to', e.target.value)} className={inputClass} />
          </label>
          <label className="flex flex-col gap-1 text-sm text-muted">
            Số sự kiện mỗi trang
            <input type="number" min={1} max={100} step={1} value={pageSize}
              onChange={(e) => updateParam('pageSize', String(boundedInteger(e.target.value, 12, 100)))} className={inputClass} />
          </label>
        </div>
        <p className="text-sm text-muted">Lọc theo ngày bắt đầu sự kiện, bao gồm cả ngày đầu và ngày cuối (UTC).</p>
        {invalidDates && <p role="alert">Ngày không hợp lệ. Chọn ngày bắt đầu không sau ngày kết thúc.</p>}
        {loading && <LoadingState label="Đang tải sự kiện..." />}
        {!loading && error && <ErrorState onRetry={() => setAttempt((value) => value + 1)} />}
        {!loading && !error && events.length === 0 && (
          <EmptyState title="Không tìm thấy sự kiện phù hợp" hint="Thử đổi bộ lọc hoặc từ khoá khác nhé!" />
        )}
        {!loading && !error && events.length > 0 && (
          <>
            <p role="status" className="text-sm text-muted">{totalCount} kết quả · Đã tải {events.length}</p>
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
              {events.map((event) => (
                <CatalogEventCard key={event.id} event={event} onSelect={() => navigate(`/event/${event.id}`)} />
              ))}
            </div>
            <nav aria-label="Phân trang" className="flex items-center gap-4">
              <button type="button" disabled={page === 1} onClick={() => updateParam('page', String(page - 1))} className={inputClass}>Trang trước</button>
              <span className="text-sm text-muted">Trang {page} / {pageCount}</span>
              <button type="button" disabled={!hasNext || loadingMore} onClick={loadNextPage} className={inputClass}>Trang sau</button>
            </nav>
            <div ref={loadMoreRef} className="min-h-8 text-center" aria-live="polite">
              {loadingMore && <LoadingState label="Đang tải thêm sự kiện..." />}
              {!loadingMore && !hasNext && <p className="text-sm text-muted">Đã tải hết dữ liệu.</p>}
            </div>
          </>
        )}
      </div>
    </div>
  );
}