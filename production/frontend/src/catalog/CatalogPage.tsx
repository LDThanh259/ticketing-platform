import { useEffect, useMemo, useState } from 'react';
import { CalendarRange, Loader2, MapPin, SearchX, SlidersHorizontal } from 'lucide-react';
import { catalogApi, type CatalogEventDto } from '../shared/catalogApi';
import CatalogEventCard from './CatalogEventCard';
import CatalogHero from './CatalogHero';
import {
  deriveCategories,
  toDisplayEvent,
  type CatalogDisplayEvent,
} from './catalogUtils';

interface CatalogPageProps {
  /** live search query from the header (optional) */
  searchQuery?: string;
  /** user clicked an event card/hero */
  onSelectEvent?: (eventId: string) => void;
}

/**
 * Catalog page — Ticketbox-style event explorer.
 * Loads public events from the backend Catalog API
 * (GET /api/catalog/events) and renders:
 *   hero banner → category chips → sort/filter row → responsive event grid.
 */
export default function CatalogPage({ searchQuery = '', onSelectEvent }: CatalogPageProps) {
  const [events, setEvents] = useState<CatalogDisplayEvent[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [category, setCategory] = useState('Tất cả');
  const [sort, setSort] = useState<'date' | 'price-asc' | 'price-desc'>('date');

  const q = searchQuery.trim().toLowerCase();

  // Load from the real API
  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);

    catalogApi
      .getPublicEvents(controller.signal)
      .then((list: CatalogEventDto[]) => {
        setEvents(list.map(toDisplayEvent));
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setError(
          err instanceof Error
            ? err.message
            : 'Không thể tải danh sách sự kiện. Vui lòng thử lại.',
        );
      })
      .finally(() => setLoading(false));

    return () => controller.abort();
  }, []);

  const categories = useMemo(() => deriveCategories(events), [events]);

  const filtered = useMemo(() => {
    let list = events;

    if (category !== 'Tất cả') {
      list = list.filter((e) => e.category === category);
    }

    if (q) {
      list = list.filter((e) =>
        `${e.title} ${e.location} ${e.category}`.toLowerCase().includes(q),
      );
    }

    switch (sort) {
      case 'price-asc':
        list = [...list].sort((a, b) => a.priceFrom - b.priceFrom);
        break;
      case 'price-desc':
        list = [...list].sort((a, b) => b.priceFrom - a.priceFrom);
        break;
      case 'date':
      default:
        list = [...list].sort(
          (a, b) => new Date(a.startAt).getTime() - new Date(b.startAt).getTime(),
        );
        break;
    }

    return list;
  }, [events, category, q, sort]);

  const featured = useMemo(
    () =>
      filtered.filter((e) => e.status === 2).slice(0, 1) ??
      filtered.slice(0, 1),
    [filtered],
  );

  const gridEvents = featured.length > 0 ? filtered.filter((e) => e.id !== featured[0].id) : filtered;

  return (
    <div className="min-h-full bg-base">
      {/* Header strip: title + breadcrumb-ish */}
      <div className="border-b border-border bg-surface/60">
        <div className="mx-auto flex w-full max-w-page items-center justify-between px-4 py-4">
          <div>
            <h1 className="text-2xl font-black text-ink">Sự kiện</h1>
            <p className="mt-0.5 text-sm text-muted">
              Khám phá các sự kiện, concert và trải nghiệm đang mở bán
            </p>
          </div>
          <span className="hidden items-center gap-2 rounded-full border border-border bg-base px-4 py-2 text-sm font-semibold text-muted sm:inline-flex">
            <CalendarRange className="h-4 w-4 text-accent" />
            {events.length} sự kiện
          </span>
        </div>
      </div>

      {/* Hero banner */}
      {!loading && !error && <CatalogHero featured={featured} onSelect={(ev) => onSelectEvent?.(ev.id)} />}

      {/* Toolbar */}
      <div className="mx-auto w-full max-w-page px-4 pt-6">
        <div className="flex flex-wrap items-center gap-3">
          {/* Category chips */}
          <div className="flex flex-1 gap-2 overflow-x-auto pb-1">
            {categories.map((cat) => (
              <button
                key={cat}
                type="button"
                className={`shrink-0 rounded-full border px-4 py-2 text-[13px] font-semibold transition ${
                  category === cat
                    ? 'border-accent bg-accent text-black shadow-glow'
                    : 'border-border bg-surface text-muted hover:border-accent/60 hover:text-accent'
                }`}
                onClick={() => setCategory(cat)}
              >
                {cat}
              </button>
            ))}
          </div>

          {/* Sort select */}
          <label className="flex items-center gap-2 text-sm text-muted">
            <SlidersHorizontal className="h-4 w-4 text-accent" />
            <select
              value={sort}
              onChange={(e) => setSort(e.target.value as typeof sort)}
              className="rounded-full border border-border bg-surface px-3 py-2 text-[13px] font-semibold text-ink outline-none transition focus:border-accent"
            >
              <option value="date">Sắp theo ngày</option>
              <option value="price-asc">Giá thấp → cao</option>
              <option value="price-desc">Giá cao → thấp</option>
            </select>
          </label>
        </div>
      </div>

      {/* Content */}
      <div className="mx-auto w-full max-w-page px-4 py-8">
        {loading && (
          <div className="flex flex-col items-center justify-center gap-3 py-24 text-muted">
            <Loader2 className="h-8 w-8 animate-spin text-accent" />
            <p className="text-sm">Đang tải sự kiện...</p>
          </div>
        )}

        {error && !loading && (
          <div className="flex flex-col items-center gap-3 rounded-2xl border border-dashed border-border bg-surface px-6 py-14 text-center">
            <SearchX className="h-10 w-10 text-muted" />
            <p className="text-lg font-bold text-ink">Không thể tải dữ liệu</p>
            <p className="max-w-md text-sm text-muted">{error}</p>
            <button
              type="button"
              onClick={() => window.location.reload()}
              className="mt-2 rounded-full bg-accent px-6 py-2.5 text-sm font-bold text-black transition hover:bg-accent-600"
            >
              Thử lại
            </button>
          </div>
        )}

        {!loading && !error && gridEvents.length === 0 && (
          <div className="flex flex-col items-center gap-3 rounded-2xl border border-dashed border-border bg-surface px-6 py-14 text-center">
            <SearchX className="h-10 w-10 text-muted" />
            <p className="text-lg font-bold text-ink">Không tìm thấy sự kiện phù hợp</p>
            <p className="text-sm text-muted">Thử đổi bộ lọc hoặc từ khoá khác nhé!</p>
          </div>
        )}

        {!loading && !error && gridEvents.length > 0 && (
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
            {gridEvents.map((event) => (
              <CatalogEventCard
                key={event.id}
                event={event}
                onSelect={() => onSelectEvent?.(event.id)}
              />
            ))}
          </div>
        )}
      </div>

      {/* Footer strip: venue info hint */}
      {!loading && !error && events.length > 0 && (
        <div className="mx-auto w-full max-w-page px-4 pb-8">
          <div className="flex items-center gap-2 rounded-2xl border border-border bg-surface px-5 py-4 text-sm text-muted">
            <MapPin className="h-4 w-4 shrink-0 text-accent" />
            <span>
              Địa điểm hiển thị theo thông tin venue từ hệ thống. Chi tiết chính xác xem trong trang sự kiện.
            </span>
          </div>
        </div>
      )}
    </div>
  );
}
