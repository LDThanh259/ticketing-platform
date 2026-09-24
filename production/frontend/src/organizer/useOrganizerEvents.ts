import { useCallback, useEffect, useRef, useState } from 'react';
import { catalogApi } from '../shared/catalogApi';
import type { CatalogEventDto, VenueDto } from '../shared/catalogApi';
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

// ============================================================
// Organizer event with enriched venue info
// ============================================================

export interface OrganizerEventDisplay {
  id: string;
  title: string;
  status: EventStatusLabel;
  bannerMediaId?: string;
  startAt: string;
  endAt: string;
  /** 0 = Offline, 1 = Online */
  mode: number;
  /** venue id (để edit pre-fill) */
  venueId?: string;
  venueName?: string;
  venueAddress?: string;
  /** số vé đã bán (tổng từ ticket types) */
  ticketSold: number;
  revenue: number;
  shows: CatalogEventDto['shows'];
}

export type EventStatusLabel = 'upcoming' | 'past' | 'pending' | 'draft';

/** Map backend EventStatusNumber → frontend status label */
function mapStatus(status: number): EventStatusLabel {
  // 0=Draft 1=PendingReview 2=Published 3=Completed 4=Cancelled
  switch (status) {
    case 0:
      return 'draft';
    case 1:
      return 'pending';
    case 2:
      return 'upcoming';
    case 3:
      return 'past';
    case 4:
      return 'past';
    default:
      return 'draft';
  }
}

/** Xác định status label dựa trên thời gian thực tế */
function resolveStatus(event: CatalogEventDto): EventStatusLabel {
  const base = mapStatus(event.status);
  // Nếu Published nhưng đã kết thúc → "past"
  if (base === 'upcoming') {
    const now = Date.now();
    const end = new Date(event.endAt).getTime();
    if (end < now) return 'past';
  }
  return base;
}

/**
 * Tính tổng vé đã bán & doanh thu từ shows.
 * Backend EventDto hiện chưa có field soldCount — khi API bổ sung
 * (vd: TicketTypeDto.SoldCount / EventDto.TicketSold) thì tính ở đây.
 */
function aggregateTickets(shows: CatalogEventDto['shows']): { sold: number; revenue: number } {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  void shows;
  return { sold: 0, revenue: 0 };
}

// ============================================================
// Hook
// ============================================================

export function useOrganizerEvents(enabled = true) {
  const [events, setEvents] = useState<OrganizerEventDisplay[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [organizationId, setOrganizationId] = useState(getCurrentOrganizationId());
  const mountedRef = useRef(true);
  const requestVersion = useRef(0);

  const load = useCallback(async () => {
    const version = ++requestVersion.current;
    if (!enabled) {
      setEvents([]);
      setLoading(false);
      return;
    }
    if (!organizationId) {
      setEvents([]);
      setError('Vui lòng chọn organization trước khi tải sự kiện.');
      setLoading(false);
      return;
    }
    setLoading(true);
    setError(null);
    try {
      const dtos = await catalogApi.getMyEvents();
      if (!mountedRef.current || version !== requestVersion.current) return;

      const displays: OrganizerEventDisplay[] = dtos.map((dto) => {
        const { sold, revenue } = aggregateTickets(dto.shows);
        return {
          id: dto.id,
          title: dto.title,
          status: resolveStatus(dto),
          bannerMediaId: dto.bannerMediaId ?? undefined,
          startAt: dto.startAt,
          endAt: dto.endAt,
          mode: dto.mode,
          venueId: dto.venueId?.toString(),
          venueName: undefined,
          venueAddress: undefined,
          ticketSold: sold,
          revenue,
          shows: dto.shows,
        };
      });

      // Fetch venue details in parallel (bỏ qua lỗi nếu venue không tồn tại)
      const venueIds = dtos.map((d) => d.venueId?.toString()).filter(Boolean) as string[];
      const uniqueIds = [...new Set(venueIds)];
      await Promise.allSettled(uniqueIds.map((id) => fetchVenue(id)));

      // Gắn venue name/address
      for (const display of displays) {
        const dto = dtos.find((d) => d.id === display.id);
        if (dto?.venueId) {
          const venue = venueCache.get(dto.venueId.toString());
          if (venue) {
            display.venueName = venue.name;
            const parts = [venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean);
            display.venueAddress = parts.join(', ');
          }
        }
      }

      if (mountedRef.current && version === requestVersion.current) {
        setEvents(displays);
      }
    } catch (err) {
      if (mountedRef.current && version === requestVersion.current) {
        setError(err instanceof Error ? err.message : 'Không thể tải danh sách sự kiện');
      }
    } finally {
      if (mountedRef.current && version === requestVersion.current) setLoading(false);
    }
  }, [enabled, organizationId]);

  useEffect(() => {
    const onOrganizationChanged = () => {
      requestVersion.current += 1;
      setEvents([]);
      setError(null);
      setLoading(true);
      setOrganizationId(getCurrentOrganizationId());
    };
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    return () => window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    load();
    return () => {
      mountedRef.current = false;
    };
  }, [load]);

  return { events, loading, error, reload: load };
}
