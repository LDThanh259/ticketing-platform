import type { CreateHoldRequest, CreateOrderRequest, HoldItemView, OrderStatusName } from '../shared/bookingApi';
import type { AvailabilitySnapshot } from '../shared/inventoryApi';
import type { PublicTicketTypeDto } from '../shared/catalogApi';
import { resolveCurrency, toMinor, type SupportedCurrency } from '../shared/money';

// =====================================================================================
// Thuần logic của hành trình mua vé. Tách khỏi component để test được không cần DOM.
//
// Mọi phép tính ở đây là ƯỚC LƯỢNG phía client để hiển thị "tổng tiền buyer đang xác
// nhận". Backend vẫn là nguồn giá chuẩn: `CreateOrderHandler.PriceAsync` chụp giá từ
// Catalog rồi so với `acceptedTotal`, lệch là trả `PRICE_CHANGED`.
// =====================================================================================

/**
 * Version điều khoản mua vé. Backend KHÔNG có endpoint terms catalog — `termsVersion`
 * chỉ được validate độ dài 1..64 rồi lưu vào order. Ta dùng đúng hằng số điều khoản
 * mà frontend đã có cho luồng tài khoản thay vì bịa thêm một giá trị trôi dạt.
 */
export const CHECKOUT_TERMS_VERSION = 'terms-2026-09';

export type SelectionInput = {
  showId: string;
  /** inventoryUnitId đã chọn. */
  seatIds: readonly string[];
  /** GA: ticketTypeId → số lượng. */
  gaQuantities: Readonly<Record<string, number>>;
  availability: AvailabilitySnapshot;
  ticketTypes: readonly PublicTicketTypeDto[];
};

export type SelectionResult = {
  request: CreateHoldRequest;
  /** Lý do không gửi được hold (chọn rỗng / người dùng đổi ghế) — không gọi API. */
  reason?: 'empty' | 'stale-seat' | 'no-bucket';
};

/**
 * Chuyển lựa chọn trên UI thành body `POST /api/booking/holds`.
 *
 * Chặn trước khi gọi API khi: lựa chọn rỗng, ghế đã không còn `status === 0`
 * (Available) trong snapshot, hoặc lượng GA không còn bucket tương ứng.
 */
export function buildHoldRequest(input: SelectionInput): SelectionResult {
  const available = new Set(
    input.availability.seats.filter((seat) => seat.status === 0).map((seat) => seat.id),
  );
  const seats = input.seatIds.filter((id) => available.has(id));
  if (input.seatIds.length > 0 && seats.length !== input.seatIds.length) {
    return { request: { showId: input.showId, seats: [], gaItems: [] }, reason: 'stale-seat' };
  }

  const gaItems = Object.entries(input.gaQuantities)
    .filter(([, quantity]) => quantity > 0)
    .map(([ticketTypeId, quantity]) => {
      const bucket = input.availability.buckets.find((item) => item.ticketTypeId === ticketTypeId);
      return { ticketTypeId, bucketId: bucket?.id ?? '', quantity };
    });
  if (gaItems.some((item) => !item.bucketId)) {
    return { request: { showId: input.showId, seats: [], gaItems: [] }, reason: 'no-bucket' };
  }

  if (seats.length === 0 && gaItems.length === 0) {
    return { request: { showId: input.showId, seats: [], gaItems: [] }, reason: 'empty' };
  }

  return {
    request: {
      showId: input.showId,
      seats: seats.map((inventoryUnitId) => ({ inventoryUnitId })),
      gaItems: gaItems.map(({ bucketId, quantity }) => ({ bucketId, quantity })),
    },
  };
}

export type PricedLine = { label: string; quantity: number; unitPriceMinor: number };
export type PricedSelection = { lines: PricedLine[]; totalMinor: number; complete: boolean; currency: SupportedCurrency };

/**
 * Định giá lựa chọn từ đúng nguồn server dùng: `inventory_unit.ticket_type_id` /
 * `inventory_bucket.ticket_type_id` → `ticket_type.price`. `complete === false` khi
 * thiếu ánh xạ, lúc đó KHÔNG được gửi `acceptedTotal` (0 sẽ tạo ra
 * `PRICE_CHANGED` gây nhiễu thay vì nói rõ không định giá được).
 */
export function priceSelection(
  items: readonly HoldItemView[],
  availability: AvailabilitySnapshot,
  ticketTypes: readonly PublicTicketTypeDto[],
  seatLabel: (inventoryUnitId: string) => string,
  currency?: string | null,
): PricedSelection {
  const resolved = resolveCurrency(currency);
  const priceOf = (ticketTypeId: string) => ticketTypes.find((ticket) => ticket.id === ticketTypeId)?.price;
  const byTicketType = new Map<string, PricedLine>();

  for (const item of items) {
    const seat = item.inventoryUnitId
      ? availability.seats.find((candidate) => candidate.id === item.inventoryUnitId)
      : undefined;
    const bucket = item.bucketId
      ? availability.buckets.find((candidate) => candidate.id === item.bucketId)
      : undefined;
    const ticketTypeId = seat?.ticketTypeId ?? bucket?.ticketTypeId;
    if (!ticketTypeId) return { lines: [], totalMinor: 0, complete: false, currency: resolved };

    const price = priceOf(ticketTypeId);
    if (price === undefined) return { lines: [], totalMinor: 0, complete: false, currency: resolved };

    // `toMinor` dùng chung quy tắc với backend `CurrencyCatalog.ToMinor`:
    // VND 0 chữ số nên bằng `Math.round(price)`, còn USD/EUR/GBP nhân 100.
    // Nếu để mặc định VND, một vé $350.50 sẽ bị tính thành 350 cent ($3.50).
    const unitPriceMinor = toMinor(price, resolved);
    const line = byTicketType.get(ticketTypeId);
    if (line) {
      line.quantity += item.quantity;
      line.unitPriceMinor = unitPriceMinor;
    } else {
      byTicketType.set(ticketTypeId, {
        label: seat ? seatLabel(item.inventoryUnitId!) : ticketTypes.find((t) => t.id === ticketTypeId)?.name ?? 'Vé',
        quantity: item.quantity,
        unitPriceMinor,
      });
    }
  }

  const lines = [...byTicketType.values()];
  return {
    lines,
    totalMinor: lines.reduce((sum, line) => sum + line.quantity * line.unitPriceMinor, 0),
    complete: lines.length > 0,
    currency: resolved,
  };
}

/**
 * Số ms còn lại tính từ ĐỒNG HỒ SERVER: `expiresAt` và `serverTime` đều của DB nên
 * chênh lệch đồng hồ trình duyệt bị triệt tiêu. `loadedAt` là lúc client nhận hold —
 * chỉ dùng để trượt thời gian, không phải nguồn sự thật và không gia hạn TTL.
 */
export function holdRemainingMs(
  expiresAt: string,
  serverTime: string,
  loadedAt: number,
  now: number,
): number {
  const deadline = Date.parse(expiresAt);
  const serverNow = Date.parse(serverTime);
  if (!Number.isFinite(deadline) || !Number.isFinite(serverNow)) return 0;
  return Math.max(0, deadline - serverNow - (now - loadedAt));
}

/** "14:59" / "00:45" — luôn phút:giây để đếm ngược. */
export function formatRemaining(msRemaining: number): string {
  const total = Math.max(0, Math.floor(msRemaining / 1000));
  const minutes = Math.floor(total / 60);
  const seconds = total % 60;
  return `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
}

// -------------------------------------------------------------------------------------
// Idempotency
// -------------------------------------------------------------------------------------

/**
 * Giữ MỘT key cho mỗi payload: retry cùng payload dùng lại key (server replay trả
 * đúng resource cũ), payload đổi thì sinh key mới — vì server băm fingerprint
 * (`ComputeFingerprint` / `ComputeOrderFingerprint`) và trả `IDEMPOTENCY_KEY_REUSED`
 * nếu tái sử dụng key cho payload khác.
 */
export class IdempotencyKey {
  private key = '';
  private fingerprint = '';

  forRequest(fingerprint: string): string {
    if (fingerprint !== this.fingerprint) {
      this.fingerprint = fingerprint;
      this.key = crypto.randomUUID();
    }
    return this.key;
  }

  /** Đổi chủ ngữ (ví dụ sang bước thanh toán) thì phải có key riêng. */
  reset(): void {
    this.key = '';
    this.fingerprint = '';
  }
}

/** Fingerprint ổn định của body checkout — thứ tự key cố định để serialize không nhảy. */
export function orderFingerprint(request: CreateOrderRequest): string {
  return JSON.stringify([
    request.holdId,
    request.buyer.fullName.trim(),
    request.buyer.email.trim(),
    request.buyer.phone.trim(),
    request.termsAccepted,
    request.termsVersion,
    request.acceptedTotal,
    request.acceptedFeePolicyVersion,
    request.acceptedCurrency?.trim().toUpperCase() ?? null,
  ]);
}

// -------------------------------------------------------------------------------------
// Buyer validation — soi lại đúng ValidateBuyer() phía server
// -------------------------------------------------------------------------------------

export type BuyerField = 'fullName' | 'email' | 'phone' | 'terms';
export type BuyerErrors = Partial<Record<BuyerField, string>>;

/** Rules lấy từ `CreateOrderHandler.ValidateBuyer`. */
export function validateBuyer(
  buyer: { fullName: string; email: string; phone: string },
  termsAccepted: boolean,
): BuyerErrors {
  const errors: BuyerErrors = {};
  const name = buyer.fullName.trim();
  const email = buyer.email.trim();
  const phone = buyer.phone.trim();

  if (name.length < 1 || name.length > 200) errors.fullName = 'Họ tên phải dài 1–200 ký tự.';
  if (email.length < 3 || email.length > 254 || !looksLikeEmail(email)) {
    errors.email = 'Email không hợp lệ.';
  }
  if (phone.length < 8 || phone.length > 20) errors.phone = 'Số điện thoại phải dài 8–20 ký tự.';
  if (!termsAccepted) errors.terms = 'Bạn cần đồng ý với điều khoản trước khi thanh toán.';
  return errors;
}

/** `CreateOrderHandler.LooksLikeEmail`. */
function looksLikeEmail(email: string): boolean {
  const at = email.indexOf('@');
  return at > 0 && at === email.lastIndexOf('@') && at < email.length - 1 && !email.includes(' ');
}

// -------------------------------------------------------------------------------------
// Hiển thị trạng thái
// -------------------------------------------------------------------------------------

/** Nhãn tiếng Việt của `OrderStatus`. Không suy diễn trạng thái ngoài enum. */
export const ORDER_STATUS_LABEL: Record<OrderStatusName, string> = {
  PendingPayment: 'Chờ thanh toán',
  Paid: 'Đã thanh toán',
  Expired: 'Đã hết hạn',
  Cancelled: 'Đã hủy',
  LateSuccessRefundPending: 'Thanh toán đến muộn — đang chờ hoàn tiền',
};

/** Trạng thái còn có thể chờ backend xác nhận. */
export function isAwaitingVerification(status: OrderStatusName): boolean {
  return status === 'PendingPayment';
}
