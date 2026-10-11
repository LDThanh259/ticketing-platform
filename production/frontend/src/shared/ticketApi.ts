import { apiFetch } from './apiClient.v2';
import { ApiError } from './apiTypes';

const ME = '/api/v1/me/tickets';

/**
 * Vé của chính actor đang đăng nhập.
 *
 * <b>Không có tham số actorId.</b> API lấy actor từ session; nếu client tự truyền id người dùng
 * thì endpoint phải tự bỏ qua nó, và bất kỳ endpoint nào sau này quên bỏ qua sẽ thành lỗ hổng
 * đọc dữ liệu chéo. Thiếu tham số ở đây là cách làm API không thể quên.
 */
export type TicketStatusName = 'Issued' | 'Revoked';

export interface TicketView {
  ticketId: string;
  orderId: string;
  orderItemId: string;
  ordinal: number;
  showId: string;
  status: TicketStatusName;
  tokenVersion: number;
  /** Snapshot ghế (D9). null = vé KHÔNG có snapshot; KHÔNG phải vé GA. */
  seatLabel?: string | null;
  sectionId?: string | null;
  eventName?: string | null;
  showStartAt?: string | null;
  venueName?: string | null;
  createdAt: string;
}

export interface TicketPage {
  items: TicketView[];
  nextCursor?: string | null;
  hasMore: boolean;
}

export interface TicketQr {
  ticketId: string;
  showId: string;
  /** Token ký số. KHÔNG được đưa vào URL, log, analytics hay cache bền vững. */
  token: string;
  kid: string;
  expiresAt: string;
  seatLabel?: string | null;
  sectionId?: string | null;
}

/**
 * Mã lỗi server thật sự trả về cho endpoint phát QR
 * (`Ticketing.Ticketing/Api/TicketingProblem.cs`). Mã ở đây phải khớp backend từng ký tự:
 * viết suýt `TICKET_NOT_FOUND` trong khi server trả `NOT_FOUND` sẽ rơi về thông điệp chung
 * và che mất lỗi thật.
 */
export type TicketQrErrorCode =
  | 'NOT_FOUND'
  | 'TICKET_REVOKED'
  | 'TICKET_SHOW_UNAVAILABLE'
  | 'SHOW_CANCELLED'
  | 'QR_NOT_CONFIGURED';

const QR_ERROR_CODES: TicketQrErrorCode[] = [
  'NOT_FOUND',
  'TICKET_REVOKED',
  'TICKET_SHOW_UNAVAILABLE',
  'SHOW_CANCELLED',
  'QR_NOT_CONFIGURED',
];

export function ticketQrErrorCode(error: unknown): TicketQrErrorCode | undefined {
  if (!(error instanceof ApiError)) return undefined;
  const code = (error.problem as { errorCode?: string } | undefined)?.errorCode;
  return QR_ERROR_CODES.find((known) => known === code);
}

export const ticketApi = {
  list(signal?: AbortSignal, cursor?: string | null, limit = 20): Promise<TicketPage> {
    const params = new URLSearchParams({ limit: String(limit) });
    if (cursor) params.set('cursor', cursor);
    const query = `?${params.toString()}`;
    return apiFetch<TicketPage>(`${ME}${query}`, { signal });
  },

  /**
   * Lấy QR theo D7 (endpoint riêng, không nhét token vào danh sách vé).
   *
   * <b>Không cache kết quả.</b> Token sống hạn; giữ trong `sessionStorage` là đủ để dùng lại
   * trong một phiên, nhưng ghi vào storage bền vững là tự tạo một bản sao token QR ngoài tầm
   * kiểm soát của backend.
   */
  qr(ticketId: string, signal?: AbortSignal): Promise<TicketQr> {
    return apiFetch<TicketQr>(`${ME}/${encodeURIComponent(ticketId)}/qr`, {
      signal,
      cache: 'no-store',
    });
  },
};

export { ApiError };
