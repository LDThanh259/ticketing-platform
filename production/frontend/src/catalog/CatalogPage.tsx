import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { catalogApi } from '../shared/catalogApi';
import CatalogEventCard from './CatalogEventCard';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { toDisplayEvent, type CatalogDisplayEvent } from './catalogUtils';

const EVENT_LIMIT = 500;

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
  const [downloadedCount, setDownloadedCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const [searchParams, setSearchParams] = useSearchParams();
  const navigate = useNavigate();
  const q = searchParams.get('q') ?? '';
  const category = searchParams.get('category') ?? '';
  const from = utcDay(searchParams.get('from'));
  const to = utcDay(searchParams.get('to'));
  const pageSize = boundedInteger(searchParams.get('pageSize'), 12, 100);
  const requestedPage = boundedInteger(searchParams.get('page'), 1, EVENT_LIMIT);
  const invalidDates = Boolean(
    (searchParams.get('from') && !from) || (searchParams.get('to') && !to) || (from && to && from > to),
  );

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(false);
    catalogApi.getPublicEvents(controller.signal)
      .then((list) => {
        if (controller.signal.aborted) return;
        setDownloadedCount(list.length);
        // ponytail: bound client work to 500; server pagination is needed to bound the download.
        setEvents(list.slice(0, EVENT_LIMIT).map((event) => ({
          ...toDisplayEvent(event),
          category: event.category?.trim() || 'Chưa phân loại',
        })));
      })
      .catch(() => { if (!controller.signal.aborted) setError(true); })
      .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [attempt]);

  const categories = useMemo(() => Array.from(new Set(events.map((event) => event.category)))
    .sort((a, b) => a.localeCompare(b, 'vi')), [events]);
  const filtered = useMemo(() => {
    if (invalidDates) return [];
    const term = q.trim().toLowerCase();
    const start = from ? Date.parse(`${from}T00:00:00Z`) : -Infinity;
    const end = to ? Date.parse(`${to}T00:00:00Z`) + 86400000 : Infinity;
    return events.filter((event) => {
      const time = Date.parse(event.startAt);
      return (!category || event.category === category)
        && (!term || `${event.title} ${event.location} ${event.category}`.toLowerCase().includes(term))
        && (!(from || to) || (time >= start && time < end));
    }).sort((a, b) => Date.parse(a.startAt) - Date.parse(b.startAt));
  }, [events, q, category, from, to, invalidDates]);
  const pageCount = Math.max(1, Math.ceil(filtered.length / pageSize));
  const page = Math.min(requestedPage, pageCount);
  const pageEvents = filtered.slice((page - 1) * pageSize, page * pageSize);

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
    if (key !== 'page') next.set('page', '1');
    setSearchParams(next);
  }

  const inputClass = 'rounded-lg border border-border bg-surface px-3 py-2 text-ink';
  return (
    <div className="min-h-full bg-base">
      <div className="mx-auto w-full max-w-page space-y-6 px-4 py-8">
        <header>
          <h1 className="text-2xl font-black text-ink">Sự kiện</h1>
          <p className="mt-2 text-sm text-muted">Khám phá sự kiện đã công bố và đã kết thúc.</p>
          <p className="mt-2 text-sm text-muted">
            Bộ lọc và phân trang chạy trên trình duyệt, tối đa 500 sự kiện đầu tiên. API vẫn trả về toàn bộ danh sách, chưa hỗ trợ lọc hay phân trang.
          </p>
          {!loading && !error && <p className="mt-2 text-sm text-muted">Đã tải {downloadedCount} sự kiện; tìm kiếm trong {events.length} sự kiện.</p>}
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
              {category && !categories.includes(category) && <option value={category}>{category}</option>}
              {categories.map((name) => <option key={name} value={name}>{name}</option>)}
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
        {!loading && !error && filtered.length === 0 && (
          <EmptyState title="Không tìm thấy sự kiện phù hợp" hint="Thử đổi bộ lọc hoặc từ khoá khác nhé!" />
        )}
        {!loading && !error && filtered.length > 0 && (
          <>
            <p role="status" className="text-sm text-muted">{filtered.length} kết quả · Trang {page} / {pageCount}</p>
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
              {pageEvents.map((event) => (
                <CatalogEventCard key={event.id} event={event} onSelect={() => navigate(`/event/${event.id}`)} />
              ))}
            </div>
            <nav aria-label="Phân trang" className="flex items-center gap-4">
              <button type="button" disabled={page === 1} onClick={() => updateParam('page', String(page - 1))} className={inputClass}>Trang trước</button>
              <span className="text-sm text-muted">Trang {page} / {pageCount}</span>
              <button type="button" disabled={page === pageCount} onClick={() => updateParam('page', String(page + 1))} className={inputClass}>Trang sau</button>
            </nav>
          </>
        )}
      </div>
    </div>
  );
}
