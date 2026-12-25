import { apiFetch } from './apiClient.v2';
import { ApiError, type ApiProblemDetails } from './apiTypes';
import type { SupportedCurrency } from './money';

// =====================================================================================
// Typed client cho PUBLIC Booking API + Payment API.
//
// Nguồn sự thật (đã đối chiếu trực tiếp, không suy đoán):
//   - production/backend/src/Modules/Ticketing.Booking/Api/BookingPublicEndpoints.cs
//   - production/backend/src/Modules/Ticketing.Booking/Api/BookingContracts.cs
//   - production/backend/src/Modules/Ticketing.Booking/Api/BookingProblem.cs
//   - production/backend/src/Modules/Ticketing.Payment/Api/PaymentEndpoints.cs
//
// Sau OPENAPI-BASEPATH-001 (D12, 2026-09-30) `src/shared/api.generated.ts` đã regenerate:
// path key của Booking ghi đủ tiền tố runtime `/api/booking`, `CreateHoldRequest` không còn
// `selection` union, `CreateOrderRequest` đã có `termsAccepted`/`acceptedTotal`, và
// `OrderView`/`OrderStatus` đã khớp backend (`amountMinor`/`currency`, enum PascalCase).
// Comment "generated STALE" trước đây không còn đúng; nếu spec Booking drift thì phải
// đối chiếu lại trước khi dùng type generated cho module này.
//
// Lưu ý PII: KHÔNG có endpoint nào ở đây nhận `actorId`; server luôn resolve actor từ
// session. OrderView không chứa PII; contact chỉ lấy qua endpoint receipt owner-scoped.
// =====================================================================================

const BOOKING = '/api/booking';

/** `HoldStatus.ToString()` — server serialize enum dạng PascalCase. */
export type HoldStatusName = 'Active' | 'Converted' | 'Expired' | 'Cancelled';

/** `OrderStatus.ToString()` (production/backend/.../Domain/OrderStatus.cs). */
export type OrderStatusName =
  | 'PendingPayment'
  | 'Paid'
  | 'Expired'
  | 'Cancelled'
  | 'LateSuccessRefundPending';

// -------------------------------------------------------------------------------------
// Holds — POST /api/booking/holds
// -------------------------------------------------------------------------------------

/** `CreateHoldBody`: `seats`/`gaItems` là null-safe, thiếu = danh sách rỗng. */
export interface CreateHoldRequest {
  showId: string;
  seats: { inventoryUnitId: string }[];
  gaItems: { bucketId: string; quantity: number }[];
}

/**
 * `CreateHoldResponse` — 201 tạo mới, 200 idempotent replay, CÙNG shape.
 * `serverTime` là mốc DB (NOW()) dùng để suy ra deadline: không gia hạn TTL ở client.
 */
export interface CreateHoldResult {
  holdId: string;
  expiresAt: string;
  serverTime: string;
}

/** `HoldItemView` — đúng một trong hai nhánh có giá trị. */
export interface HoldItemView {
  inventoryUnitId: string | null;
  bucketId: string | null;
  quantity: number;
}

/** `HoldResponse` — `effectiveStatus` đã tính cả deadline, không chỉ cột `Status`. */
export interface HoldView {
  id: string;
  showId: string;
  status: HoldStatusName;
  effectiveStatus: HoldStatusName;
  expiresAt: string;
  serverTime: string;
  items: HoldItemView[];
}

/** `CancelHoldResponse` — DELETE idempotent, luôn trả trạng thái hiện tại. */
export interface CancelHoldResult {
  holdId: string;
  status: string;
}

export interface CancelOrderResult {
  orderId: string;
  status: string;
}

// -------------------------------------------------------------------------------------
// Orders — POST /api/booking/orders
// -------------------------------------------------------------------------------------

export interface BuyerInput {
  fullName: string;
  email: string;
  phone: string;
}

/** `CreateOrderBody`. `acceptedTotal` là MINOR UNITS CỦA BACKEND (VND: nguyên đồng). */
export interface CreateOrderRequest {
  holdId: string;
  buyer: BuyerInput;
  termsAccepted: boolean;
  termsVersion: string;
  acceptedTotal: number;
  acceptedFeePolicyVersion: number;
  /**
   * Currency mà khách xác nhận — CHỈ ĐỂ SO SÁNH, giống `acceptedTotal`.
   * Server luôn lấy tiền và currency từ Catalog; lệch thì trả PRICE_CHANGED.
   */
  acceptedCurrency?: SupportedCurrency;
}

export interface FeeQuote {
  ticketSubtotalMinor: number;
  platformFeeMinor: number;
  vatOnFeeMinor: number;
  buyerTotalMinor: number;
  currency: SupportedCurrency;
  feeBearer: 'Organizer';
  feePolicyId: string;
  feePolicyVersion: number;
}

/** `OrderItemView` — snapshot giá gom theo TicketTypeId. */
export interface OrderItemView {
  orderItemId?: string | null;
  seats?: { ticketOrdinal: number; inventoryUnitId: string; seatLabel: string; sectionId: string }[] | null;
  ticketTypeId: string;
  quantity: number;
  unitPriceMinor: number;
  ticketTypeName?: string | null;
}

/**
 * `OrderView` — shape DUY NHẤT dùng cho POST /orders (201/replay 200) và
 * GET /orders/{id}. Không có `orderCode`, không có buyer PII.
 */
export interface OrderView {
  orderId: string;
  holdId: string;
  status: OrderStatusName;
  amountMinor: number;
  currency: SupportedCurrency;
  expiresAt: string;
  createdAt: string;
  paidAt?: string | null;
  items: OrderItemView[];
  eventId?: string | null;
  showId?: string | null;
  showEndAt?: string | null;
  eventName?: string | null;
  showStartAt?: string | null;
  venueName?: string | null;
  venueAddress?: string | null;
  ticketSubtotalMinor: number;
  platformFeeMinor: number;
  vatOnFeeMinor: number;
  buyerTotalMinor: number;
  feeBearer: 'Organizer';
  feePolicyId: string;
  feePolicyVersion: number;
}

export interface OrderReceiptView {
  buyerFullName: string | null;
  buyerEmail: string | null;
  buyerPhone: string | null;
}

/** Thông tin chuyển khoản cho "Thanh toán với ban tổ chức"; chỉ chủ đơn đang chờ thanh toán đọc được. */
export interface OrderTransferInstructions {
  /** false: sự kiện chưa khai báo số tài khoản nhận tiền. */
  available: boolean;
  /** Nội dung chuyển khoản = mã đơn ngắn mà ban tổ chức dùng để đối chiếu. */
  reference: string;
  amountMinor: number;
  currency: string;
  expiresAt: string;
  bankName: string | null;
  bankBranch: string | null;
  accountNumber: string | null;
  accountHolder: string | null;
}

export interface OrderPage {
  items: OrderView[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/** `PendingCheckoutStage` — bước checkout còn thiếu. */
export type PendingCheckoutStage = 'BuyerInfo' | 'Payment';
/** `PendingCheckoutState` — trạng thái hiệu lực theo đồng hồ DB. */
export type PendingCheckoutStatus = 'Active' | 'PendingPayment' | 'Expired';

export interface PendingCheckoutLine {
  ticketTypeName: string | null;
  quantity: number;
  unitPriceMinor: number | null;
  seatLabels: string[];
}

/** Một lượt đang chờ: `orderId === null` nghĩa là mới giữ chỗ, chưa tạo đơn. */
export interface PendingCheckoutView {
  holdId: string;
  orderId: string | null;
  stage: PendingCheckoutStage;
  status: PendingCheckoutStatus;
  expiresAt: string;
  createdAt: string;
  eventId: string | null;
  showId: string | null;
  eventName: string | null;
  showStartAt: string | null;
  venueName: string | null;
  currency: string | null;
  /** null khi không định giá được; là tiền vé tạm tính khi `amountIsEstimate`. */
  amountMinor: number | null;
  amountIsEstimate: boolean;
  lines: PendingCheckoutLine[];
}

/** `GET /api/booking/pending-checkouts` — `serverTime` để đếm ngược theo đồng hồ DB. */
export interface PendingCheckoutList {
  items: PendingCheckoutView[];
  serverTime: string;
}

// -------------------------------------------------------------------------------------
// Payments
// -------------------------------------------------------------------------------------

/**
 * `POST /api/payments/attempts` (VNPay) — 201 và 200 replay đều có `redirectUrl`
 * vì adapter dựng lại URL từ `ProviderReference` đã lưu.
 */
export interface VnpayAttemptResult {
  attemptId: string;
  redirectUrl: string;
}

/**
 * `POST /api/payments/paypal/attempts` — 201 (tạo mới) và 200 (replay cùng key, hoặc
 * attempt Pending sẵn có khi gửi key khác) trả CÙNG shape.
 *
 * `redirectUrl` là approval URL ĐÃ LƯU của đúng attempt đó: replay không tạo attempt mới,
 * không gọi PayPal tạo checkout mới và không đổi amount — buyer tiếp tục đúng approval cũ.
 * `null` nghĩa là attempt không còn dùng được (hết hạn / đã trả / đã hoàn tiền) → đọc trạng
 * thái đơn. TUYỆT ĐỐI không bịa URL. Xem docs/api/openapi.yaml#/api/payments/paypal/attempts.
 */
export interface PaypalAttemptResult {
  attemptId: string;
  provider: string;
  providerReference: string;
  status: string;
  redirectUrl: string | null;
}

/** `error` ổn định của Payment module (body JSON thường, KHÔNG phải problem+json). */
export type PaymentErrorName =
  | 'invalid_idempotency_key'
  | 'order_id_required'
  | 'order_not_payable'
  | 'payment_amount_not_positive'
  | 'payment_pending_reconciliation'
  | 'hold_expiring'
  | 'payment_attempt_active'
  | 'checkout_creation_failed'
  | 'approval_url_unavailable'
  | 'idempotency_key_provider_mismatch'
  | 'currency_not_supported';

/**
 * `POST /api/payments/paypal/capture` — 200 `{ status, transactionReference }`,
 * 202 `{ status: 'UnknownPendingReconciliation' }` khi timeout, 200 `{ status:
 * 'already_paid' }`. Capture KHÔNG bao giờ tự ghi Paid: chỉ webhook đã verify mới được.
 */
export interface PaypalCaptureResult {
  status: string;
  transactionReference?: string | null;
}

// -------------------------------------------------------------------------------------
// Error helpers
// -------------------------------------------------------------------------------------

/** Extension members RFC 7807 do BookingProblem/PaymentEndpoints thêm vào. */
interface BookingProblemBody extends ApiProblemDetails {
  errorCode?: string;
  /** Only present when the same buyer already has an active hold for the show. */
  existingHoldId?: string;
  /** Only present when the same buyer already has a pending order for the show. */
  existingOrderId?: string;
  existingOrderHoldId?: string;
  /** Chỉ có trong `PRICE_CHANGED` (CreateOrderResult.AmountMinor). */
  amountMinor?: number;
  currency?: string;
  ticketSubtotalMinor?: number;
  platformFeeMinor?: number;
  vatOnFeeMinor?: number;
  buyerTotalMinor?: number;
  feeBearer?: 'Buyer' | 'Organizer';
  feePolicyVersion?: number;
  /** Payment module trả `Results.*({ error })` — KHÔNG phải problem+json. */
  error?: string;
  /** Chỉ có trong 409 `checkout_creation_failed`: phải gửi Idempotency-Key MỚI. */
  retryWithNewIdempotencyKey?: boolean;
  /** Chỉ có trong 409 `payment_attempt_active`: provider đang giữ attempt Pending chặn. */
  provider?: string;
}

function problemBody(error: unknown): BookingProblemBody | undefined {
  if (!(error instanceof ApiError)) return undefined;
  // Payment module trả `Results.Conflict(new { error, ...flags })` — JSON thường, KHÔNG phải
  // problem+json. `apiClient.v2` giữ nguyên cả object nên `error.problem` là object có
  // `error` (string) cộng thêm các cờ đi kèm; với body cũ chỉ có chuỗi thì vẫn chuẩn hoá được.
  const problem = error.problem as BookingProblemBody | string | undefined;
  if (typeof problem === 'string') return { error: problem };
  return problem ?? undefined;
}

/** Mã lỗi ổn định của Booking (BookingProblem.Map). */
export type BookingErrorName =
  | 'AUTH_REQUIRED'
  | 'NOT_FOUND'
  | 'VALIDATION_ERROR'
  | 'INVENTORY_UNAVAILABLE'
  | 'HOLD_EXPIRED'
  | 'HOLD_EXPIRING_TOO_SOON'
  | 'HOLD_NOT_ACTIVE'
  | 'ACTIVE_HOLD_EXISTS'
  | 'PENDING_ORDER_EXISTS'
  | 'ORDER_ALREADY_CREATED'
  | 'PRICE_CHANGED'
  | 'FEE_POLICY_UNAVAILABLE'
  | 'IDEMPOTENCY_KEY_REUSED'
  | 'CONCURRENT_MODIFICATION'
  | 'DUPLICATE_SEAT_IN_REQUEST'
  | 'ORDER_QUANTITY_OUT_OF_RANGE'
  | 'TICKET_TYPE_NOT_ACTIVE'
  | 'IDEMPOTENCY_REPLAY_UNAVAILABLE';

export function bookingErrorCode(error: unknown): BookingErrorName | undefined {
  return problemBody(error)?.errorCode as BookingErrorName | undefined;
}

export function existingHoldId(error: unknown): string | undefined {
  const body = problemBody(error);
  return body?.errorCode === 'ACTIVE_HOLD_EXISTS' && typeof body.existingHoldId === 'string'
    ? body.existingHoldId
    : undefined;
}

export function existingPendingOrder(error: unknown): { orderId: string; holdId: string } | undefined {
  const body = problemBody(error);
  return body?.errorCode === 'PENDING_ORDER_EXISTS'
    && typeof body.existingOrderId === 'string'
    && typeof body.existingOrderHoldId === 'string'
    ? { orderId: body.existingOrderId, holdId: body.existingOrderHoldId }
    : undefined;
}

/** `error` của Payment module (không phải problem+json). */
export function paymentErrorCode(error: unknown): PaymentErrorName | undefined {
  return problemBody(error)?.error as PaymentErrorName | undefined;
}

/**
 * Provider mà server từ chối băng qua: với `payment_attempt_active` là provider đang giữ
 * attempt Pending chặn; với `idempotency_key_provider_mismatch` là provider đã dùng key
 * này rồi. `undefined` khi server không gửi kèm — luôn đi cùng fallback chung, không đoán.
 */
export function blockingPaymentProvider(error: unknown): string | undefined {
  return problemBody(error)?.provider;
}

/**
 * Currency mà server báo trong `currency_not_supported` — cho biết cổng nào không dùng
 * được VỚI tiền tệ nào, thay vì một thông báo chung. `undefined` khi server không gửi.
 */
export function unsupportedPaymentCurrency(error: unknown): string | undefined {
  const body = problemBody(error);
  return body?.error === 'currency_not_supported' ? body.currency : undefined;
}

/** Body 409 của Payment khi yêu cầu client đổi Idempotency-Key. */
export interface RetryWithNewKey {
  retryWithNewIdempotencyKey: true;
}

/**
 * `checkout_creation_failed` giữ nguyên Idempotency-Key sẽ fail mãi — server nói rõ phải
 * dùng key MỚI. Không đọc cờ này thì thông báo "thử lại sau" là đường cụt.
 */
export function retryWithNewKey(error: unknown): boolean {
  const body = problemBody(error);
  return body?.retryWithNewIdempotencyKey === true;
}

/** Giá server trả về kèm `PRICE_CHANGED`; `null` nếu lỗi khác. */
export function priceChangedAmount(error: unknown): {
  amountMinor: number;
  currency?: string;
  ticketSubtotalMinor?: number;
  platformFeeMinor?: number;
  vatOnFeeMinor?: number;
  buyerTotalMinor?: number;
  feeBearer?: 'Buyer' | 'Organizer';
  feePolicyVersion?: number;
} | null {
  const body = problemBody(error);
  if (body?.errorCode !== 'PRICE_CHANGED' || typeof body.amountMinor !== 'number') return null;
  return {
    amountMinor: body.amountMinor,
    currency: body.currency,
    ticketSubtotalMinor: body.ticketSubtotalMinor,
    platformFeeMinor: body.platformFeeMinor,
    vatOnFeeMinor: body.vatOnFeeMinor,
    buyerTotalMinor: body.buyerTotalMinor,
    feeBearer: body.feeBearer,
    feePolicyVersion: body.feePolicyVersion,
  };
}

// -------------------------------------------------------------------------------------
// Calls
// -------------------------------------------------------------------------------------

function json<T>(method: 'POST' | 'DELETE', path: string, body: unknown, idempotencyKey?: string): Promise<T> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey;
  return apiFetch<T>(path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
}

export const bookingApi = {
  /** 201 tạo mới / 200 replay. Bắt buộc `Idempotency-Key` 1..255 ký tự. */
  createHold(request: CreateHoldRequest, idempotencyKey: string, signal?: AbortSignal) {
    return apiFetch<CreateHoldResult>(`${BOOKING}/holds`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(request),
      signal,
    });
  },

  /** Chỉ trả hold của chính actor; hold lạ và không tồn tại cùng trả 404. */
  getHold(holdId: string, signal?: AbortSignal) {
    return apiFetch<HoldView>(`${BOOKING}/holds/${encodeURIComponent(holdId)}`, { signal });
  },

  getFeeQuote(holdId: string, signal?: AbortSignal) {
    return apiFetch<FeeQuote>(`${BOOKING}/holds/${encodeURIComponent(holdId)}/quote`, { signal });
  },

  /** Idempotent — nhấn hủy nhiều lần vẫn chỉ release inventory đúng một lần. */
  cancelHold(holdId: string) {
    return json<CancelHoldResult>('DELETE', `${BOOKING}/holds/${encodeURIComponent(holdId)}`, undefined);
  },

  /** 201 tạo mới / 200 replay — cùng shape `OrderView`. */
  createOrder(request: CreateOrderRequest, idempotencyKey: string, signal?: AbortSignal) {
    return apiFetch<OrderView>(`${BOOKING}/orders`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey },
      body: JSON.stringify(request),
      signal,
    });
  },

  cancelOrder(orderId: string) {
    return json<CancelOrderResult>('POST', `${BOOKING}/orders/${encodeURIComponent(orderId)}/cancel`, undefined);
  },

  /** Nguồn hiển thị trạng thái sau khi quay lại từ provider. */
  getOrder(orderId: string, signal?: AbortSignal) {
    return apiFetch<OrderView>(`${BOOKING}/orders/${encodeURIComponent(orderId)}`, { signal });
  },

  getOrderCheckout(orderId: string, signal?: AbortSignal) {
    return apiFetch<OrderReceiptView>(`${BOOKING}/orders/${encodeURIComponent(orderId)}/checkout`, { signal, cache: 'no-store' });
  },

  getTransferInstructions(orderId: string, signal?: AbortSignal) {
    return apiFetch<OrderTransferInstructions>(`${BOOKING}/orders/${encodeURIComponent(orderId)}/transfer-instructions`, { signal, cache: 'no-store' });
  },

  getOrderReceipt(orderId: string, signal?: AbortSignal) {
    return apiFetch<OrderReceiptView>(`${BOOKING}/orders/${encodeURIComponent(orderId)}/receipt`, { signal, cache: 'no-store' });
  },

  listOrders(page = 1, pageSize = 100, signal?: AbortSignal) {
    return apiFetch<OrderPage>(`${BOOKING}/orders?page=${page}&pageSize=${pageSize}`, { signal });
  },

  /** Hold chưa thành đơn và đơn chờ thanh toán của buyer, kèm lượt vừa hết hạn trong 24 giờ. */
  listPendingCheckouts(signal?: AbortSignal) {
    return apiFetch<PendingCheckoutList>(`${BOOKING}/pending-checkouts`, { signal, cache: 'no-store' });
  },
};

export const paymentApi = {
  getOrderConfirmation(orderId: string, signal?: AbortSignal) {
    return apiFetch<{ paymentProvider: string | null }>(`/api/payments/orders/${encodeURIComponent(orderId)}/confirmation`, { signal, cache: 'no-store' });
  },
  /** VNPay. 409 `{ error: 'order_not_payable' | 'payment_attempt_active' }`. */
  createVnpayAttempt(orderId: string, idempotencyKey: string) {
    return json<VnpayAttemptResult>('POST', '/api/payments/attempts', { orderId }, idempotencyKey);
  },

  /**
   * PayPal. 201 và 200 cùng shape `PaypalAttemptResult`. 409 `{ error, retryWithNewIdempotencyKey? }`;
   * 502 khi không lấy được approval URL (tiền chưa đổi, không cần bịa URL).
   */
  createPaypalAttempt(orderId: string, idempotencyKey: string) {
    return json<PaypalAttemptResult>('POST', '/api/payments/paypal/attempts', { orderId }, idempotencyKey);
  },

  /**
   * `orderToken` là `ProviderReference` của attempt — mà PayPal gửi về trên
   * `return_url` dưới tên query `token`. Không phải orderId của hệ thống.
   */
  capturePaypal(orderToken: string) {
    return json<PaypalCaptureResult>('POST', '/api/payments/paypal/capture', { orderToken });
  },
};
