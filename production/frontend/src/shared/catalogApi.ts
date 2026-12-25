import { apiBaseUrl, apiFetch } from './apiClient.v2';
import { ApiError } from './apiTypes';
import { requireOrganizationHeaders } from './organizationContext';
import type { VenueMapDto } from './mapApi';
import type { SupportedCurrency } from './money';

// ============================================================
// Types matching backend Catalog module DTOs
// ============================================================

/**
 * Backend enum EventMode (0 = Offline, 1 = Online). The API serializes
 * enums as numbers (no JsonStringEnumConverter), so both requests and
 * responses use 0/1.
 */
export type EventModeNumber = 0 | 1;
/** Backend enum EventStatus (0=Draft 1=PendingReview 2=Published 3=Completed 4=Cancelled) */
export type EventStatusNumber = 0 | 1 | 2 | 3 | 4;
/** Backend enum ShowStatus (0=Scheduled 1=Ongoing 2=Completed 3=Cancelled) */
export type ShowStatusNumber = 0 | 1 | 2 | 3;
/** Backend enum TicketTypeStatus (0=Scheduled 1=OnSale 2=SoldOut 3=Closed) */
export type TicketTypeStatusNumber = 0 | 1 | 2 | 3;
export type MediaStatusNumber = 0 | 1 | 2 | 3 | 4 | 5;

export interface CatalogEventDto {
  id: string;
  title: string;
  description?: string;
  /** canonical category slug; display with categoryName */
  categorySlug?: string;
  /** @deprecated legacy response fixture compatibility; production responses use categorySlug */
  category?: string;
  categoryName?: string;
  categorySlugs?: string[];
  categoryNames?: string[];
  categories?: PublicEventCategoryDto[];
  /** numeric: 0 = Offline, 1 = Online */
  mode: EventModeNumber;
  venueId?: string;
  venueSnapshot?: VenueDto | null;
  bannerMediaId?: string;
  bannerMobileMediaId?: string;
  deliveryMode?: string;
  refundPolicy?: string;
  supportContactName?: string;
  supportContactPhone?: string;
  seoKeywords?: string;
  bankName?: string;
  bankAccountNumber?: string;
  bankAccountHolder?: string;
  bankBranch?: string;
  organizerId: string;
  /** thông tin ban tổ chức (từ backend EventDto) */
  organizerName?: string;
  organizerInfo?: string;
  organizerLogoMediaId?: string;
  startAt: string;
  endAt: string;
  /**
   * Tiền tệ của TOÀN BỘ giá vé sự kiện. Một sự kiện chỉ có một currency.
   * Bắt buộc trong response; optional ở đây vì các fixture cũ chưa có field này và
   * `resolveCurrency` sẽ đọc thiếu là VND — đúng như server đang ghi.
   */
  currency?: SupportedCurrency;
  /** Múi giờ IANA để hiển thị startAt/endAt (các mốc vẫn là UTC). */
  timeZone?: string;
  /** numeric: 0=Draft 1=PendingReview 2=Published 3=Completed 4=Cancelled */
  status: EventStatusNumber;
  isFeatured?: boolean;
  approvedAt?: string;
  cancelReason?: string;
  createdAt: string;
  updatedAt: string;
  shows: ShowDto[];
}

export interface ShowDto {
  id: string;
  eventId: string;
  startAt: string;
  endAt: string;
  /** Map snapshot required before an offline event can be published. */
  mapVersionId?: string | null;
  /** numeric: 0=Scheduled 1=Ongoing 2=Completed 3=Cancelled */
  status: ShowStatusNumber;
  ticketTypes: TicketTypeDto[];
}

export interface TicketTypeDto {
  id: string;
  showId: string;
  seatMapSectionId?: string;
  seatDefinitionIds?: string[];
  name: string;
  price: number;
  /** Currency của event sở hữu hạng vé — `price` vô nghĩa nếu thiếu nó. */
  currency?: SupportedCurrency;
  capacity: number;
  minPerOrder: number;
  maxPerOrder: number;
  description?: string;
  imageMediaId?: string;
  saleStartAt: string;
  saleEndAt: string;
  /** numeric: 0=Scheduled 1=OnSale 2=SoldOut 3=Closed */
  status: TicketTypeStatusNumber;
  revision?: number;
  salesMode?: TicketSalesMode;
  plannedCapacity?: number | null;
}

export const TicketSalesMode = {
  Unconfigured: 0,
  GeneralAdmission: 1,
  Mapped: 2,
} as const;

export type TicketSalesMode = (typeof TicketSalesMode)[keyof typeof TicketSalesMode];

export function isMappedMode(mode: unknown): boolean {
  return mode === TicketSalesMode.Mapped || mode === 2 || mode === 'Mapped';
}

export function isGaMode(mode: unknown): boolean {
  return mode === TicketSalesMode.GeneralAdmission || mode === 1 || mode === 'GeneralAdmission';
}

export function isUnconfiguredMode(mode: unknown): boolean {
  return mode == null || mode === TicketSalesMode.Unconfigured || mode === 0 || mode === 'Unconfigured';
}

export interface EventEditorDto {
  eventId: string;
  eventTitle: string;
  eventStatus: string;
  venueId?: string | null;
  venueName?: string | null;
  venueTemplateMap?: VenueMapDto | null;
  shows: ShowEditorDto[];
  serverDraft?: ServerDraftDto | null;
}

export interface ShowEditorDto {
  showId: string;
  showMap?: VenueMapDto | null;
  showMapRevision?: number | null;
  startAt: string;
  endAt: string;
  status: ShowStatusNumber;
  mapVersionId?: string | null;
  configRevision: number;
  ticketTypes: TicketTypeDto[];
}

export interface ServerDraftDto {
  revision: number;
  schemaVersion: number;
  updatedAt: string;
  updatedBy: string;
  draftJson: string;
}

export interface SaveEventDraftRequest {
  expectedRevision: number;
  schemaVersion: number;
  draftJson: string;
}

export interface SaveEventDraftResponse {
  revision: number;
  updatedAt: string;
}

export interface TicketAssignmentRequest {
  ticketTypeId: string;
  salesMode: TicketSalesMode;
  sectionId?: string | null;
  overrideCapacity?: number | null;
}

export interface SaveShowConfigurationRequest {
  expectedShowRevision: number;
  idempotencyKey?: string | null;
  mapSnapshot?: VenueMapDto | null;
  ticketAssignments: TicketAssignmentRequest[];
}

export interface TicketConfigurationResultDto {
  ticketTypeId: string;
  salesMode: TicketSalesMode;
  seatMapSectionId?: string | null;
  capacity: number;
  allocatedSeatsCount: number;
  revision: number;
}

export interface SaveShowConfigurationResult {
  showId: string;
  showMapRevision?: number | null;
  mapVersionId?: string | null;
  configRevision: number;
  updatedAt: string;
  tickets: TicketConfigurationResultDto[];
}

export interface ShowPreviewDto {
  showId: string;
  showMapRevision?: number | null;
  startAt: string;
  endAt: string;
  status: ShowStatusNumber;
  mapVersionId?: string | null;
  configRevision: number;
  map?: VenueMapDto | null;
  tickets: TicketPreviewDto[];
  isReadyForSale: boolean;
  validationIssues: string[];
}

export interface TicketPreviewDto {
  id: string;
  name: string;
  price: number;
  currency: SupportedCurrency;
  capacity: number;
  plannedCapacity?: number | null;
  salesMode: TicketSalesMode;
  seatMapSectionId?: string | null;
  sectionName?: string | null;
  status: TicketTypeStatusNumber;
}

/**
 * Standardized paginated response envelope for public APIs.
 * Follows the backend PagedResult contract (items, totalCount, pageNumber, pageSize, etc.).
 */
/** Số sự kiện mỗi tab của danh sách ban tổ chức (`include=facets`). */
export interface OrganizerEventFacets {
  all: number;
  upcoming: number;
  past: number;
  pending: number;
  draft: number;
  cancelled: number;
  /** Published, chưa bắt đầu. `upcoming` = `onSale` + `live`. */
  onSale?: number;
  /** Published, đang diễn. */
  live?: number;
}

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

/**
 * Tab trạng thái của danh sách Ban tổ chức — khớp 1-1 với `OrganizerEventStatus` phía server.
 *
 * - `all`       : mọi trạng thái, gồm cả cancelled.
 * - `upcoming`  : Published và chưa qua EndAt (mốc UTC do server chốt).
 * - `past`      : Completed, hoặc Published đã qua EndAt. KHÔNG gồm Cancelled.
 * - `pending`   : PendingReview.
 * - `draft`     : Draft.
 * - `cancelled` : Cancelled — trạng thái riêng, vì hủy không phải đã diễn ra.
 */
export type OrganizerEventStatusFilter =
  'all' | 'upcoming' | 'onsale' | 'live' | 'past' | 'pending' | 'draft' | 'cancelled';

/** Sort ổn định (server luôn tie-break bằng Id). */
export type OrganizerEventSort = 'start_asc' | 'start_desc' | 'title_asc' | 'created_desc';

// Public contracts exclude organizer/bank/audit fields while retaining section linkage for the seat picker.
export type PublicTicketTypeDto = Omit<TicketTypeDto, 'showId'>;
export type PublicShowDto = Pick<ShowDto, 'id' | 'startAt' | 'endAt' | 'status'> & {
  ticketTypes: PublicTicketTypeDto[];
};
export interface PublicEventCategoryDto {
  slug: string;
  name: string;
}
export type PublicEventDto = Pick<
  CatalogEventDto,
  | 'id'
  | 'title'
  | 'description'
  | 'categorySlug'
  | 'category'
  | 'categoryName'
  | 'categorySlugs'
  | 'categoryNames'
  | 'mode'
  | 'venueId'
  | 'venueSnapshot'
  | 'bannerMediaId'
  | 'bannerMobileMediaId'
  | 'deliveryMode'
  | 'refundPolicy'
  | 'supportContactName'
  | 'supportContactPhone'
  | 'organizerName'
  | 'organizerInfo'
  | 'organizerLogoMediaId'
  | 'startAt'
  | 'endAt'
  | 'status'
> & {
  isFeatured?: boolean;
  /** Giá vé của sự kiện luôn đi kèm currency. */
  currency?: SupportedCurrency;
  categories?: PublicEventCategoryDto[];
  shows: PublicShowDto[];
};

export interface VenueDto {
  id: string;
  name: string;
  province?: string;
  district?: string;
  ward?: string;
  addressDetail?: string;
  /** Múi giờ IANA; sự kiện mới tại địa điểm này kế thừa giá trị này. */
  timeZone?: string | null;
  /** Chỉ ở /venues/mine: false là địa điểm của người khác trong tổ chức (chỉ để sao chép sơ đồ). */
  canEdit?: boolean | null;
}

/** POST /api/catalog/events — CreateEventRequest (backend). mode là số (0|1). */
export interface CreateEventRequest {
  venueSnapshot?: VenueDto;
  title: string;
  description?: string;
  categorySlugs?: string[];
  /** canonical category slug */
  categorySlug?: string;
  mode: EventModeNumber;
  venueId?: string;
  bannerMediaId?: string;
  bannerMobileMediaId?: string;
  deliveryMode?: string;
  refundPolicy?: string;
  supportContactName?: string;
  supportContactPhone?: string;
  seoKeywords?: string;
  bankName?: string;
  bankAccountNumber?: string;
  bankAccountHolder?: string;
  bankBranch?: string;
  /** thông tin ban tổ chức (từ wizard bước 1) */
  organizerName?: string;
  organizerInfo?: string;
  organizerLogoMediaId?: string;
  startAt: string; // ISO 8601 UTC
  endAt: string; // ISO 8601 UTC
  /**
   * ISO 4217 của toàn bộ giá vé. Bỏ trống = VND. Server từ chối mã lạ (error 3019)
   * và từ chối đổi khi sự kiện đã có giao dịch (error 3020) — không tự đổi hộ.
   */
  currency?: SupportedCurrency;
  /** Stable retry key; the backend uses it as the entity id. */
  clientId?: string;
}

/** PUT /api/catalog/events/{id} — UpdateEventRequest (backend) */
export type UpdateEventRequest = CreateEventRequest;

/** PUT /api/catalog/events/{eventId}/payout — bỏ trống một trường là xóa trường đó. */
export interface UpdateEventPayoutRequest {
  bankName?: string;
  bankAccountNumber?: string;
  bankAccountHolder?: string;
  bankBranch?: string;
}

/** POST /api/catalog/venues — CreateVenueRequest (backend) */
export interface CreateVenueRequest {
  name: string;
  province?: string;
  district?: string;
  ward?: string;
  addressDetail?: string;
  /** Stable retry key; the backend uses it as the venue id. */
  clientId?: string;
  /** Múi giờ IANA; bỏ trống = Asia/Ho_Chi_Minh (tạo) hoặc giữ nguyên (sửa). */
  timeZone?: string;
}

/** Media asset — response of POST /api/media (direct upload) */
export interface MediaAssetResponse {
  id: string;
  ownerModule: string;
  ownerEntityId?: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  status: MediaStatusNumber | string;
  failureReason?: string | null;
  /** Storage provider is metadata; raw storage keys are intentionally not exposed. */
  storageProvider?: string;
  url?: string;
  createdAt: string;
}

// ============================================================
// Catalog API client
// ============================================================

const BASE = '/api/catalog';

export interface PublicEventsQueryOptions {
  q?: string;
  categorySlug?: string;
  categorySlugs?: string[];
  uncategorized?: boolean;
  featured?: boolean;
  ongoing?: boolean;
  sort?: 'trending';
  from?: string;
  to?: string;
  page?: number;
  pageSize?: number;
  signal?: AbortSignal;
}

export const catalogApi = {
  /** Public: danh mục đang bật từ BE, dùng cho menu danh mục (header). */
  getCategories(signal?: AbortSignal): Promise<PublicEventCategoryDto[]> {
    return apiFetch<PublicEventCategoryDto[]>(`${BASE}/categories`, { signal });
  },

  getAdminEvents(signal?: AbortSignal): Promise<CatalogEventDto[]> {
    return apiFetch<CatalogEventDto[]>(`${BASE}/events/admin`, { signal });
  },

  reviewEvent(
    id: string,
    approve: boolean,
    reason?: string,
    expectedUpdatedAt?: string,
    isFeatured?: boolean
  ): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/${encodeURIComponent(id)}/review`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ approve, reason, expectedUpdatedAt, isFeatured }),
    });
  },

  /** Public: danh sách event đã công bố, có hỗ trợ lọc và phân trang */
  getPublicEventsPaged({
    q,
    categorySlug,
    categorySlugs,
    uncategorized,
    featured,
    ongoing,
    sort,
    from,
    to,
    page,
    pageSize,
    signal,
  }: PublicEventsQueryOptions = {}): Promise<PagedResult<PublicEventDto>> {
    const params = new URLSearchParams();
    if (q) params.set('q', q);
    const normalizedCategory = categorySlug?.trim().toLowerCase();
    const normalizedCategories = categorySlugs
      ?.map((slug) => slug.trim().toLowerCase())
      .filter(Boolean)
      .filter((slug, index, list) => list.indexOf(slug) === index);
    if (normalizedCategory) params.set('category', normalizedCategory);
    if (normalizedCategories?.length) params.set('categories', normalizedCategories.join(','));
    if (from) params.set('from', from);
    if (to) params.set('to', to);
    if (page) params.set('page', String(page));
    if (pageSize) params.set('pageSize', String(pageSize));
    if (featured) params.set('featured', 'true');
    if (uncategorized) params.set('uncategorized', 'true');
    if (ongoing) params.set('ongoing', 'true');
    if (sort) params.set('sort', sort);
    const query = params.toString();
    return apiFetch<PagedResult<PublicEventDto>>(`${BASE}/events${query ? `?${query}` : ''}`, {
      signal,
    });
  },

  /**
   * Organizer: danh sách event của chính mình, lọc + phân trang ở server.
   * Cần quyền `catalog.events.read.own` và header organization.
   *
   * `status` theo `OrganizerEventStatus` của backend: all | upcoming | past | pending | draft |
   * cancelled. `cancelled` tách riêng khỏi `past` — hủy không phải đã diễn ra.
   */
  getMyEventsPaged(
    {
      q,
      status,
      sort,
      page,
      pageSize,
      includeFacets,
      from,
      to,
      venueId,
    }: {
      q?: string;
      status?: OrganizerEventStatusFilter;
      sort?: OrganizerEventSort;
      page?: number;
      pageSize?: number;
      /** Kèm số đếm mỗi tab (một truy vấn GROUP BY thêm ở server). */
      includeFacets?: boolean;
      /** ISO UTC: giữ sự kiện có thời gian diễn giao với [from, to). */
      from?: string;
      to?: string;
      venueId?: string;
    } = {},
    signal?: AbortSignal
  ): Promise<PagedResult<CatalogEventDto> & { facets?: OrganizerEventFacets | null }> {
    const params = new URLSearchParams();
    if (q) params.set('q', q);
    if (status) params.set('status', status);
    if (sort) params.set('sort', sort);
    if (page) params.set('page', String(page));
    if (pageSize) params.set('pageSize', String(pageSize));
    if (includeFacets) params.set('include', 'facets');
    if (from) params.set('from', from);
    if (to) params.set('to', to);
    if (venueId) params.set('venueId', venueId);
    const query = params.toString();
    return apiFetch<PagedResult<CatalogEventDto> & { facets?: OrganizerEventFacets | null }>(
      `${BASE}/events/mine${query ? `?${query}` : ''}`,
      { signal, headers: requireOrganizationHeaders() }
    );
  },

  /**
   * Organizer: chi tiết event của mình (mọi trạng thái) */
  getMyEvent(id: string, signal?: AbortSignal): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/mine/${id}`, {
      signal,
      headers: requireOrganizationHeaders(),
    });
  },

  /**
   * Quyền của người dùng trên một sự kiện. Chạy cả khi flag EventMembershipV1 tắt: lúc đó chỉ
   * có quyền của người tạo. Không có quyền nào trên sự kiện thì trả 404.
   */
  getEventAccess(id: string, signal?: AbortSignal): Promise<{ permissions: string[] }> {
    return apiFetch<{ permissions: string[] }>(`${BASE}/events/${id}/access`, {
      signal,
      headers: requireOrganizationHeaders(),
    });
  },

  /** Public: chi tiết event */
  getPublicEvent(id: string, signal?: AbortSignal): Promise<PublicEventDto> {
    return apiFetch<PublicEventDto>(`${BASE}/events/${encodeURIComponent(id)}`, { signal });
  },

  /** Public: resolve the immutable map assigned to one show. */
  async getPublicShowMap(showId: string, signal?: AbortSignal): Promise<VenueMapDto | null> {
    try {
      return await apiFetch<VenueMapDto>(`${BASE}/shows/${encodeURIComponent(showId)}/map`, {
        signal,
      });
    } catch (err) {
      if (err instanceof ApiError && err.status === 404) return null;
      throw err;
    }
  },

  /** Venue detail */
  getVenue(id: string, signal?: AbortSignal): Promise<VenueDto> {
    return apiFetch<VenueDto>(`/api/catalog/venues/${id}`, { signal });
  },

  /** Venue thuộc organizer trong organization hiện tại. */
  getMyVenues(signal?: AbortSignal): Promise<VenueDto[]> {
    return apiFetch<VenueDto[]>(`${BASE}/venues/mine`, {
      headers: requireOrganizationHeaders(),
      signal,
    });
  },

  /** Organizer: tạo Event (Draft). Yêu cầu permission catalog.events.create */
  createEvent(request: CreateEventRequest): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /** Organizer: cập nhật Event (chỉ khi còn Draft). Yêu cầu permission catalog.events.update */
  updateEvent(id: string, request: UpdateEventRequest): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/${id}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /**
   * Sửa tài khoản nhận tiền (cần event.payout.update). Khi EventMembershipV1 bật, PUT sự kiện
   * không ghi các trường ngân hàng nữa, nên form phải gọi riêng endpoint này khi chúng đổi.
   */
  updateEventPayout(id: string, request: UpdateEventPayoutRequest): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/${id}/payout`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /** Organizer: hủy event; server kiểm tra ownership và trạng thái. */
  /**
   * Hủy sự kiện. `expectedUpdatedAt` = `version` từ cancel-preview: server trả 409 nếu sự kiện đã
   * đổi sau khi người dùng xem số liệu. `notifyBuyers: false` chỉ bỏ thư báo hủy, hoàn tiền vẫn chạy.
   */
  cancelEvent(
    id: string,
    reason: string,
    options: { notifyBuyers?: boolean; expectedUpdatedAt?: string } = {},
  ): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/${id}/cancel`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({ reason, ...options }),
    });
  },

  /** Media metadata is owner-scoped by the backend. */
  getMediaAsset(id: string): Promise<MediaAssetResponse> {
    return apiFetch<MediaAssetResponse>(`/api/media/${encodeURIComponent(id)}`, {
      headers: requireOrganizationHeaders(),
    });
  },

  /** Tạo Venue. Yêu cầu permission catalog.events.create */
  createVenue(request: CreateVenueRequest): Promise<VenueDto> {
    return apiFetch<VenueDto>(`${BASE}/venues`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /**
   * Cập nhật Venue hiện có (giữ nguyên venueId — quan trọng: sơ đồ ghế
   * map_sections gắn theo CatalogVenueId, tạo venue mới sẽ làm mất sơ đồ).
   * Yêu cầu permission catalog.events.update.
   */
  updateVenue(id: string, request: CreateVenueRequest): Promise<VenueDto> {
    return apiFetch<VenueDto>(`${BASE}/venues/${id}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /** Cập nhật liên kết khu vực sơ đồ ghế và/hoặc capacity (chỉ khi sự kiện chưa publish) */
  updateTicketType(
    id: string,
    request: {
      /** true = áp dụng seatMapSectionId của payload (kể cả null để bỏ gắn → GA) */
      seatMapSectionSpecified: boolean;
      seatMapSectionId?: string;
      capacity?: number;
      seatDefinitionIds?: string[];
      seatDefinitionIdsSpecified?: boolean;
      name?: string;
      price?: number;
      minPerOrder?: number;
      maxPerOrder?: number;
      description?: string | null;
      descriptionSpecified?: boolean;
      imageMediaId?: string | null;
      imageMediaIdSpecified?: boolean;
      saleStartAt?: string;
      saleEndAt?: string;
      expectedRevision: number;
      salesMode?: TicketSalesMode;
      plannedCapacity?: number | null;
    },
    signal?: AbortSignal
  ): Promise<TicketTypeDto> {
    return apiFetch<TicketTypeDto>(`${BASE}/ticket-types/${id}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
      signal,
    });
  },

  /** Submit event → PendingReview; an admin must approve before publication. */
  submitEvent(id: string): Promise<CatalogEventDto> {
    return apiFetch<CatalogEventDto>(`${BASE}/events/${id}/submit`, {
      method: 'POST',
      headers: requireOrganizationHeaders(),
    });
  },

  /** Create Show for Event */
  createShow(
    eventId: string,
    request: { startAt: string; endAt: string; clientId?: string }
  ): Promise<ShowDto> {
    return apiFetch<ShowDto>(`${BASE}/events/${eventId}/shows`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /** Assign the immutable map snapshot used by a show. */
  assignMapVersion(showId: string, mapVersionId: string, signal?: AbortSignal): Promise<ShowDto> {
    return apiFetch<ShowDto>(`${BASE}/shows/${showId}/map-version`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({ mapVersionId }),
      signal,
    });
  },

  /** Create TicketType for Show */
  createTicketType(
    showId: string,
    request: {
      seatMapSectionId?: string;
      name: string;
      price: number;
      capacity: number;
      minPerOrder?: number;
      maxPerOrder?: number;
      description?: string;
      imageMediaId?: string;
      saleStartAt: string;
      saleEndAt: string;
      clientId?: string;
      salesMode?: TicketSalesMode;
      plannedCapacity?: number | null;
      seatDefinitionIds?: string[];
    }
  ): Promise<TicketTypeDto> {
    return apiFetch<TicketTypeDto>(`${BASE}/shows/${showId}/ticket-types`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
    });
  },

  /** Tải toàn bộ ngữ cảnh khởi chạy Map Editor (A3/A4) */
  getEventEditor(eventId: string, signal?: AbortSignal): Promise<EventEditorDto> {
    return apiFetch<EventEditorDto>(`${BASE}/events/${eventId}/editor`, {
      headers: requireOrganizationHeaders(),
      signal,
    });
  },

  /** Lưu bản nháp Map Editor lên server (A3/A4) */
  saveEventDraft(
    eventId: string,
    request: SaveEventDraftRequest,
    signal?: AbortSignal
  ): Promise<SaveEventDraftResponse> {
    return apiFetch<SaveEventDraftResponse>(`${BASE}/events/${eventId}/editor/draft`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
      signal,
    });
  },

  /** Lưu cấu hình suất diễn nhất quán (Atomic Configuration Commit) (A3/A4) */
  saveShowConfiguration(
    showId: string,
    request: SaveShowConfigurationRequest,
    options?: { signal?: AbortSignal }
  ): Promise<SaveShowConfigurationResult> {
    const headers = new Headers(requireOrganizationHeaders());
    headers.set('Content-Type', 'application/json');
    headers.set('If-Match', `"${request.expectedShowRevision}"`);
    if (request.idempotencyKey) {
      headers.set('X-Idempotency-Key', request.idempotencyKey);
    }
    return apiFetch<SaveShowConfigurationResult>(`${BASE}/shows/${showId}/configuration`, {
      method: 'POST',
      headers,
      body: JSON.stringify(request),
      signal: options?.signal,
    });
  },

  /** Sửa thời gian bắt đầu/kết thúc suất diễn (A3/A4) */
  updateShowSchedule(
    showId: string,
    request: { startAt: string; endAt: string },
    signal?: AbortSignal
  ): Promise<ShowDto> {
    return apiFetch<ShowDto>(`${BASE}/shows/${showId}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify(request),
      signal,
    });
  },

  /** Xóa một suất diễn chưa phát sinh bán (A3/A4) */
  deleteShow(showId: string, signal?: AbortSignal): Promise<void> {
    return apiFetch<void>(`${BASE}/shows/${showId}`, {
      method: 'DELETE',
      headers: requireOrganizationHeaders(),
      signal,
    });
  },

  /** Xóa một hạng vé nháp chưa phát sinh bán (A3/A4) */
  deleteTicketType(id: string, signal?: AbortSignal): Promise<void> {
    return apiFetch<void>(`${BASE}/ticket-types/${id}`, {
      method: 'DELETE',
      headers: requireOrganizationHeaders(),
      signal,
    });
  },

  /** Xem trước cấu hình suất diễn và kiểm tra sẵn sàng mở bán (A3/A4) */
  getShowPreview(showId: string, signal?: AbortSignal): Promise<ShowPreviewDto> {
    return apiFetch<ShowPreviewDto>(`${BASE}/shows/${showId}/preview`, {
      headers: requireOrganizationHeaders(),
      signal,
    });
  },
};

/** Upload banner qua Media module — POST /api/media (multipart, ≤10MB) */
export async function uploadMediaFile(
  file: File,
  ownerModule = 'Catalog',
  ownerEntityId?: string,
  /** Sự kiện đang sửa sơ đồ khi ảnh gắn với địa điểm (MapDefinition): nhân sự sự kiện tải được. */
  contextEventId?: string
): Promise<MediaAssetResponse> {
  const form = new FormData();
  form.append('OwnerModule', ownerModule);
  if (ownerEntityId) form.append('OwnerEntityId', ownerEntityId);
  if (contextEventId) form.append('ContextEventId', contextEventId);
  form.append('FileName', file.name);
  form.append('ContentType', file.type || 'application/octet-stream');
  form.append('File', file);
  const headers = requireOrganizationHeaders();
  const asset = await apiFetch<MediaAssetResponse>('/api/media', {
    method: 'POST',
    headers,
    body: form,
  });
  return verifyReadyMediaAsset(asset, ownerModule);
}

function isReady(status: MediaAssetResponse['status']): boolean {
  return status === 3 || String(status).toLowerCase() === 'ready';
}

/** Re-fetch through the owner-scoped API so foreign assets cannot enter a wizard checkpoint. */
async function verifyReadyMediaAsset(
  asset: MediaAssetResponse,
  ownerModule: string
): Promise<MediaAssetResponse> {
  if (!isReady(asset.status)) {
    throw new Error('Media đã tải nhưng chưa ở trạng thái Ready. Vui lòng thử lại sau.');
  }
  if (asset.ownerModule.toLowerCase() !== ownerModule.toLowerCase()) {
    throw new Error('Media không thuộc module được phép sử dụng.');
  }
  const verified = await catalogApi.getMediaAsset(asset.id);
  if (!isReady(verified.status)) {
    throw new Error('Media chưa sẵn sàng để lưu vào sự kiện.');
  }
  if (verified.ownerModule.toLowerCase() !== ownerModule.toLowerCase()) {
    throw new Error('Media không thuộc actor hiện tại hoặc không được phép sử dụng.');
  }
  return verified;
}

function internalUploadHeaders(uploadUrl: string): HeadersInit {
  try {
    const target = new URL(uploadUrl, window.location.origin);
    const apiOrigin = new URL(apiBaseUrl || window.location.origin, window.location.origin).origin;
    if (target.origin !== apiOrigin && !target.pathname.startsWith('/api/media/internal-upload/'))
      return {};

    const headers = new Headers(requireOrganizationHeaders());
    const csrf = document.cookie.match(/(?:^|;\s*)XSRF-TOKEN=([^;]*)/);
    if (csrf) headers.set('X-XSRF-TOKEN', decodeURIComponent(csrf[1]));
    return headers;
  } catch {
    return {};
  }
}

/** Presigned flow for larger media; server decides the strategy and owner scope. */
export async function uploadMediaFilePresigned(
  file: File,
  ownerModule = 'Catalog'
): Promise<MediaAssetResponse> {
  const intent = await apiFetch<{ mediaId: string; uploadUrl: string; expiresAt: string }>(
    '/api/media/upload-intent',
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...requireOrganizationHeaders() },
      body: JSON.stringify({
        ownerModule,
        fileName: file.name,
        contentType: file.type,
        sizeBytes: file.size,
      }),
    }
  );
  try {
    const response = await fetch(intent.uploadUrl, {
      method: 'PUT',
      body: file,
      headers: internalUploadHeaders(intent.uploadUrl),
    });
    if (!response.ok) {
      if ([401, 403, 404].includes(response.status) || Date.parse(intent.expiresAt) <= Date.now()) {
        throw new Error('Signed URL upload đã hết hạn. Vui lòng tạo upload mới.');
      }
      throw new Error(`Upload media thất bại (${response.status}).`);
    }
  } catch (err) {
    if (err instanceof Error && /Signed URL/.test(err.message)) throw err;
    throw new Error('Không thể upload media qua signed URL. Vui lòng thử lại.');
  }
  const asset = await apiFetch<MediaAssetResponse>(
    `/api/media/${encodeURIComponent(intent.mediaId)}/confirm`,
    {
      method: 'POST',
      headers: requireOrganizationHeaders(),
    }
  );
  return verifyReadyMediaAsset(asset, ownerModule);
}
