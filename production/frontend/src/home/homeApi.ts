import { catalogApi, type CatalogEventDto } from '../shared/catalogApi';
import { mediaUrl } from '../catalog/catalogUtils';
import type { Event } from '../types';

// ============================================================
// Map API CatalogEventDto → home Event type
// ============================================================

function formatDate(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const pad = (n: number) => n.toString().padStart(2, '0');
  return `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()}`;
}

function mapToEvent(dto: CatalogEventDto): Event {
  const minPrice =
    dto.shows?.length > 0
      ? Math.min(...dto.shows.flatMap((s) => s.ticketTypes.map((t) => t.price)))
      : 0;

  return {
    id: dto.id,
    title: dto.title,
    image: mediaUrl(dto.bannerMediaId) ?? '',
    price: minPrice,
    date: formatDate(dto.startAt),
    location: dto.mode === 1 ? 'Online' : dto.venueId ?? undefined,
  };
}

// ============================================================
// Category matching
// ============================================================

const CATEGORY_PATTERNS: [string, string][] = [
  ['music', 'Nhạc sống'],
  ['music', 'Music'],
  ['music', 'Concert'],
  ['music', 'Live'],
  ['art', 'Sân khấu'],
  ['art', 'Nghệ thuật'],
  ['art', 'Theater'],
  ['art', 'Art'],
  ['workshop', 'Hội thảo'],
  ['workshop', 'Workshop'],
  ['travel', 'Tham quan'],
  ['travel', 'Trải nghiệm'],
  ['travel', 'Travel'],
  ['travel', 'Tour'],
  ['sport', 'Thể thao'],
  ['sport', 'Sport'],
];

function matchCategory(category: string | undefined): string | null {
  if (!category) return null;
  const key = category.trim().toLowerCase();
  for (const [result, pattern] of CATEGORY_PATTERNS) {
    if (key.includes(pattern.toLowerCase())) {
      return result;
    }
  }
  return null;
}

// ============================================================
// Public API
// ============================================================

export interface HomeApiResult {
  /** API events grouped by section category — ready to merge */
  musicEvents: Event[];
  artEvents: Event[];
  workshopEvents: Event[];
  travelEvents: Event[];
  sportEvents: Event[];
  /** first 4 published events → trending */
  trendingEvents: Event[];
  /** upcoming events sorted by date → weekend */
  weekendEvents: Event[];
  monthEvents: Event[];
  /** any errors encountered during fetch */
  errors: string[];
}

/**
 * Fetch all published events from the Catalog API and distribute them into
 * the same category buckets used by the home page sections.
 *
 * Each section also includes a `hasApiData` flag so the caller can decide
 * whether to prepend API events before mock data.
 */
export async function fetchHomeApiEvents(): Promise<HomeApiResult> {
  const result: HomeApiResult = {
    musicEvents: [],
    artEvents: [],
    workshopEvents: [],
    travelEvents: [],
    sportEvents: [],
    trendingEvents: [],
    weekendEvents: [],
    monthEvents: [],
    errors: [],
  };

  try {
    const dtos = await catalogApi.getPublicEvents();

    // Only published events (status === 2)
    const published = dtos.filter((d) => d.status === 2);

    // Distribute by category
    const buckets: Record<string, Event[]> = {
      music: [],
      art: [],
      workshop: [],
      travel: [],
      sport: [],
    };

    for (const dto of published) {
      const cat = matchCategory(dto.category);
      const ev = mapToEvent(dto);
      if (cat && buckets[cat]) {
        buckets[cat].push(ev);
      } else {
        // Uncategorized goes to "music" as default
        buckets.music.push(ev);
      }
    }

    result.musicEvents = buckets.music;
    result.artEvents = buckets.art;
    result.workshopEvents = buckets.workshop;
    result.travelEvents = buckets.travel;
    result.sportEvents = buckets.sport;

    // Trending: first 4 published with rank
    result.trendingEvents = published.slice(0, 4).map((dto, i) => ({
      ...mapToEvent(dto),
      rank: i + 1,
      badge: 'Mở bán',
    }));

    // Weekend / Month: upcoming events sorted by date
    const upcoming = [...published].sort(
      (a, b) => new Date(a.startAt).getTime() - new Date(b.startAt).getTime(),
    );
    result.weekendEvents = upcoming.slice(0, 4).map(mapToEvent);
    result.monthEvents = upcoming.slice(4, 8).map(mapToEvent);
  } catch (err) {
    result.errors.push(
      err instanceof Error ? err.message : 'Không thể tải dữ liệu từ API',
    );
  }

  return result;
}