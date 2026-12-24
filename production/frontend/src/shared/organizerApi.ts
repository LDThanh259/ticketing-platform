import { apiFetch } from './apiClient.v2';
import { requireOrganizationHeaders } from './organizationContext';
import type { EventStatusNumber, OrganizerEventStatusFilter, PagedResult, ShowStatusNumber } from './catalogApi';
import type { SupportedCurrency } from './money';

// ============================================================
// Organizer Center — Tổng quan / Thành viên / Báo cáo của một sự kiện.
//
// Mọi endpoint dưới đây đều do server tự chốt actor + organization từ session/header:
// không có tham số nào cho phép client chọn tổ chức hay người tổ chức.
// ============================================================

const BASE = '/api/catalog/events/mine';

/** Backend enum TicketStatus (0=Issued 1=Revoked). */
export type TicketStatusNumber = 0 | 1;
/** Backend enum EventStatus, dùng lại từ catalogApi. */
export type { EventStatusNumber, OrganizerEventStatusFilter, ShowStatusNumber };
export type OrganizerEventSort = 'start_asc' | 'start_desc' | 'title_asc';

/** Khoảng ngày [from, toExclusive) — mọi mốc là UTC. */
export interface OrganizerWindow {
  from?: string | null;
  toExclusive?: string | null;
  /** Lịch chia ngày của khoảng: 'UTC' cho báo cáo doanh thu, múi giờ sự kiện cho timeseries. */
  timeZone: string;
}

export interface OrganizerEventHeader {
  id: string;
  title: string;
  status: EventStatusNumber;
  currency: SupportedCurrency;
  startAt: string;
  endAt: string;
  showCount: number;
  /** Múi giờ IANA để hiển thị giờ của sự kiện. */
  timeZone?: string;
}

export interface OrganizerShowTotal {
  showId: string;
  startAt: string;
  endAt: string;
  status: ShowStatusNumber;
  /** Vé đã phát hành còn hiệu lực — nguồn Ticketing. */
  ticketsIssued: number;
  /** Vé đã thu hồi (chủ yếu do hoàn tiền) — nguồn Ticketing. */
  ticketsRevoked: number;
  /** Số lần quét vé được chấp nhận — nguồn Admission. */
  checkedIn: number;
  firstCheckedInAt?: string | null;
  lastCheckedInAt?: string | null;
  /** Số đơn đã trả tiền trong khoảng — nguồn Booking. */
  paidOrders: number;
  grossRevenueMinor: number;
  refundedRevenueMinor: number;
  netRevenueMinor: number;
}

export interface OrganizerTicketTypeTotal {
  ticketTypeId: string;
  showId: string;
  ticketTypeName: string;
  ticketsIssued: number;
  revenueMinor: number;
}

export interface OrganizerEventOverview {
  event: OrganizerEventHeader;
  window: OrganizerWindow;
  ticketsIssued: number;
  ticketsRevoked: number;
  paidOrders: number;
  /** Đơn Paid, chưa trừ hoàn. */
  grossRevenueMinor: number;
  /** Attempt Refunded — tiền đã được xác minh là về tới khách. */
  refundedRevenueMinor: number;
  checkedIn: number;
  currency: SupportedCurrency;
  netRevenueMinor: number;
  byShow: OrganizerShowTotal[];
  byTicketType: OrganizerTicketTypeTotal[];
}

export interface OrganizerPortfolioCurrency {
  currency: SupportedCurrency;
  paidOrders: number;
  grossRevenueMinor: number;
  refundedRevenueMinor: number;
  netRevenueMinor: number;
}

export interface OrganizerPortfolioEvent {
  eventId: string;
  title: string;
  status: EventStatusNumber;
  currency: SupportedCurrency;
  startAt: string;
  endAt: string;
  showCount: number;
  ticketsIssued: number;
  ticketsRevoked: number;
  checkedIn: number;
  paidOrders: number;
  grossRevenueMinor: number;
  refundedRevenueMinor: number;
  netRevenueMinor: number;
  /** Múi giờ IANA của sự kiện. */
  timeZone?: string;
  /** Tổng sức chứa hạng vé của các suất chưa hủy. */
  capacity?: number;
}

export type OrganizerReadinessKey = 'published' | 'ticketsOnSale' | 'seatMap' | 'gates' | 'staff';

/** GET /mine/{eventId}/readiness — chỉ gồm mục áp dụng cho sự kiện; suất đã hủy không tính. */
export interface OrganizerEventReadiness {
  eventId: string;
  startAt: string;
  doneCount: number;
  items: { key: OrganizerReadinessKey; done: boolean; count?: number | null; total?: number | null }[];
}

/** GET /mine/{eventId}/cancel-preview — tác động của việc hủy, đúng tập mà luồng hoàn tiền xử lý. */
export interface OrganizerCancelPreview {
  eventId: string;
  status: EventStatusNumber;
  canCancel: boolean;
  /** UpdatedAt hiện tại; gửi lại khi hủy để chống hủy trên số liệu cũ. */
  version: string;
  paidOrders: number;
  ticketsIssued: number;
  pendingPaymentOrders: number;
  refundTotalMinor: number;
  currency: string;
  refundablePayments: number;
}

export interface OrganizerPortfolioOverview {
  eventCount: number;
  publishedEventCount: number;
  ticketsIssued: number;
  ticketsRevoked: number;
  checkedIn: number;
  paidOrders: number;
  byCurrency: OrganizerPortfolioCurrency[];
  events: OrganizerPortfolioEvent[];
}

export interface OrganizerPortfolioAttendeeEvent {
  eventId: string;
  title: string;
  status: EventStatusNumber;
  startAt: string;
  timeZone?: string;
}

export interface OrganizerPortfolioAttendee extends OrganizerAttendee {
  eventId: string;
  eventTitle: string;
  showStartAt: string;
}

export interface OrganizerPortfolioAttendeePage {
  events: OrganizerPortfolioAttendeeEvent[];
  tickets: PagedResult<OrganizerPortfolioAttendee>;
}

export interface OrganizerPortfolioAttendeesQuery {
  eventId?: string;
  status?: 'issued' | 'revoked';
  q?: string;
  page?: number;
  pageSize?: number;
}

/**
 * Một vé đã phát hành = một người tham dự.
 *
 * `buyerEmail` là PII tối thiểu cho Ban tổ chức (liên hệ người mua); tên/điện thoại và mọi
 * dữ liệu thanh toán đều không có trong response.
 *
 * KHÔNG có `actorId`: backend đã bỏ khỏi DTO và OpenAPI (đó là user id nội bộ — không phải
 * tên để hiển thị). Không khai báo lại ở đây: một trường bắt buộc mà server không gửi khiến
 * client tin là luôn có, và che mất mọi lệch hợp đồng.
 */
export interface OrganizerAttendee {
  ticketId: string;
  showId: string;
  orderId?: string | null;
  seatLabel?: string | null;
  status: TicketStatusNumber;
  revokeReason?: string | null;
  issuedAt: string;
  checkedIn: boolean;
  buyerEmail?: string | null;
}

export interface OrganizerRevenueSummary {
  paidOrders: number;
  ticketsIssued: number;
  ticketsRevoked: number;
  checkedIn: number;
  grossRevenueMinor: number;
  refundedRevenueMinor: number;
  netRevenueMinor: number;
  platformFeeMinor: number;
  platformFeeRefundedMinor: number;
  providerFeeMinor: number | null;
  providerFeeStatus: 'Unknown' | 'Reported' | 'Reconciled';
  organizerPayableMinor: number | null;
  payoutStatus: 'Calculated' | 'Reconciled' | 'PayoutScheduled' | 'PayoutConfirmed' | 'Unknown' | 'Mixed' | null;
}

export interface OrganizerOrderRow {
  orderId: string;
  showId: string;
  status: string;
  amountMinor: number;
  currency: SupportedCurrency;
  ticketQuantity: number;
  createdAt: string;
  paidAt?: string | null;
  refundedAmountMinor: number;
  ticketSubtotalMinor: number;
  platformFeeMinor: number;
  platformFeeRefundedMinor: number;
  vatOnFeeMinor: number;
  buyerTotalMinor: number;
  providerFeeMinor: number | null;
  providerFeeStatus: 'Unknown' | 'Reported' | 'Reconciled';
  organizerPayableMinor: number | null;
  payoutStatus: 'Calculated' | 'Reconciled' | 'PayoutScheduled' | 'PayoutConfirmed' | null;
}

export interface OrganizerRevenueReport {
  event: OrganizerEventHeader;
  window: OrganizerWindow;
  currency: SupportedCurrency;
  summary: OrganizerRevenueSummary;
  byShow: OrganizerShowTotal[];
  orders: PagedResult<OrganizerOrderRow>;
}

export interface OrganizerOverviewQuery {
  from?: string;
  to?: string;
  signal?: AbortSignal;
}

export interface OrganizerAttendeesQuery {
  page?: number;
  pageSize?: number;
  showId?: string;
  /** `issued` | `revoked`; bỏ trống = tất cả. */
  status?: 'issued' | 'revoked';
  /** Mã vé đầy đủ hoặc ghế (không tìm theo email). */
  q?: string;
  signal?: AbortSignal;
}

/** Một suất diễn dùng để dựng bộ lọc — chỉ mốc thời gian, không có số liệu bán hàng. */
export interface OrganizerShowRef {
  showId: string;
  startAt: string;
  endAt: string;
  status: ShowStatusNumber;
}

/**
 * Trang người tham dự + metadata dựng giao diện.
 *
 * `event`/`shows` cố ý nằm trong response này thay vì lấy từ `/overview`: chúng là tên
 * miền của chính bộ lọc này, và màn hình này chỉ cần quyền `catalog.events.attendees.read`
 * — không được để nó phụ thuộc `catalog.events.reports.read`.
 */
export interface OrganizerAttendeePage {
  event: OrganizerEventHeader;
  shows: OrganizerShowRef[];
  attendees: PagedResult<OrganizerAttendee>;
}

/** Cách vé được nhận vào cổng (Admission `CheckInMethod`). */
export type OrganizerCheckInMethod = 'Qr' | 'Offline' | 'Manual';

/** Một vé trong kết quả tìm kiếm của màn check-in thủ công. Email/SĐT đã được server che. */
export interface OrganizerCheckInTicket {
  ticketId: string;
  showId: string;
  orderId?: string | null;
  seatLabel?: string | null;
  ticketTypeName?: string | null;
  buyerName?: string | null;
  buyerEmail?: string | null;
  buyerPhone?: string | null;
  status: TicketStatusNumber;
  revokeReason?: string | null;
  checkedInAt?: string | null;
  checkInMethod?: OrganizerCheckInMethod | null;
}

export interface OrganizerCheckInSearch {
  event: OrganizerEventHeader;
  shows: OrganizerShowRef[];
  showId?: string | null;
  items: OrganizerCheckInTicket[];
  /** Có hơn 50 vé khớp: chỉ trả 50 vé đầu, cần gõ cụ thể hơn. */
  truncated: boolean;
}

export interface OrganizerRevenueQuery extends OrganizerOverviewQuery {
  q?: string;
  page?: number;
  pageSize?: number;
}

export interface OrganizerTicketInventory {
  showId: string;
  showStartAt: string;
  ticketTypeId: string;
  ticketTypeName: string;
  price: number;
  currency: SupportedCurrency;
  configuredCapacity: number;
  inventoryProvisioned: boolean;
  sellableCapacity?: number | null;
  inventorySold?: number | null;
  held?: number | null;
  available?: number | null;
  blocked?: number | null;
  saleStartAt: string;
  saleEndAt: string;
  status: number;
}

export interface OrganizerInventoryReport {
  event: OrganizerEventHeader;
  capturedAtUtc: string;
  ticketTypes: OrganizerTicketInventory[];
}

export type OrganizerSalesRange = '7d' | '30d' | 'all';

export interface OrganizerSalesDay {
  dateUtc: string;
  paidOrders: number;
  ticketsSold: number;
  grossRevenueMinor: number;
}

export interface OrganizerSalesTimeseries {
  window: OrganizerWindow;
  currency: SupportedCurrency;
  bucket: 'day';
  days: OrganizerSalesDay[];
}

export interface OrganizerRecentOrder {
  showId: string;
  showStartAt?: string | null;
  status: string;
  amountMinor: number;
  currency: SupportedCurrency;
  ticketQuantity: number;
  createdAt: string;
  paidAt?: string | null;
  buyerEmail?: string | null;
  paymentProvider?: string | null;
}

export interface OrganizerRecentOrders {
  orders: OrganizerRecentOrder[];
  limit: number;
  buyerEmailIsFull: boolean;
}

export interface OrganizerGateCheckIn {
  gateId: string;
  code: string;
  name: string;
  active: boolean;
  checkedInCount: number;
}

export interface OrganizerCheckInHour {
  hourUtc: string;
  checkedInCount: number;
}

export interface OrganizerStaffCheckIn {
  staffLabel: string;
  checkedInCount: number;
}

export interface OrganizerCheckInOutcome {
  outcome: string;
  scanCount: number;
}

export interface OrganizerCheckInOperations {
  capturedAtUtc: string;
  configuredGateCount: number;
  activeGateCount: number;
  assignedStaffCount: number;
  failedScansLast7Days: number;
  duplicateScansLast7Days: number;
  scanAttemptRetentionDays: number;
  byGate: OrganizerGateCheckIn[];
  byHourLast24Hours: OrganizerCheckInHour[];
  byStaff: OrganizerStaffCheckIn[];
  byOutcomeLast7Days: OrganizerCheckInOutcome[];
}

function queryString(params: Record<string, string | number | undefined | null>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value === undefined || value === null || value === '') continue;
    search.set(key, String(value));
  }
  const query = search.toString();
  return query ? `?${query}` : '';
}

function scoped<T>(path: string, signal?: AbortSignal): Promise<T> {
  return apiFetch<T>(path, { signal, headers: requireOrganizationHeaders() });
}

export const organizerApi = {
  /** All-time dashboard for events owned by the current organizer and organization. */
  getPortfolioOverview(): Promise<OrganizerPortfolioOverview> {
    return scoped<OrganizerPortfolioOverview>(`${BASE}/overview`);
  },

  /**
   * Chỉ số của các sự kiện đang hiển thị (tối đa 100 id): vé đã phát hành, sức chứa, doanh thu thuần.
   * Id không thuộc tổ chức hiện tại bị server bỏ qua.
   */
  getEventMetrics(eventIds: string[], signal?: AbortSignal): Promise<OrganizerPortfolioEvent[]> {
    if (eventIds.length === 0) return Promise.resolve([]);
    return scoped<OrganizerPortfolioEvent[]>(`${BASE}/metrics${queryString({ ids: eventIds.join(',') })}`, signal);
  },

  /** Số đơn đã trả, vé đã phát hành và tổng tiền sẽ hoàn nếu hủy sự kiện. */
  getCancelPreview(eventId: string, signal?: AbortSignal): Promise<OrganizerCancelPreview> {
    return scoped<OrganizerCancelPreview>(`${BASE}/${encodeURIComponent(eventId)}/cancel-preview`, signal);
  },

  /** All issued tickets across the organizer's events, filtered and paged by the server. */
  getPortfolioAttendees(
    query: OrganizerPortfolioAttendeesQuery,
    signal?: AbortSignal,
  ): Promise<OrganizerPortfolioAttendeePage> {
    return scoped<OrganizerPortfolioAttendeePage>(`${BASE}/attendees${queryString({
      eventId: query.eventId,
      status: query.status,
      q: query.q,
      page: query.page,
      pageSize: query.pageSize,
    })}`, signal);
  },

  /** Tổng quan sự kiện: KPI + breakdown theo suất diễn và theo hạng vé. */
  getEventOverview(eventId: string, { from, to, signal }: OrganizerOverviewQuery = {}): Promise<OrganizerEventOverview> {
    return scoped<OrganizerEventOverview>(
      `${BASE}/${encodeURIComponent(eventId)}/overview${queryString({ from, to })}`,
      signal,
    );
  },

  /**
   * Người tham dự (vé đã phát hành), phân trang tại server.
   *
   * Không có `q`: dòng dữ liệu do Ticketing sở hữu còn email người mua nằm ở Booking — lọc
   * chéo sẽ làm `totalCount` không còn khớp với các hàng trả về.
   *
   * Response kèm `event` + `shows` để trang này KHÔNG cần gọi `/overview` (vốn đòi quyền
   * báo cáo). Chỉ cần `catalog.events.attendees.read`.
   */
  getEventAttendees(
    eventId: string,
    { page, pageSize, showId, status, q, signal }: OrganizerAttendeesQuery = {},
  ): Promise<OrganizerAttendeePage> {
    return scoped<OrganizerAttendeePage>(
      `${BASE}/${encodeURIComponent(eventId)}/attendees${queryString({ page, pageSize, showId, status, q })}`,
      signal,
    );
  },

  /**
   * Tìm vé của một suất để check-in thủ công: mã vé, mã đơn, email, tên, số điện thoại hoặc ghế.
   * `q` rỗng chỉ trả tên sự kiện và danh sách suất.
   */
  searchCheckInTickets(
    eventId: string,
    { showId, q, signal }: { showId?: string; q?: string; signal?: AbortSignal } = {},
  ): Promise<OrganizerCheckInSearch> {
    return scoped<OrganizerCheckInSearch>(
      `${BASE}/${encodeURIComponent(eventId)}/check-in/tickets${queryString({ showId, q })}`,
      signal,
    );
  },

  /** Check-in hộ người mua, không cần QR. Lỗi mang `errorCode` (TICKET_ALREADY_USED, TICKET_REVOKED…). */
  manualCheckIn(eventId: string, showId: string, ticketId: string): Promise<OrganizerCheckInTicket | null> {
    return apiFetch<OrganizerCheckInTicket | null>(
      `${BASE}/${encodeURIComponent(eventId)}/check-in/tickets/${encodeURIComponent(ticketId)}`,
      { method: 'POST', body: JSON.stringify({ showId }), headers: requireOrganizationHeaders() },
    );
  },

  /** Báo cáo doanh thu: summary + breakdown theo suất diễn + bảng đơn hàng phân trang. */
  getEventRevenueReport(
    eventId: string,
    { from, to, q, page, pageSize, signal }: OrganizerRevenueQuery = {},
  ): Promise<OrganizerRevenueReport> {
    return scoped<OrganizerRevenueReport>(
      `${BASE}/${encodeURIComponent(eventId)}/reports/revenue${queryString({ from, to, q, page, pageSize })}`,
      signal,
    );
  },

  /** Inventory state per ticket type. Null runtime values mean inventory has not been provisioned. */
  getEventInventory(eventId: string, signal?: AbortSignal): Promise<OrganizerInventoryReport> {
    return scoped<OrganizerInventoryReport>(
      `${BASE}/${encodeURIComponent(eventId)}/inventory`,
      signal,
    );
  },

  /** Daily paid sales; range is 7 days, 30 days, or all recorded time. */
  getEventSalesTimeseries(
    eventId: string,
    range: OrganizerSalesRange,
    signal?: AbortSignal,
  ): Promise<OrganizerSalesTimeseries> {
    return scoped<OrganizerSalesTimeseries>(
      `${BASE}/${encodeURIComponent(eventId)}/reports/timeseries${queryString({ range })}`,
      signal,
    );
  },

  /** Five latest orders, without a technical order ID and with buyer email masked by default. */
  getRecentEventOrders(eventId: string, signal?: AbortSignal): Promise<OrganizerRecentOrders> {
    return scoped<OrganizerRecentOrders>(
      `${BASE}/${encodeURIComponent(eventId)}/orders/recent`,
      signal,
    );
  },

  /** Việc còn thiếu trước ngày diễn (công khai, vé đang bán, sơ đồ ghế, cổng, nhân viên). */
  getEventReadiness(eventId: string, signal?: AbortSignal): Promise<OrganizerEventReadiness> {
    return scoped<OrganizerEventReadiness>(`${BASE}/${encodeURIComponent(eventId)}/readiness`, signal);
  },

  /** Gate setup, recent check-in activity, and retained scan-error counts. */
  getEventCheckInOperations(eventId: string, signal?: AbortSignal): Promise<OrganizerCheckInOperations> {
    return scoped<OrganizerCheckInOperations>(
      `${BASE}/${encodeURIComponent(eventId)}/checkin/summary`,
      signal,
    );
  },
};
