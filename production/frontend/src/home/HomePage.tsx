import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Lightbulb, Map as MapIcon, Music, SearchX, Theater, Trophy } from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import type { Event, HeroBanner as HeroBannerItem, SpecialEvent } from '../types';
import type { CatalogDisplayEvent } from '../catalog/catalogUtils';
import HeroBanner from '../components/home/HeroBanner';
import SpecialEvents from '../components/home/SpecialEvents';
import TrendingEvents from '../components/home/TrendingEvents';
import WeekendEvents from '../components/home/WeekendEvents';
import ResaleTicket from '../components/home/ResaleTicket';
import EventSection from '../components/home/EventSection';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { fetchHomeApiEvents } from './homeApi';

const HOME_PAGE_SIZE = 20;

const sectionIcons = {
  music: <Music className="h-6 w-6 text-brand" />,
  art: <Theater className="h-6 w-6 text-brand" />,
  workshop: <Lightbulb className="h-6 w-6 text-brand" />,
  travel: <MapIcon className="h-6 w-6 text-brand" />,
  sport: <Trophy className="h-6 w-6 text-brand" />,
};

function toHomeEvent(event: CatalogDisplayEvent, rank?: number): Event {
  return {
    id: event.id,
    title: event.title,
    image: event.image,
    price: Number.isFinite(event.priceFrom) ? event.priceFrom : 0,
    date: event.dateLabel,
    badge: event.category,
    location: event.location,
    rank,
  };
}

function toHeroBanner(event: Event): HeroBannerItem {
  return {
    id: event.id,
    image: event.image,
    title: event.title,
    date: event.date,
    location: event.location ?? 'Địa điểm sẽ cập nhật',
  };
}

function toSpecialEvent(event: Event): SpecialEvent {
  return {
    id: event.id,
    image: event.image,
    title: event.title,
    date: event.date,
  };
}

function sectionKey(category: string): keyof typeof sectionIcons | 'other' {
  const normalized = category.toLowerCase();
  if (normalized.includes('nhạc') || normalized.includes('music')) return 'music';
  if (normalized.includes('sân khấu') || normalized.includes('nghệ thuật') || normalized.includes('art')) return 'art';
  if (normalized.includes('workshop') || normalized.includes('hội thảo')) return 'workshop';
  if (normalized.includes('tham quan') || normalized.includes('travel') || normalized.includes('trải nghiệm')) return 'travel';
  if (normalized.includes('thể thao') || normalized.includes('sport')) return 'sport';
  return 'other';
}

/**
 * Homepage — keeps the Ticketbox-style home layout, backed only by the public
 * Catalog API. No mock event list is merged into production content.
 */
export function HomePage() {
  const [searchParams] = useSearchParams();
  const [events, setEvents] = useState<CatalogDisplayEvent[]>([]);
  const [page, setPage] = useState(1);
  const [hasNext, setHasNext] = useState(false);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const loadMoreRef = useRef<HTMLDivElement | null>(null);
  const lastQueryRef = useRef('');
  const qRaw = searchParams.get('q') ?? '';
  const qTrimmed = qRaw.trim();

  useEffect(() => {
    if (lastQueryRef.current !== qTrimmed) {
      lastQueryRef.current = qTrimmed;
      setEvents([]);
      setHasNext(false);
      if (page !== 1) {
        setPage(1);
        return;
      }
    }

    const controller = new AbortController();
    setError(false);
    if (page === 1) setLoading(true);
    else setLoadingMore(true);

    fetchHomeApiEvents({
      q: qTrimmed || undefined,
      page,
      pageSize: HOME_PAGE_SIZE,
      signal: controller.signal,
    })
      .then((result) => {
        if (controller.signal.aborted) return;
        setHasNext(result.hasNext);
        setEvents((current) => {
          if (page === 1) return result.items;
          const byId = new Map(current.map((event) => [event.id, event]));
          for (const event of result.items) byId.set(event.id, event);
          return Array.from(byId.values());
        });
      })
      .catch(() => {
        if (controller.signal.aborted) return;
        if (page === 1) setError(true);
        else setHasNext(false);
      })
      .finally(() => {
        if (controller.signal.aborted) return;
        setLoading(false);
        setLoadingMore(false);
      });
    return () => controller.abort();
  }, [attempt, page, qTrimmed]);

  const loadNextPage = useCallback(() => {
    if (!hasNext || loading || loadingMore) return;
    setPage((value) => value + 1);
  }, [hasNext, loading, loadingMore]);

  useEffect(() => {
    const target = loadMoreRef.current;
    if (!target || !hasNext || loading || loadingMore) return;
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadNextPage();
    }, { rootMargin: '600px 0px' });
    observer.observe(target);
    return () => observer.disconnect();
  }, [hasNext, loadNextPage, loading, loadingMore]);

  const q = qTrimmed.toLowerCase();

  const homeEvents = useMemo(
    () => events.map((event, index) => toHomeEvent(event, index + 1)),
    [events],
  );

  const match = (event: Event) =>
    !q || `${event.title} ${event.location ?? ''} ${event.badge ?? ''}`.toLowerCase().includes(q);

  const visibleEvents = homeEvents.filter(match);
  const grouped = new Map<string, Event[]>();
  for (const event of visibleEvents) {
    const category = event.badge ?? 'Sự kiện';
    const group = grouped.get(category) ?? [];
    group.push(event);
    grouped.set(category, group);
  }

  const catalogUrl = qTrimmed ? `/catalog?${new URLSearchParams({ q: qTrimmed })}` : '/catalog';

  return (
    <div className="min-h-full bg-base">
      {q !== '' && (
        <div className="mx-auto w-full max-w-page px-4 pt-6">
          {visibleEvents.length > 0 ? (
            <p className="text-sm text-muted">
              Tìm thấy <span className="font-bold text-brand">{visibleEvents.length}</span> sự kiện cho &ldquo;{qRaw}&rdquo;
            </p>
          ) : (
            <div className="flex flex-col items-center gap-3 rounded-2xl bg-base-card px-6 py-14 text-center">
              <SearchX className="h-10 w-10 text-muted" />
              <p className="text-lg font-bold text-white">Không tìm thấy sự kiện phù hợp</p>
              <p className="text-sm text-muted">Thử tìm kiếm với từ khoá khác nhé!</p>
            </div>
          )}
        </div>
      )}

      {loading && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <LoadingState label="Đang tải sự kiện..." />
        </div>
      )}

      {!loading && error && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <ErrorState onRetry={() => setAttempt((value) => value + 1)} />
        </div>
      )}

      {!loading && !error && events.length === 0 && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <EmptyState title="Chưa có sự kiện" hint="Vui lòng quay lại sau." />
        </div>
      )}

      {!loading && !error && events.length > 0 && (
        <>
          <HeroBanner banners={visibleEvents.slice(0, 4).map(toHeroBanner)} />
          <SpecialEvents events={visibleEvents.slice(0, 8).map(toSpecialEvent)} />
          {visibleEvents.length > 0 && <TrendingEvents filter={match} events={homeEvents.slice(0, 4)} />}
          {visibleEvents.length > 0 && (
            <WeekendEvents filter={match} weekend={homeEvents.slice(0, 8)} month={homeEvents.slice(0, 8)} />
          )}
          {visibleEvents.length > 0 && <ResaleTicket filter={match} events={homeEvents.slice(0, 2)} />}

          {Array.from(grouped, ([category, list]) => {
            const key = sectionKey(category);
            const icon = key === 'other' ? <Music className="h-6 w-6 text-brand" /> : sectionIcons[key];
            return (
              <EventSection
                key={category}
                id={key === 'other' ? undefined : key}
                title={<span className="flex items-center gap-2.5">{icon}{category}</span>}
                events={list}
              />
            );
          })}

          <div className="mx-auto w-full max-w-page px-4 py-10 text-center">
            <Link className="inline-flex rounded-full bg-brand px-5 py-2.5 text-sm font-bold text-black transition hover:bg-brand/90" to={catalogUrl}>
              Xem tất cả sự kiện
            </Link>
            <div ref={loadMoreRef} className="mt-6 min-h-6" aria-live="polite">
              {loadingMore && <LoadingState label="Đang tải thêm sự kiện..." />}
              {!loadingMore && hasNext && (
                <button
                  type="button"
                  onClick={loadNextPage}
                  className="rounded-full border border-white/15 px-4 py-2 text-sm font-semibold text-white transition hover:border-brand hover:text-brand"
                >
                  Tải thêm
                </button>
              )}
            </div>
          </div>
        </>
      )}
    </div>
  );
}
