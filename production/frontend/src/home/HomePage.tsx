import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Lightbulb, Map as MapIcon, Music, SearchX, Theater, Trophy } from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import type { Event, HeroBanner as HeroBannerItem, SpecialEvent } from '../types';
import { getEventPresentation } from '../catalog/eventPresentation';
import type { CatalogDisplayEvent } from '../catalog/catalogUtils';
import HeroBanner from '../components/home/HeroBanner';
import SpecialEvents from '../components/home/SpecialEvents';
import TrendingEvents from '../components/home/TrendingEvents';
import WeekendEvents from '../components/home/WeekendEvents';
import EventSection from '../components/home/EventSection';
import { LoadingState } from '../components/ui/LoadingState';
import { EventGridSkeleton, EventLoadingStatus, HomeSectionSkeleton } from '../components/common/EventGridSkeleton';
import { EmptyState } from '../components/ui/EmptyState';
import { ErrorState } from '../shared/ErrorState';
import { fetchHomeApiEvents } from './homeApi';
import { getHomeSections, HOME_PREVIEW_SIZE, HOME_TRENDING_SIZE, type HomeSectionDefinition } from './homeSections';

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
  const presentation = getEventPresentation(event);
  return {
    id: event.id,
    title: event.title,
    image: event.image,
    price: presentation.price,
    statusBadges: presentation.badges,
    // Bắt buộc mang theo: thẻ giá sẽ gắn nhãn theo đây, không tự đoán VND.
    currency: event.currency,
    date: event.dateLabel,
    badge: event.category,
    location: event.location,
    // BE trả cả sự kiện Completed; thẻ phải nói rõ để khách không tưởng còn bán vé.
    ended: presentation.lifecycle === 'past',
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
    statusBadges: event.statusBadges,
  };
}

function toSpecialEvent(event: Event): SpecialEvent {
  return {
    id: event.id,
    image: event.image,
    title: event.title,
    date: event.date,
    statusBadges: event.statusBadges,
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
  // Sections whose preview fetch has settled (success or failure). Hero selection
  // waits for the featured preview to settle before falling back, so a slow
  // featured response cannot flash trending/feed banners first.
  const [settledSections, setSettledSections] = useState<Record<string, boolean>>({});
  const [page, setPage] = useState(1);
  const [hasNext, setHasNext] = useState(false);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [error, setError] = useState(false);
  const [moreError, setMoreError] = useState(false);
  const autoLoads = useRef(0);
  const pagingRef = useRef(false);
  const [attempt, setAttempt] = useState(0);
  const [previewAttempt, setPreviewAttempt] = useState(0);
  const loadMoreRef = useRef<HTMLDivElement | null>(null);
  const lastQueryRef = useRef('');
  const qRaw = searchParams.get('q') ?? '';
  const qTrimmed = qRaw.trim();

  useEffect(() => {
    if (lastQueryRef.current !== qTrimmed) {
      lastQueryRef.current = qTrimmed;
      setEvents([]);
      setSectionEvents({});
      setSettledSections({});
      autoLoads.current = 0;
      setHasNext(false);
      if (page !== 1) {
        setPage(1);
        return;
      }
    }

    const controller = new AbortController();
    setError(false);
    setMoreError(false);
    pagingRef.current = true;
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
        const matchesSection = (event: CatalogDisplayEvent, section: HomeSectionDefinition) =>
          section.kind === 'category'
            ? event.categories.some((category) => section.query.categorySlugs?.includes(category.slug))
            : section.kind === 'uncategorized' && event.categories.length === 0;
        // Previews chạy song song nên có thể về trước feed: luôn gộp vào dữ liệu đang có,
        // không ghi đè (state section đã được reset khi đổi từ khoá).
        setSectionEvents((current) => Object.fromEntries(HOME_SECTIONS.map((section) => {
          const items = new Map((current[section.key] ?? []).map((event) => [event.id, event]));
          const matching = result.items.filter((event) => matchesSection(event, section));
          (page === 1 ? matching.slice(0, HOME_PREVIEW_SIZE) : matching).forEach((event) => items.set(event.id, event));
          return [section.key, Array.from(items.values())];
        })));
      })
      .catch(() => {
        if (controller.signal.aborted) return;
        if (page === 1) setError(true);
        else setMoreError(true);
      })
      .finally(() => {
        if (controller.signal.aborted) return;
        setLoading(false);
        setLoadingMore(false);
        pagingRef.current = false;
      });
    return () => controller.abort();
  }, [attempt, page, qTrimmed]);

  useEffect(() => {
    const controller = new AbortController();
    // Publish previews independently and in parallel with the first feed page, so
    // sections do not wait an extra round trip; a slow section cannot block the others.
    // This controller survives pagination, which only fetches the next general page.
    for (const section of HOME_SECTIONS) {
      void fetchHomeApiEvents({
        q: qTrimmed || undefined, ...section.query,
        pageSize: section.kind === 'trending' ? HOME_TRENDING_SIZE : HOME_PREVIEW_SIZE,
        signal: controller.signal,
      }).then((preview) => {
        if (controller.signal.aborted) return;
        setSectionEvents((current) => {
          const items = new Map(preview.items.map((event) => [event.id, event]));
          if (section.kind === 'category' || section.kind === 'uncategorized') {
            for (const event of current[section.key] ?? []) {
              if (!items.has(event.id)) items.set(event.id, event);
            }
          }
          return { ...current, [section.key]: Array.from(items.values()) };
        });
        setSettledSections((current) => ({ ...current, [section.key]: true }));
      }).catch(() => {
        if (controller.signal.aborted) return;
        // Keep initial category previews if a section is unavailable; still mark
        // settled so hero fallback does not block on a failed featured fetch.
        setSettledSections((current) => ({ ...current, [section.key]: true }));
      });
    }
    return () => controller.abort();
  }, [previewAttempt, qTrimmed]);

  const loadNextPage = useCallback(() => {
    if (!hasNext || loading || loadingMore || pagingRef.current) return;
    pagingRef.current = true;
    setPage((value) => value + 1);
  }, [hasNext, loading, loadingMore]);

  useEffect(() => {
    const target = loadMoreRef.current;
    if (!target || !hasNext || loading || loadingMore || moreError || autoLoads.current >= 2 || typeof IntersectionObserver === 'undefined') return;
    const observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting) && !pagingRef.current && autoLoads.current < 2) {
        autoLoads.current += 1;
        loadNextPage();
      }
    }, { rootMargin: '600px 0px' });
    observer.observe(target);
    return () => observer.disconnect();
  }, [hasNext, loadNextPage, loading, loadingMore, moreError]);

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
    if (sectionItems.length > 0) grouped.set(section.key, sectionItems.map((event) => toHomeEvent(event)));
  }
  const uncategorized = (sectionEvents.uncategorized ?? []).map((event, index) => toHomeEvent(event, index + 1)).filter(match);
  if (uncategorized.length > 0) grouped.set('uncategorized', uncategorized);
  const specialEvents = (sectionEvents.special ?? []).map((event) => toHomeEvent(event)).filter(match).map(toSpecialEvent);
  const trendingEvents = (sectionEvents.trending ?? []).map((event, index) => toHomeEvent(event, index + 1)).filter(match);
  // Hero slides share the section pipeline: featured (admin-curated) first, then
  // trending, then the general feed. Wait until the featured preview settles —
  // success or failure — before picking a fallback source, so the slide never
  // flashes the wrong pool while the curated fetch is still in flight.
  const heroSource = !settledSections.special
    ? 'pending'
    : sectionEvents.special?.length
      ? 'featured'
      : sectionEvents.trending?.length
        ? 'trending'
        : 'feed';
  const heroEvents = (
    heroSource === 'featured'
      ? (sectionEvents.special ?? [])
      : heroSource === 'trending'
        ? (sectionEvents.trending ?? [])
        : heroSource === 'feed'
          ? events
          : []
  ).map((event) => toHomeEvent(event)).filter(match);
  const weekendEvents = (sectionEvents.weekend ?? []).map((event) => toHomeEvent(event)).filter(match);

  const catalogUrl = qTrimmed ? `/catalog?${new URLSearchParams({ q: qTrimmed })}` : '/catalog';

  return (
    <main className="min-h-full bg-base">
      <h1 className="sr-only">Khám phá sự kiện</h1>
      <EventLoadingStatus loading={loading} />
      {!loading && !error && q !== '' && (
        <div className="mx-auto w-full max-w-page px-4 pt-6">
          {visibleEvents.length > 0 ? (
            <p className="text-sm text-muted">
              Tìm thấy <span className="font-bold text-brand">{visibleEvents.length}</span> sự kiện cho &ldquo;{qRaw}&rdquo;
            </p>
          ) : (
            <div className="flex flex-col items-center gap-3 rounded-2xl bg-base-card px-6 py-14 text-center">
              <SearchX aria-hidden="true" className="h-10 w-10 text-muted" />
              <h2 className="text-lg font-bold text-white">Không tìm thấy sự kiện phù hợp</h2>
              <p className="text-sm text-muted">Thử tìm kiếm với từ khoá khác nhé!</p>
            </div>
          )}
        </div>
      )}

      {loading && (
        <div className="mx-auto w-full max-w-page px-4 pt-5 sm:pt-6">
          <EventGridSkeleton hero />
        </div>
      )}

      {!loading && error && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <ErrorState onRetry={() => {
            setSettledSections({});
            setAttempt((value) => value + 1);
            setPreviewAttempt((value) => value + 1);
          }} />
        </div>
      )}

      {!loading && !error && q === '' && events.length === 0 && (
        <div className="mx-auto w-full max-w-page px-4 py-12">
          <EmptyState title="Chưa có sự kiện" hint="Vui lòng quay lại sau." />
        </div>
      )}

      {!loading && !error && visibleEvents.length > 0 && (
        <>
          {heroSource === 'pending'
            ? <HomeSectionSkeleton kind="hero" title="Sự kiện nổi bật" />
            : <HeroBanner banners={heroEvents.slice(0, 4).map(toHeroBanner)} />}
          {settledSections.special
            ? <SpecialEvents events={specialEvents} moreHref="/catalog?featured=true" />
            : <HomeSectionSkeleton kind="special" title="Sự kiện đặc biệt" />}
          {visibleEvents.length > 0 && (settledSections.trending
            ? trendingEvents.length > 0 && <TrendingEvents events={trendingEvents} moreHref="/catalog?sort=trending" />
            : <HomeSectionSkeleton kind="trending" title="Sự kiện xu hướng" />)}
          {visibleEvents.length > 0 && (settledSections.weekend
            ? weekendEvents.length > 0 && <WeekendEvents
                weekend={weekendEvents}
                month={[]}
                moreHref={`/catalog?from=${encodeURIComponent(HOME_SECTIONS.find((section) => section.kind === 'date-range')?.query.from ?? '')}&to=${encodeURIComponent(HOME_SECTIONS.find((section) => section.kind === 'date-range')?.query.to ?? '')}`}
              />
            : <HomeSectionSkeleton kind="weekend" title="Sự kiện cuối tuần" />)}
          {/* Tạm ẩn box Vé bán lại; giữ lại để bật lại sau.
          {visibleEvents.length > 0 && <ResaleTicket filter={match} events={homeEvents.slice(0, 2)} />}
          */}

          {HOME_SECTIONS.filter((section) => section.kind === 'category').map((section) => {
            const slug = section.key;
            const list = grouped.get(slug);
            if (list) {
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
            }
            if (!settledSections[section.key]) {
              return <HomeSectionSkeleton key={`skeleton-${section.key}`} kind="grid" title={section.title} />;
            }
            return null;
          })}
          {grouped.has('uncategorized') ? (
            <EventSection
              key="uncategorized"
              title={<span className="flex items-center gap-2.5"><Music className="h-6 w-6 text-brand" />Chưa phân loại</span>}
              showMore
              moreHref="/catalog?uncategorized=true"
              events={grouped.get('uncategorized') ?? []}
            />
          ) : !settledSections.uncategorized ? (
            <HomeSectionSkeleton kind="grid" title="Chưa phân loại" />
          ) : null}

          <div className="mx-auto w-full max-w-page px-4 py-10 text-center">
            <Link className="inline-flex rounded-full bg-brand px-5 py-2.5 text-sm font-bold text-black transition hover:bg-brand/90" to={catalogUrl}>
              Xem tất cả sự kiện
            </Link>
            <div ref={loadMoreRef} className="mt-6 min-h-6" aria-live="polite">
              {loadingMore && <LoadingState label="Đang tải thêm sự kiện..." />}
              {moreError && <div role="alert" className="space-y-2 text-sm text-muted">
                <p>Không tải thêm được sự kiện. Các sự kiện đã tải vẫn còn.</p>
                <button type="button" className="min-h-11 font-semibold text-brand underline" onClick={() => setAttempt((value) => value + 1)}>Thử lại</button>
              </div>}
              {!loadingMore && hasNext && !moreError && (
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
    </main>
  );
}
