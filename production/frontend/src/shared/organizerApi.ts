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
  timeZone: 'UTC';
}

export interface OrganizerEventHeader {
  id: string;
  title: string;
  status: EventStatusNumber;
  currency: SupportedCurrency;
  startAt: string;
  endAt: string;
  showCount: number;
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

export interface OrganizerRevenueQuery extends OrganizerOverviewQuery {
  q?: string;
  page?: number;
  pageSize?: number;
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
    { page, pageSize, showId, status, signal }: OrganizerAttendeesQuery = {},
  ): Promise<OrganizerAttendeePage> {
    return scoped<OrganizerAttendeePage>(
      `${BASE}/${encodeURIComponent(eventId)}/attendees${queryString({ page, pageSize, showId, status })}`,
      signal,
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
};
