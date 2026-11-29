import { apiFetch, apiBaseUrl } from './apiClient.v2';
import { ApiError } from './auth';
import { requireOrganizationHeaders } from './organizationContext';

// ============================================================
// Types khớp backend Ticketing.MapDefinition (Api/MapApiModels.cs)
// ============================================================

/** Backend SectionType: 0 = Ga (General Admission), 1 = Seated */
export type MapSectionTypeNumber = 0 | 1;

/** Hàng ghế trong section seated; response có thể kèm layout chi tiết. */
/** Ghế trong layout chi tiết của hàng — positionX/Y null = chưa đặt vị trí tùy chỉnh. */
export interface MapSeatDto {
  id: string;
  seatNumber: string;
  positionX?: number | null;
  positionY?: number | null;
  isActive: boolean;
}

/** Payload tạo ghế chi tiết khi lưu (chế độ layout tay). */
export interface SeatRequestDto {
  id?: string;
  seatNumber: string;
  positionX?: number | null;
  positionY?: number | null;
  isActive?: boolean;
}

export interface MapRowDto {
  id: string;
  rowLabel: string;
  displayOrder: number;
  /** Tổng ghế ACTIVE của hàng */
  seatCount: number;
  /** Layout chi tiết — có thể chứa ghế bị tắt/thêm ngoài lưới */
  seats?: MapSeatDto[];
  /** True when the backend generated a sequential grid for this row. */
  isGenerated?: boolean;
}

export interface MapSectionDto {
  id: string;
  name: string;
  /** 0 = Ga, 1 = Seated */
  type: MapSectionTypeNumber;
  /** Polygon phẳng [x1,y1,x2,y2,...] theo hệ tọa độ canvas ảnh nền */
  points?: number[];
  color?: string;
  gaCapacity?: number;
  /** Tổng ghế active — với Seated = tổng seatCount của các hàng */
  seatCount: number;
  rows: MapRowDto[];
}

export interface VenueMapDto {
  venueId: string;
  /** URL ảnh nền (đường dẫn tương đối /api/media/... hoặc URL tuyệt đối) */
  mapImageUrl?: string;
  /** Góc xoay ảnh nền (0|90|180|270) — tọa độ sections đã nằm trong hệ sau xoay */
  mapImageRotation?: number;
  updatedAt?: string;
  /** Optional concurrency metadata exposed by newer MapDefinition builds. */
  expectedVersion?: string | number;
  version?: string | number;
  etag?: string;
  sections: MapSectionDto[];
}

export interface MapVersionDto {
  versionId: string;
  venueId: string;
  versionNumber: number;
  schemaVersion: number;
  createdAt: string;
}

export interface SaveVenueMapRequest {
  mapImageUrl?: string | null;
  mapImageRotation?: number;
  /** Explicitly remove the stored image; null alone is not a delete command. */
  removeMapImage?: boolean;
  sections: Array<{
    id?: string;
    name: string;
    type: MapSectionTypeNumber;
    points?: number[];
    color?: string;
    gaCapacity?: number;
    rows?: Array<{
      id?: string;
      rowLabel: string;
      displayOrder: number;
      seatCount: number;
      /** Layout chi tiết — khi có mặt server đồng bộ đúng danh sách này, bỏ qua seatCount */
      seats?: SeatRequestDto[];
      /** Preserve identities for generated grid seats in a show snapshot. */
      seatIds?: string[];
    }>;
  }>;
}

export interface SaveVenueMapResult {
  venueId: string;
  sections: MapSectionDto[];
  expectedVersion?: string | number;
  version?: string | number;
  etag?: string;
}

export interface ShowMapReadModel {
  showId: string;
  revision: number;
  sourceVenueMapRevision?: number | null;
  configRevision: number;
  schemaVersion: number;
  map: VenueMapDto;
}

export interface SaveShowMapRequest {
  expectedRevision: number;
  snapshot: VenueMapDto;
}

export type SaveShowMapResult = ShowMapReadModel;

export interface SaveVenueMapOptions {
  /** Sent as the JSON token and If-Match; omitted values use the new-venue revision 0. */
  expectedVersion?: string | number;
  signal?: AbortSignal;
}

// ============================================================
// Client
// ============================================================

const BASE = '/api/map';

export const mapApi = {
  /**
   * Organizer-only: đọc live map theo venue. Trả null khi venue chưa có sơ đồ (404)
   * để caller render fallback thay vì báo lỗi. Public viewer dùng show-scoped API.
   */
  async getVenueMap(venueId: string, signal?: AbortSignal): Promise<VenueMapDto | null> {
    try {
      return await apiFetch<VenueMapDto>(`${BASE}/venues/${venueId}`, {
        headers: requireOrganizationHeaders(),
        signal,
      });
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) return null;
      throw err;
    }
  },

  /** Organizer: read an immutable snapshot assigned to an event show. */
  async getMapVersion(versionId: string, signal?: AbortSignal): Promise<VenueMapDto | null> {
    try {
      return await apiFetch<VenueMapDto>(`${BASE}/versions/${versionId}`, {
        headers: requireOrganizationHeaders(),
        signal,
      });
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) return null;
      throw err;
    }
  },

  /** Organizer: lưu toàn bộ sơ đồ (replace-all). Cần permission catalog.events.update. */
  saveVenueMap(venueId: string, request: SaveVenueMapRequest, options: SaveVenueMapOptions = {}): Promise<SaveVenueMapResult> {
    // A new venue starts at revision 0; every authenticated PUT must carry the
    // authoritative If-Match token as well as the JSON copy.
    const expectedVersion = options.expectedVersion ?? 0;
    const headers: Record<string, string> = {
      'Content-Type': 'application/json',
      ...Object.fromEntries(
        Object.entries(requireOrganizationHeaders()).map(([key, value]) => [key, String(value)]),
      ),
      'If-Match': String(expectedVersion),
    };
    return apiFetch<SaveVenueMapResult>(`${BASE}/venues/${venueId}`, {
      method: 'PUT',
      headers,
      body: JSON.stringify({ ...request, expectedVersion }),
      signal: options.signal,
    });
  },

  /** Organizer: load the show-owned editable map. */
  async getShowMap(showId: string, signal?: AbortSignal): Promise<ShowMapReadModel | null> {
    try {
      return await apiFetch<ShowMapReadModel>(`/api/catalog/shows/${showId}/map/edit`, {
        headers: requireOrganizationHeaders(),
        signal,
      });
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) return null;
      throw err;
    }
  },

  /** Organizer: replace the show-owned map while the show is still Draft. */
  saveShowMap(
    showId: string,
    request: VenueMapDto,
    expectedRevision: number,
    signal?: AbortSignal,
  ): Promise<SaveShowMapResult> {
    return apiFetch<SaveShowMapResult>(`/api/catalog/shows/${showId}/map`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        ...requireOrganizationHeaders(),
      },
      body: JSON.stringify({ expectedRevision, snapshot: request }),
      signal,
    });
  },

  initializeShowMap(showId: string, expectedRevision: number, signal?: AbortSignal): Promise<ShowMapReadModel> {
    return apiFetch<ShowMapReadModel>(`/api/catalog/shows/${showId}/map/from-template`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({ expectedRevision }),
      signal,
    });
  },

  /** Tạo snapshot bất biến của map venue; resourceId là idempotency key. */
  createMapVersion(
    venueId: string,
    resourceId: string,
    expectedVersion?: string | number,
    signal?: AbortSignal,
  ): Promise<MapVersionDto> {
    return apiFetch(`${BASE}/venues/${venueId}/versions`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({ resourceId, ...(expectedVersion == null ? {} : { expectedVersion }) }),
      signal,
    });
  },

  /** Create an immutable show map snapshot without changing the venue template. */
  createMapVersionFromSnapshot(
    venueId: string,
    resourceId: string,
    snapshot: SaveVenueMapRequest,
    expectedVersion?: string | number,
    signal?: AbortSignal,
  ): Promise<MapVersionDto> {
    return apiFetch(`${BASE}/venues/${venueId}/versions`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({ resourceId, ...(expectedVersion == null ? {} : { expectedVersion }), snapshot }),
      signal,
    });
  },
};

/** Resolve URL ảnh sơ đồ: path tương đối → absolute bằng VITE_API_BASE_URL. */
export function resolveMapImageUrl(url?: string | null): string | undefined {
  if (typeof url !== 'string' || !url) return undefined;
  if (/^https?:\/\//i.test(url) || url.startsWith('data:') || url.startsWith('blob:')) return url;
  return `${apiBaseUrl}${url.startsWith('/') ? '' : '/'}${url}`;
}
