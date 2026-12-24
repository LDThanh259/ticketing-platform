import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { catalogApi } from '../shared/catalogApi';
import type { CatalogEventDto, OrganizerEventFacets, OrganizerEventSort, OrganizerEventStatusFilter, PagedResult, VenueDto } from '../shared/catalogApi';
import { getCurrentOrganizationId } from '../shared/organizationContext';

// ============================================================
// Venue cache (simple in-memory)
// ============================================================

const venueCache = new Map<string, VenueDto>();

async function fetchVenue(id: string): Promise<VenueDto | undefined> {
  if (venueCache.has(id)) return venueCache.get(id);
  try {
    const venue = await catalogApi.getVenue(id);
    venueCache.set(id, venue);
    return venue;
  } catch {
    return undefined;
  }
}

function venueAddress(venue: VenueDto): string | undefined {
  const parts = [venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean);
  return parts.length ? parts.join(', ') : undefined;
}

// ============================================================
// Organizer event view model
// ============================================================

export interface OrganizerEventDisplay {
  id: string;
  title: string;
  status: EventStatusLabel;
  bannerMediaId?: string;
  startAt: string;
  endAt: string;
  /** Múi giờ IANA để hiển thị giờ diễn. */
  timeZone?: string;
  /** 0 = Offline, 1 = Online */
  mode: number;
  /** venue id (để edit pre-fill) */
  venueId?: string;
  venueName?: string;
  venueAddress?: string;
  shows: CatalogEventDto['shows'];
}

export type EventStatusLabel = 'upcoming' | 'live' | 'past' | 'pending' | 'draft' | 'cancelled';

/** Map backend EventStatusNumber → frontend status label. */
function mapStatus(status: number, now: number, startAt: string, endAt: string): EventStatusLabel {
  // 0=Draft 1=PendingReview 2=Published 3=Completed 4=Cancelled
  switch (status) {
    case 0:
      return 'draft';
    case 1:
      return 'pending';
    case 2:
      // Published nhưng đã qua EndAt vẫn là "đã qua" — cùng quy tắc server dùng cho tab.
      if (Date.parse(endAt) < now) return 'past';
      return Date.parse(startAt) <= now ? 'live' : 'upcoming';
    case 3:
      return 'past';
    case 4:
      // Sự kiện bị hủy KHÔNG phải "đã qua": nó có tab riêng để người tổ chức không tưởng
      // sự kiện đã diễn ra. Trước đây map về 'past' là hiển thị sai sự thật.
      return 'cancelled';
    default:
      return 'draft';
  }
}

export interface OrganizerEventPage {
  events: OrganizerEventDisplay[];
  /** Số đếm mỗi tab; null khi không yêu cầu hoặc server chưa trả. */
  facets: OrganizerEventFacets | null;
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

export interface UseOrganizerEventsOptions {
  enabled?: boolean;
  /** Tab trạng thái — server lọc, không lọc ở client. */
  status?: OrganizerEventStatusFilter;
  /** Từ khóa; hook debounce trước khi gửi. */
  keyword?: string;
  page?: number;
  pageSize?: number;
  /** Bỏ qua debounce (test hoặc khi cần tìm ngay). */
  immediate?: boolean;
  /** Yêu cầu số đếm mỗi tab từ server. */
  includeFacets?: boolean;
  /** Khoảng thời gian diễn (ISO UTC) và địa điểm — server lọc, facet cùng phạm vi. */
  from?: string;
  to?: string;
  venueId?: string;
  sort?: OrganizerEventSort;
}

/** Độ trễ ô tìm kiếm: đủ để gõ xong một từ, ngắn để không tạo cảm giác "chết". */
export const KEYWORD_DEBOUNCE_MS = 350;

const EMPTY_PAGE = (pageSize: number): OrganizerEventPage => ({
  events: [],
  facets: null,
  totalCount: 0,
  pageNumber: 1,
  pageSize,
  totalPages: 0,
  hasNext: false,
  hasPrevious: false,
});

export function useOrganizerEvents({
  enabled = true,
  status = 'upcoming',
  keyword = '',
  page = 1,
  pageSize = 5,
  immediate = false,
  includeFacets = false,
  from,
  to,
  venueId,
  sort,
}: UseOrganizerEventsOptions = {}) {
  const [debouncedKeyword, setDebouncedKeyword] = useState(keyword);
  const [data, setData] = useState<OrganizerEventPage>(() => EMPTY_PAGE(pageSize));
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [organizationId, setOrganizationId] = useState(getCurrentOrganizationId());
  const mountedRef = useRef(true);
  const requestVersion = useRef(0);

  // Debounce từ khóa. `immediate` bỏ qua để test không phải đợi timer.
  useEffect(() => {
    if (immediate || KEYWORD_DEBOUNCE_MS <= 0) {
      setDebouncedKeyword(keyword);
      return;
    }
    const timer = setTimeout(() => setDebouncedKeyword(keyword), KEYWORD_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [keyword, immediate]);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    if (!enabled) {
      setData(EMPTY_PAGE(pageSize));
      setLoading(false);
      return;
    }
    if (!organizationId) {
      setData(EMPTY_PAGE(pageSize));
      setError('Vui lòng chọn organization trước khi tải sự kiện.');
      setLoading(false);
      return;
    }
    setLoading(true);
    setError(null);
    try {
      // Lọc + đếm + phân trang đều ở server. Client KHÔNG tải toàn bộ events về rồi lọc.
      const result: PagedResult<CatalogEventDto> & { facets?: OrganizerEventFacets | null } = await catalogApi.getMyEventsPaged({
        q: debouncedKeyword.trim() || undefined,
        status,
        page,
        pageSize,
        ...(includeFacets ? { includeFacets: true } : {}),
        ...(from ? { from } : {}),
        ...(to ? { to } : {}),
        ...(venueId ? { venueId } : {}),
        ...(sort ? { sort } : {}),
      });
      if (!mountedRef.current || version !== requestVersion.current) return;

      const now = Date.now();
      const events = result.items.map<OrganizerEventDisplay>((dto) => {
        const venue = dto.venueSnapshot ?? (dto.venueId ? venueCache.get(dto.venueId.toString()) : undefined);
        return {
          id: dto.id,
          title: dto.title,
          status: mapStatus(dto.status, now, dto.startAt, dto.endAt),
          bannerMediaId: dto.bannerMediaId ?? undefined,
          startAt: dto.startAt,
          endAt: dto.endAt,
          timeZone: dto.timeZone,
          mode: dto.mode,
          venueId: dto.venueId?.toString(),
          venueName: venue?.name,
          venueAddress: venue ? venueAddress(venue) : undefined,
          shows: dto.shows ?? [],
        };
      });

      // Nhãn địa điểm là thông tin phụ: tải sau, thiếu thì vẫn hiện sự kiện.
      const venueIds = [...new Set(result.items.filter((dto) => !dto.venueSnapshot).map((dto) => dto.venueId?.toString()).filter(Boolean))] as string[];
      if (venueIds.length) {
        await Promise.allSettled(venueIds.map((id) => fetchVenue(id)));
        if (!mountedRef.current || version !== requestVersion.current) return;
      }

      if (mountedRef.current && version === requestVersion.current) {
        const withVenues = result.items.map<OrganizerEventDisplay>((dto, index) => {
          const display = events[index];
          const venue = dto.venueSnapshot ?? (dto.venueId ? venueCache.get(dto.venueId.toString()) : undefined);
          return venue ? { ...display, venueName: venue.name, venueAddress: venueAddress(venue) } : display;
        });
        setData({
          events: withVenues,
          facets: result.facets ?? null,
          totalCount: result.totalCount,
          pageNumber: result.pageNumber,
          pageSize: result.pageSize,
          totalPages: result.totalPages,
          hasNext: result.hasNext,
          hasPrevious: result.hasPrevious,
        });
      }
    } catch (err) {
      if (mountedRef.current && version === requestVersion.current) {
        setError(err instanceof Error ? err.message : 'Không thể tải danh sách sự kiện');
      }
    } finally {
      if (mountedRef.current && version === requestVersion.current) setLoading(false);
    }
  }, [enabled, organizationId, debouncedKeyword, status, page, pageSize, includeFacets, from, to, venueId, sort]);

  useEffect(() => {
    const onOrganizationChanged = () => {
      requestVersion.current += 1;
      setData(EMPTY_PAGE(pageSize));
      setError(null);
      setLoading(true);
      setOrganizationId(getCurrentOrganizationId());
    };
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    return () => window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
    // pageSize chỉ dùng để dựng placeholder rỗng; đổi nó đã đi qua load().
  }, [pageSize]);

  useEffect(() => {
    mountedRef.current = true;
    load();
    return () => {
      mountedRef.current = false;
    };
  }, [load]);

  return useMemo(
    () => ({ ...data, loading, error, reload: load }),
    [data, loading, error, load],
  );
}
