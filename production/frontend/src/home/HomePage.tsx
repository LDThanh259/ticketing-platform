import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Lightbulb, Map as MapIcon, Music, SearchX, Theater, Trophy } from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import type { Event, HeroBanner as HeroBannerItem, SpecialEvent } from '../types';
import type { CatalogDisplayEvent } from '../catalog/catalogUtils';
import HeroBanner from '../components/home/HeroBanner';
import SpecialEvents from '../components/home/SpecialEvents';
import TrendingEvents from '../components/home/TrendingEvents';
import WeekendEvents from '../components/home/WeekendEvents';
import EventSection from '../components/home/EventSection';
import { LoadingState } from '../components/ui/LoadingState';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { fetchHomeApiEvents } from './homeApi';
import { getHomeSections, type HomeSectionDefinition } from './homeSections';

const HOME_PAGE_SIZE = 20;

export const HOME_SECTIONS: HomeSectionDefinition[] = getHomeSections();

const sectionIcons: Record<string, JSX.Element> = {
  'live-music': <Music className="h-6 w-6 text-brand" />,
  'stage-art': <Theater className="h-6 w-6 text-brand" />,
  workshop: <Lightbulb className="h-6 w-6 text-brand" />,
  'travel-experience': <MapIcon className="h-6 w-6 text-brand" />,
  sport: <Trophy className="h-6 w-6 text-brand" />,
};

function toHomeEvent(event: CatalogDisplayEvent, rank?: number): Event {
  return {
    id: event.id,
    title: event.title,
    image: event.image,
    price: Number.isFinite(event.priceFrom) ? event.priceFrom : 0,
    // Bắt buộc mang theo: thẻ giá sẽ gắn nhãn theo đây, không tự đoán VND.
    currency: event.currency,
    date: event.dateLabel,
    badge: event.category,
    location: event.location,
    // BE trả cả sự kiện Completed; thẻ phải nói rõ để khách không tưởng còn bán vé.
    ended: event.status === 3 || Date.parse(event.endAt) < Date.now(),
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

/**
 * Homepage — keeps the Ticketbox-style home layout, backed only by the public
 * Catalog API. No mock event list is merged into production content.
 */
export function HomePage() {
  const [searchParams] = useSearchParams();
  const [events, setEvents] = useState<CatalogDisplayEvent[]>([]);
  const [sectionEvents, setSectionEvents] = useState<Record<string, CatalogDisplayEvent[]>>({});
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
      setSectionEvents({});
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
        if (page === 1) {
          setSectionEvents(Object.fromEntries(HOME_SECTIONS.map((section) => [
            section.key,
            result.items.filter((event) => section.kind === 'category'
              && event.categories.some((category) => section.query.categorySlugs?.includes(category.slug))),
          ])));
        }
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

  useEffect(() => {
    if (loading || events.length === 0) return;
    let active = true;
    const controller = new AbortController();
    const sectionPageSize = (section: HomeSectionDefinition) =>
      section.kind === 'special' || section.kind === 'date-range' || section.kind === 'uncategorized'
        ? 8
        : section.kind === 'trending'
          ? 4
          : 20;
    Promise.all(HOME_SECTIONS.map(async (section) => {
      try {
        const result = await fetchHomeApiEvents({
          q: qTrimmed || undefined,
          ...section.query,
          pageSize: sectionPageSize(section),
          signal: controller.signal,
        });
        return [section.key, result.items] as [string, CatalogDisplayEvent[]];
      } catch {
        return [
          section.key,
          events.filter((event) => section.kind === 'category'
            ? event.categories.some((category) => section.query.categorySlugs?.includes(category.slug))
            : section.kind === 'uncategorized'
              ? event.categories.length === 0
              : false),
        ] as [string, CatalogDisplayEvent[]];
      }
    })).then((results) => {
      if (!active) return;
      setSectionEvents(Object.fromEntries(results));
    });
    return () => {
      active = false;
      controller.abort();
    };
  }, [qTrimmed, attempt, loading, events]);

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
  for (const section of HOME_SECTIONS) {
    if (section.kind === 'special' || section.kind === 'trending' || section.kind === 'date-range' || section.kind === 'uncategorized') continue;
    const sectionItems = (sectionEvents[section.key] ?? []).filter((event) =>
      !q || `${event.title} ${event.location} ${event.category}`.toLowerCase().includes(q));
    if (sectionItems.length > 0) grouped.set(section.key, sectionItems.map(toHomeEvent));
  }
  const uncategorized = (sectionEvents.uncategorized ?? []).map((event, index) => toHomeEvent(event, index + 1)).filter(match);
  if (uncategorized.length > 0) grouped.set('uncategorized', uncategorized);
  const specialEvents = (sectionEvents.special ?? []).map(toHomeEvent).filter(match).map(toSpecialEvent);
  const trendingEvents = (sectionEvents.trending ?? []).map((event, index) => toHomeEvent(event, index + 1)).filter(match);
  const weekendEvents = (sectionEvents.weekend ?? []).map(toHomeEvent).filter(match);

  const catalogUrl = qTrimmed ? `/catalog?${new URLSearchParams({ q: qTrimmed })}` : '/catalog';

  return (
    <div className="min-h-full bg-base">
      {!loading && !error && q !== '' && (
        <div className="mx-auto w-full max-w-page px-4 pt-6">
          {visibleEvents.length > 0 ? (
            <p className="text-sm text-muted">
              Tìm thấy <span className="font-bold text-brand">{visibleEvents.length}</span> sự kiện cho &ldquo;{qRaw}&rdquo;
            </p>
          ) : (
            <div className="flex flex-col items-center gap-3 rounded-2xl bg-base-card px-6 py-14 text-center">
              <SearchX aria-hidden="true" className="h-10 w-10 text-muted" />
              <h1 className="text-lg font-bold text-white">Không tìm thấy sự kiện phù hợp</h1>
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

      {!loading && !error && q === '' && events.length === 0 && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <EmptyState title="Chưa có sự kiện" hint="Vui lòng quay lại sau." />
        </div>
      )}

      {!loading && !error && visibleEvents.length > 0 && (
        <>
          <HeroBanner banners={visibleEvents.slice(0, 4).map(toHeroBanner)} />
          <SpecialEvents events={specialEvents} moreHref="/catalog?featured=true" />
          {visibleEvents.length > 0 && trendingEvents.length > 0 && (
            <TrendingEvents events={trendingEvents} moreHref="/catalog?sort=trending" />
          )}
          {visibleEvents.length > 0 && weekendEvents.length > 0 && (
            <WeekendEvents
              weekend={weekendEvents}
              month={[]}
              moreHref={`/catalog?from=${encodeURIComponent(HOME_SECTIONS.find((section) => section.kind === 'date-range')?.query.from ?? '')}&to=${encodeURIComponent(HOME_SECTIONS.find((section) => section.kind === 'date-range')?.query.to ?? '')}`}
            />
          )}
          {/* Tạm ẩn box Vé bán lại; giữ lại để bật lại sau.
          {visibleEvents.length > 0 && <ResaleTicket filter={match} events={homeEvents.slice(0, 2)} />}
          */}

          {HOME_SECTIONS.filter((section) => section.kind === 'category' && grouped.has(section.key)).map((section) => {
            const slug = section.key;
            const list = grouped.get(slug) ?? [];
            const icon = sectionIcons[slug] ?? <Music className="h-6 w-6 text-brand" />;
            return (
              <EventSection
                key={slug || 'other'}
                id={slug}
                title={<span className="flex items-center gap-2.5">{icon}{section.title}</span>}
                showMore={section.showMore}
                moreHref={`/catalog?category=${encodeURIComponent(section.query.categorySlugs?.[0] ?? '')}`}
                events={list}
              />
            );
          }).concat(grouped.has('uncategorized') ? [(
            <EventSection
              key="uncategorized"
              title={<span className="flex items-center gap-2.5"><Music className="h-6 w-6 text-brand" />Chưa phân loại</span>}
              showMore
              moreHref="/catalog?uncategorized=true"
              events={grouped.get('uncategorized') ?? []}
            />
          )] : [])}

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
