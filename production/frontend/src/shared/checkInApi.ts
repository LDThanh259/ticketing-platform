import { ApiError } from './apiTypes';
import { apiFetch } from './apiClient.v2';

const ADMISSION = '/api/admission';
const DEVICE_ID_STORAGE_KEY = 'ticketing.scanner.device-id';

function getScannerDeviceId(): string | undefined {
  try {
    let id = window.localStorage.getItem(DEVICE_ID_STORAGE_KEY);
    if (!id) {
      id = crypto.randomUUID();
      window.localStorage.setItem(DEVICE_ID_STORAGE_KEY, id);
    }
    return id;
  } catch {
    return undefined;
  }
}

export interface TicketQrPublicKey {
  kid: string;
  algorithm: string;
  publicKeySpkiBase64: string;
  notBefore: string;
  notAfter?: string | null;
  acceptsVerification: boolean;
}

export interface CheckInRequest {
  showId: string;
  qrToken: string;
  gateId: string;
}

export interface StaffCheckInScope {
  assignmentId: string;
  showId: string;
  gateId: string;
  gateCode: string;
  gateName: string;
}

export interface OfflineTicketChange {
  ticketId: string;
  tokenVersion: number;
  isRevoked: boolean;
}

export interface CheckInAccepted {
  ticketId: string;
  showId: string;
  gateId: string;
  /** null = vé không có snapshot ghế; KHÔNG có nghĩa là vé GA. */
  seatLabel?: string | null;
  sectionId?: string | null;
  checkedInAt: string;
  result: 'accepted';
  eventName?: string | null;
  showStartAt?: string | null;
  venueName?: string | null;
}

/**
 * Mã kết quả mà server trả về. Đây là nguồn sự thật duy nhất: client KHÔNG tự xác minh chữ ký QR
 * và KHÔNG tự kết luận vé hợp lệ — làm vậy là tạo ra một cổng vé thứ hai chạy trên thiết bị
 * của nhân viên, đúng loại lỗi mà toàn bộ D1 cố tránh.
 */
export type CheckInErrorCode =
  | 'TICKET_ALREADY_USED'
  | 'TICKET_REVOKED'
  | 'SHOW_CANCELLED'
  | 'WRONG_SHOW'
  | 'INVALID_TOKEN'
  | 'EXPIRED_TOKEN'
  | 'IDEMPOTENCY_KEY_REUSED'
  | 'IDEMPOTENCY_IN_PROGRESS'
  | 'CHECKIN_FORBIDDEN'
  | 'VALIDATION_ERROR'
  | 'QR_KEYS_UNAVAILABLE'
  | 'RATE_LIMITED'
  | 'TICKET_NOT_IN_OFFLINE_SNAPSHOT';

export type CheckInOutcome =
  | { status: 'accepted'; accepted: CheckInAccepted }
  | { status: 'denied'; code: CheckInErrorCode; firstCheckedInAt?: string | null }
  /**
   * Không xác nhận được (mạng, timeout, 5xx). KHÔNG được hiện Accepted.
   *
   * <p>`errorCode` chỉ có khi server trả mã lỗi quen thuộc kèm 5xx — ví dụ
   * `QR_KEYS_UNAVAILABLE` (D6 fail-closed). Nó cho UI biết đây là cổng đang hỏng cấu hình khóa
   * chứ không phải sự cố có thể tự hết.</p>
   */
  | {
      status: 'unconfirmed';
      /**
       * `auth` = phiên nhân viên hết hạn/chưa đăng nhập. Server KHÔNG hề xem vé nên tuyệt đối
       * không được gộp vào `denied` (xem `submitCheckIn`).
       */
      reason: 'network' | 'timeout' | 'server' | 'auth' | 'processing' | 'rate-limited';
      errorCode?: CheckInErrorCode;
      retryAfterSeconds?: number;
  };

export async function getMyCheckInScopes(signal?: AbortSignal): Promise<StaffCheckInScope[]> {
  const response = await apiFetch<{ items: StaffCheckInScope[] }>(
    `${ADMISSION}/my-check-in-scopes`,
    { signal }
  );
  return response.items;
}

export async function createOfflineCheckInBundle(showId: string, gateId: string, signal?: AbortSignal) {
  return apiFetch<import('../scanner/offlineScanner').OfflineCheckInBundle>(`${ADMISSION}/offline-check-in-bundles`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ showId, gateId }), signal,
  });
}

export async function getOfflineTicketChanges(bundleId: string, signal?: AbortSignal) {
  return apiFetch<{ changes: OfflineTicketChange[] }>(
    `${ADMISSION}/offline-check-in-bundles/${encodeURIComponent(bundleId)}/ticket-changes`, { signal }
  );
}

export async function getOfflineCheckInStatuses(eventIds: string[], signal?: AbortSignal) {
  return apiFetch<{ serverNow: string; items: {
    eventId: string; ticketId: string; outcome: 'Accepted' | 'Conflict';
    checkedInAt?: string | null; conflictWithEventId?: string | null;
  }[] }>(`${ADMISSION}/offline-check-ins/status`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ eventIds }), signal,
  });
}

export async function syncOfflineCheckIns(
  bundleId: string,
  scans: Pick<import('../scanner/offlineScanner').OfflineQueuedScan, 'eventId' | 'qrToken' | 'scannedAt'>[],
  signal?: AbortSignal
) {
  const deviceId = getScannerDeviceId();
  return apiFetch<{ items: {
    eventId: string; outcome: string; errorCode?: string; warnings?: string[]; checkedInAt?: string;
  }[] }>(
    `${ADMISSION}/offline-check-ins/sync`, {
      method: 'POST', headers: {
        'Content-Type': 'application/json',
        ...(deviceId ? { 'X-Scanner-Device-Id': deviceId } : {}),
      },
      body: JSON.stringify({ bundleId, scans }), signal,
    }
  );
}

export function checkInErrorCode(error: unknown): CheckInErrorCode | undefined {
  if (!(error instanceof ApiError)) return undefined;
  const code = (error.problem as { errorCode?: string } | undefined)?.errorCode;
  return typeof code === 'string' ? (code as CheckInErrorCode) : undefined;
}

/**
 * Gửi một lần quét vé.
 *
 * <p><b>Idempotency-Key do caller giữ.</b> Khi timeout rồi thử lại, caller phải dùng LẠI key cũ
 * cho cùng một lần quét: server trả lại đúng kết quả cũ thay vì quét lại. Một lần quét MỚI (vé
 * khác, cùng vé nhưng quét lại chủ ý) phải sinh key mới.</p>
 */
export async function submitCheckIn(
  request: CheckInRequest,
  idempotencyKey: string,
  signal?: AbortSignal
): Promise<CheckInOutcome> {
  const deviceId = getScannerDeviceId();
  try {
    const accepted = await apiFetch<CheckInAccepted>(`${ADMISSION}/check-ins`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Idempotency-Key': idempotencyKey,
        ...(deviceId ? { 'X-Scanner-Device-Id': deviceId } : {}),
      },
      body: JSON.stringify(request),
      signal,
    });
    return { status: 'accepted', accepted };
  } catch (error: unknown) {
    if (error instanceof ApiError) {
      // status 0 = không gọi được máy chủ (mạng/CORS/DNS). KHÔNG phải "vé bị từ chối": server
      // chưa trả lời, nên tuyệt đối không được coi là kết quả của lần quét.
      if (error.status === 0) return { status: 'unconfirmed', reason: 'network' };
      if (error.status >= 500) {
        // 5xx = server chưa kịp kết luận về vé. Vẫn "chưa xác nhận", nhưng mang theo mã nếu có
        // để UI đổi thông điệp (QR_KEYS_UNAVAILABLE = cổng hỏng cấu hình khóa, D6).
        return { status: 'unconfirmed', reason: 'server', errorCode: checkInErrorCode(error) };
      }
      // 401 = phiên nhân viên hết hạn. Server dừng lại ở bước xác thực nên CHƯA có kết luận gì
      // về vé; báo "từ chối vào cổng" là nói dối khách và khiến nhân viên chặn nhầm một vé hợp lệ.
      if (error.status === 401) return { status: 'unconfirmed', reason: 'auth' };
      const code = checkInErrorCode(error);
      // These responses happen before the ticket decision. Keep the same key/body so the
      // operator can safely retry this exact scan after the server's short cooldown.
      if (code === 'IDEMPOTENCY_IN_PROGRESS') {
        return {
          status: 'unconfirmed',
          reason: 'processing',
          retryAfterSeconds: error.retryAfterSeconds ?? 2,
        };
      }
      if (error.status === 429 || code === 'RATE_LIMITED') {
        return {
          status: 'unconfirmed',
          reason: 'rate-limited',
          retryAfterSeconds: error.retryAfterSeconds,
        };
      }
      if (!code) {
        // 401/403/422 không kèm mã lỗi quen thuộc vẫn là "bị từ chối", không phải chưa xác nhận.
        return { status: 'denied', code: code ?? 'VALIDATION_ERROR' };
      }
      return {
        status: 'denied',
        code,
        firstCheckedInAt: (error.problem as { firstCheckedInAt?: string } | undefined)
          ?.firstCheckedInAt,
      };
    }
    return { status: 'unconfirmed', reason: 'network' };
  }
}
