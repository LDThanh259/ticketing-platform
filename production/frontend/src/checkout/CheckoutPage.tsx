import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  blockingPaymentProvider,
  bookingApi,
  bookingErrorCode,
  paymentApi,
  paymentErrorCode,
  priceChangedAmount,
  retryWithNewKey,
  unsupportedPaymentCurrency,
  type HoldView,
  type FeeQuote,
  type OrderView,
  type OrderReceiptView,
} from '../shared/bookingApi';
import { ApiError } from '../shared/apiTypes';
import { catalogApi, type PublicTicketTypeDto } from '../shared/catalogApi';
import { inventoryApi } from '../shared/inventoryApi';
import { ticketApi, type TicketQr, type TicketView } from '../shared/ticketApi';
import { LoadingState } from '../components/ui/LoadingState';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { formatDateOnly, formatTimeOnly, mediaUrl } from '../catalog/catalogUtils';
import { formatMinor, resolveCurrency, toMinor, type SupportedCurrency } from '../shared/money';
import { QRCodeCanvas } from 'qrcode.react';
import {
  CHECKOUT_TERMS_VERSION,
  IdempotencyKey,
  ORDER_STATUS_LABEL,
  formatRemaining,
  holdRemainingMs,
  isAwaitingVerification,
  orderFingerprint,
  priceSelection,
  validateBuyer,
  type BuyerErrors,
  type PricedSelection,
} from './checkoutFlow';
import { checkoutStorage } from './checkoutStorage';
import { redirectToProvider } from './redirect';
import {
  ArrowRight,
  Building2,
  CalendarDays,
  CalendarPlus,
  Check,
  ChevronDown,
  ChevronLeft,
  CircleAlert,
  Clock3,
  CreditCard,
  Download,
  Info,
  LockKeyhole,
  Loader2,
  Mail,
  MapPin,
  Phone,
  QrCode,
  RefreshCw,
  ShieldCheck,
  UserRound,
} from 'lucide-react';

type LoadState =
  | { phase: 'loading' }
  | { phase: 'unavailable'; message: string; retryable?: boolean }
  | { phase: 'ready' };

type CheckoutEventContext = {
  title: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
  imageUrl?: string;
};

type CheckoutTicketLine = { ticketTypeId: string; name: string; quantity: number; unitPriceMinor: number; seats: string[] };
type PayPalReturnState = { cancelled: boolean; captureStatus?: string; captureError?: string };

export function CheckoutPage() {
  const { holdId = '' } = useParams<{ holdId: string }>();
  const location = useLocation();
  const navigate = useNavigate();
  const confirm = useConfirm();
  const checkoutQuery = new URLSearchParams(location.search);
  const routePayPalReturn = (location.state as { paypalReturn?: PayPalReturnState } | null)?.paypalReturn
    ?? (checkoutQuery.get('step') === '4' && checkoutQuery.get('provider') === 'paypal'
      ? checkoutStorage.paypalReturn(holdId) ?? { cancelled: false }
      : null);
  const [load, setLoad] = useState<LoadState>({ phase: 'loading' });
  const [order, setOrder] = useState<OrderView | null>(null);
  const [notice, setNotice] = useState('');
  const [paypalReturn, setPaypalReturn] = useState<PayPalReturnState | null>(() => routePayPalReturn);
  const [showInformationStep, setShowInformationStep] = useState(false);
  const [pollingPaymentStatus, setPollingPaymentStatus] = useState(false);
  const [refreshingPaymentStatus, setRefreshingPaymentStatus] = useState(false);
  const [formError, setFormError] = useState('');
  const [pendingPrice, setPendingPrice] = useState<{
    buyerTotalMinor: number;
    ticketSubtotalMinor: number;
    platformFeeMinor: number;
    vatOnFeeMinor: number;
    feeBearer: 'Buyer' | 'Organizer';
    feePolicyVersion: number;
    currency: SupportedCurrency;
  } | null>(null);
  const [feeQuote, setFeeQuote] = useState<FeeQuote | null>(null);
  const [feeQuoteError, setFeeQuoteError] = useState('');
  const [feeQuoteLoading, setFeeQuoteLoading] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [payingWith, setPayingWith] = useState<'vnpay' | 'paypal' | null>(null);
  const [paymentMethod, setPaymentMethod] = useState<'vnpay' | 'paypal' | 'organizer'>('vnpay');
  const [buyer, setBuyer] = useState({ fullName: '', email: '', phone: '' });
  const [termsAccepted, setTermsAccepted] = useState(false);
  const [errors, setErrors] = useState<BuyerErrors>({});
  const [remainingMs, setRemainingMs] = useState(0);
  const [cancelling, setCancelling] = useState(false);
  const [loadedAt, setLoadedAt] = useState(0);
  // Tăng để chạy lại effect tải phiên (nút "Thử lại" khi lỗi tạm thời).
  const [reload, setReload] = useState(0);
  const [pricing, setPricing] = useState<'loading' | 'ready' | 'unavailable'>('loading');
  const [priced, setPriced] = useState<PricedSelection | null>(null);
  const [eventContext, setEventContext] = useState<CheckoutEventContext | null>(null);
  const [ticketLines, setTicketLines] = useState<CheckoutTicketLine[]>([]);

  const pointer = useMemo(() => checkoutStorage.hold(), []);
  const orderKey = useRef(new IdempotencyKey());
  const paymentKey = useRef<Record<'vnpay' | 'paypal', IdempotencyKey>>({
    vnpay: new IdempotencyKey(),
    paypal: new IdempotencyKey(),
  });
  const holdRef = useRef<{ expiresAt: string; serverTime: string } | null>(null);
  const paymentStatusRequestInFlight = useRef(false);
  const orderId = order?.orderId;

  useEffect(() => {
    if (!paypalReturn) return;
    if (paypalReturn.cancelled) {
      setNotice('Bạn đã hủy thanh toán tại PayPal. Hãy chọn phương thức thanh toán để tiếp tục.');
      setPaypalReturn(null);
    } else if (order) {
      if (isAwaitingVerification(order.status)) {
        setNotice(paypalReturn.captureError ?? 'Đang xác minh giao dịch PayPal với máy chủ.');
        setPollingPaymentStatus(true);
      }
    } else {
      return;
    }
    // Keep the current history entry. Replacing this same URL changes location.key,
    // which remounts RouteErrorBoundary; PayPal state then restores from sessionStorage
    // and would cause restoreOrder to run again in a loop.
  }, [order, paypalReturn]);

  useEffect(() => {
    if (!pollingPaymentStatus || !orderId) return;

    const controller = new AbortController();
    const startedAt = Date.now();
    let timer: number | undefined;
    const poll = async () => {
      if (controller.signal.aborted || Date.now() - startedAt >= 120_000) return;
      if (paymentStatusRequestInFlight.current) {
        timer = window.setTimeout(() => void poll(), 8_000);
        return;
      }

      let delay = 8_000;
      paymentStatusRequestInFlight.current = true;
      try {
        const latest = await bookingApi.getOrder(orderId, controller.signal);
        if (controller.signal.aborted) return;
        setOrder(latest);
        if (!isAwaitingVerification(latest.status)) {
          setPollingPaymentStatus(false);
          setNotice(latest.status === 'Paid'
            ? 'Thanh toán đã được xác nhận.'
            : latest.status === 'LateSuccessRefundPending'
              ? 'Thanh toán đến muộn; hệ thống đang xử lý hoàn tiền.'
              : `Trạng thái đơn đã cập nhật: ${latest.status}.`);
          return;
        }
      } catch (error) {
        if (controller.signal.aborted) return;
        if (error instanceof ApiError && error.status === 429) {
          delay = Math.max(delay, (error.retryAfterSeconds ?? 8) * 1000);
        }
      } finally {
        paymentStatusRequestInFlight.current = false;
      }

      if (!controller.signal.aborted && Date.now() - startedAt < 120_000) {
        timer = window.setTimeout(() => void poll(), delay);
      }
    };

    timer = window.setTimeout(() => void poll(), 8_000);
    return () => {
      controller.abort();
      if (timer !== undefined) window.clearTimeout(timer);
    };
  }, [orderId, pollingPaymentStatus]);

  useEffect(() => {
    if (!pointer) return;
    const abort = new AbortController();
    catalogApi.getPublicEvent(pointer.eventId, abort.signal).then(async (event) => {
      const show = event.shows.find((candidate) => candidate.id === pointer.showId);
      let locationName = event.mode === 1 ? 'Sự kiện trực tuyến' : 'Địa điểm đang cập nhật';
      let locationAddress = '';
      if (event.venueId) {
        try {
          const venue = event.venueSnapshot ?? await catalogApi.getVenue(event.venueId, abort.signal);
          locationName = venue.name;
          locationAddress = [venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean).join(', ');
        } catch { /* Event and show details remain useful if venue lookup is unavailable. */ }
      }
      if (!abort.signal.aborted && show) setEventContext({
        title: event.title,
        showTime: `${formatDateOnly(show.startAt)} · ${formatTimeOnly(show.startAt)} – ${formatTimeOnly(show.endAt)}`,
        locationName,
        locationAddress,
        imageUrl: mediaUrl(event.bannerMediaId || event.bannerMobileMediaId),
      });
    }).catch(() => { /* The payment flow remains usable if event metadata is unavailable. */ });
    return () => abort.abort();
  }, [pointer]);

  // Định giá lại lựa chọn từ đúng nguồn server dùng: inventory → ticket type → giá Catalog.
  // Không đọc được (mất sessionStorage, sự kiện không còn công khai…) thì báo thay vì đoán.
  const priceFromCatalog = useCallback(async (
    target: { showId: string; eventId: string },
    items: { inventoryUnitId: string | null; bucketId: string | null; quantity: number }[],
    signal: AbortSignal,
  ) => {
    try {
      const [availability, event] = await Promise.all([
        inventoryApi.getAvailability(target.showId, signal),
        catalogApi.getPublicEvent(target.eventId, signal),
      ]);
      const ticketTypes: PublicTicketTypeDto[] =
        event.shows.find((show) => show.id === target.showId)?.ticketTypes ?? [];
      const groups = new Map<string, CheckoutTicketLine>();
      for (const item of items) {
        const seat = item.inventoryUnitId ? availability.seats.find((candidate) => candidate.id === item.inventoryUnitId) : undefined;
        const bucket = item.bucketId ? availability.buckets.find((candidate) => candidate.id === item.bucketId) : undefined;
        const ticketTypeId = seat?.ticketTypeId ?? bucket?.ticketTypeId;
        const ticket = ticketTypes.find((candidate) => candidate.id === ticketTypeId);
        if (!ticketTypeId || !ticket) continue;
        const row = groups.get(ticketTypeId) ?? { ticketTypeId, name: ticket.name, quantity: 0, unitPriceMinor: toMinor(ticket.price, event.currency), seats: [] };
        row.quantity += item.quantity;
        if (seat) row.seats.push(`${seat.rowLabel}${seat.seatNumber}`);
        groups.set(ticketTypeId, row);
      }
      setTicketLines([...groups.values()]);
      setPriced(
        priceSelection(items, availability, ticketTypes, (unitId) => {
          const seat = availability.seats.find((candidate) => candidate.id === unitId);
          return seat ? `${seat.rowLabel}${seat.seatNumber}` : unitId;
        }, event.currency),
      );
      setPricing('ready');
    } catch {
      if (!signal.aborted) {
        setPriced(null);
        setPricing('unavailable');
        setNotice('Không tải được giá vé. Vui lòng quay lại sự kiện và chọn lại.');
      }
    }
  }, []);

  /**
   * Nhánh chưa tạo order: kiểm tra hold rồi định giá lựa chọn.
   * Tách riêng để nhánh khôi phục đơn có thể quay lại đây khi con trỏ đơn không dùng được.
   */
  const continueWithHold = useCallback((hold: HoldView, signal: AbortSignal) => {
    if (hold.effectiveStatus !== 'Active') {
      setLoad({
        phase: 'unavailable',
        message:
          hold.effectiveStatus === 'Expired'
            ? 'Thời gian giữ vé đã hết. Ghế đã được mở bán lại — vui lòng chọn lại.'
            : 'Phiên giữ chỗ không còn hiệu lực. Vui lòng chọn vé lại.',
      });
      return;
    }
    if (pointer && pointer.holdId !== hold.id) {
      setLoad({ phase: 'unavailable', message: 'Vui lòng chọn vé lại từ trang sự kiện để tiếp tục.' });
      return;
    }
    setLoad({ phase: 'ready' });
    setFeeQuote(null);
    setFeeQuoteError('');
    setFeeQuoteLoading(true);
    void bookingApi.getFeeQuote(hold.id, signal)
      .then((value) => { if (!signal.aborted) setFeeQuote(value); })
      .catch(() => {
        if (!signal.aborted) setFeeQuoteError('Chưa tải được thông tin phí. Vui lòng thử lại.');
      })
      .finally(() => { if (!signal.aborted) setFeeQuoteLoading(false); });
    if (pointer) {
      void priceFromCatalog(pointer, hold.items, signal);
    } else {
      setPriced(null);
      setPricing('unavailable');
      setNotice('Không tìm thấy giá vé cho lựa chọn này. Vui lòng quay lại sự kiện và chọn vé để xem tổng tiền.');
    }
  }, [pointer, priceFromCatalog]);

  /**
   * Khôi phục đơn đã tạo của chính phiên này.
   *
   * Backend KHÔNG chuyển hold sang `Converted` lúc tạo order (`CreateOrderHandler` cố ý
   * để `PaymentSettlementService` sở hữu transition đó) và chặn order thứ hai bằng
   * `ORDER_ALREADY_CREATED`. Nên nếu chỉ nhìn trạng thái hold thì reload trang sẽ bắt
   * buyer điền form và tạo đơn lần hai (bị từ chối), hoặc báo "không thể tiếp tục" khi
   * hold đã Converted sau khi thanh toán. Đọc `GET /orders/{id}` trước, đơn là nguồn
   * sự thật và đã mang sẵn amount/status để hiển thị.
   *
   * Con trỏ hỏng (404) thì bỏ đi và rơi về luồng hold bình thường. Lỗi tạm thời thì
   * GIỮ con trỏ và cho buyer thử lại — xem `restoreMessage`.
   */
  const restoreOrder = useCallback((orderId: string, hold: HoldView | null, signal: AbortSignal) => {
    return bookingApi
      .getOrder(orderId, signal)
      .then((value) => {
        if (signal.aborted) return;
        // Đồng bộ lại con trỏ: `order.holdId` do server trả là nguồn chuẩn.
        checkoutStorage.rememberOrder({ orderId: value.orderId, holdId: value.holdId });
        setOrder(value);
        setPendingPrice(null);
        setLoad({ phase: 'ready' });
      })
      .catch((error: unknown) => {
        if (signal.aborted) return;
        // CHỈ 404 mới là "đơn không tồn tại / không thuộc bạn" ⇒ mới xoá con trỏ.
        // Lỗi tạm thời (mạng `status 0`, 401, 5xx) giữ mã đơn: nếu xoá rồi rơi về form
        // buyer thì họ sẽ tạo đơn thứ hai và bị backend từ chối ORDER_ALREADY_CREATED.
        if (error instanceof ApiError && error.status === 404) {
          checkoutStorage.forgetOrder();
          if (hold) {
            continueWithHold(hold, signal);
          } else {
            setLoad({ phase: 'unavailable', message: 'Không tìm thấy đơn hàng PayPal vừa thanh toán. Vui lòng tải lại trạng thái hoặc liên hệ hỗ trợ.' });
          }
          return;
        }
        setLoad({ phase: 'unavailable', message: restoreMessage(error), retryable: true });
      });
  }, [continueWithHold]);

  // Hold là nguồn sự thật cho việc còn hạn hay không; client chỉ đếm ngược từ nó.
  useEffect(() => {
    if (!holdId) {
      setLoad({ phase: 'unavailable', message: 'Thiếu mã giữ chỗ. Vui lòng chọn vé lại từ trang sự kiện.' });
      return;
    }
    const abort = new AbortController();
    setLoad({ phase: 'loading' });
    const stored = checkoutStorage.order();
    // PayPal có thể quay về sau khi hold đã được chuyển trạng thái hoặc hết hạn.
    // Ở màn xác minh, mã đơn mới là thứ cần tải; không chặn bởi GET /holds/{id}.
    if (paypalReturn && !paypalReturn.cancelled && stored?.holdId === holdId) {
      void restoreOrder(stored.orderId, null, abort.signal);
      return () => abort.abort();
    }
    bookingApi
      .getHold(holdId, abort.signal)
      .then((hold) => {
        if (abort.signal.aborted) return;
        holdRef.current = { expiresAt: hold.expiresAt, serverTime: hold.serverTime };
        setLoadedAt(Date.now());
        setRemainingMs(holdRemainingMs(hold.expiresAt, hold.serverTime, Date.now(), Date.now()));

        // Ưu tiên đơn đã tạo: bỏ qua cả nhánh hold hết hạn lẫn form buyer.
        if (stored && stored.holdId === holdId) {
          void restoreOrder(stored.orderId, hold, abort.signal);
          return;
        }
        continueWithHold(hold, abort.signal);
      })
      .catch((error: unknown) => {
        if (abort.signal.aborted) return;
        setLoad({ phase: 'unavailable', message: holdLoadMessage(error) });
      });
    return () => abort.abort();

  }, [holdId, reload, pointer, continueWithHold, restoreOrder, paypalReturn]);

  // Đếm ngược theo đồng hồ server. Không có đường nào gia hạn TTL ở client.
  useEffect(() => {
    if (load.phase !== 'ready') return;
    const timer = window.setInterval(() => {
      const hold = holdRef.current;
      if (!hold) return;
      setRemainingMs(holdRemainingMs(hold.expiresAt, hold.serverTime, loadedAt, Date.now()));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [load.phase, loadedAt]);

  const acceptedTotal = pendingPrice?.buyerTotalMinor ?? feeQuote?.buyerTotalMinor ?? 0;
  // Nút "Tạo đơn" hiển thị `acceptedTotal` (minor unit) nên phải biết currency của nó:
  // khi vừa bị PRICE_CHANGED thì lấy currency server trả kèm, ngược lại lấy của sự kiện.
  const acceptedCurrency = pendingPrice?.currency ?? feeQuote?.currency ?? priced?.currency;
  const acceptedFeePolicyVersion = pendingPrice?.feePolicyVersion ?? feeQuote?.feePolicyVersion;
  const shownQuote = pendingPrice ?? feeQuote;
  const expired = load.phase === 'ready' && remainingMs <= 0;
  const buyerCanContinue = Boolean(order) || Object.keys(validateBuyer(buyer, termsAccepted)).length === 0;
  const countdownTone = expired
    ? 'bg-red-500/20 text-red-300'
    : remainingMs <= 60_000
      ? 'bg-red-500/20 text-red-300'
      : remainingMs <= 180_000
        ? 'bg-amber-500/20 text-amber-300'
        : 'bg-accent-soft text-accent';

  const submitOrder = useCallback(
    async () => {
      if (submitting) return;
      const validation = validateBuyer(buyer, termsAccepted);
      setErrors(validation);
      if (Object.keys(validation).length > 0) return;
      if (!shownQuote || acceptedFeePolicyVersion === undefined || !acceptedCurrency) {
        setFormError(feeQuoteError || 'Chưa xác định được tổng phải trả. Vui lòng thử tải lại phiên giữ chỗ.');
        return;
      }
      if (remainingMs <= 0) {
        setFormError('Phiên giữ chỗ đã hết hạn. Vui lòng chọn vé lại.');
        return;
      }

      const request = {
        holdId,
        buyer: {
          fullName: buyer.fullName.trim(),
          email: buyer.email.trim(),
          phone: buyer.phone.trim(),
        },
        termsAccepted,
        termsVersion: CHECKOUT_TERMS_VERSION,
        acceptedTotal,
        // Chỉ để server so sánh với giá của mình; KHÔNG phải nơi lấy tiền — số tiền và
        // currency ghi vào order luôn do server quyết định từ Catalog.
        acceptedCurrency,
        acceptedFeePolicyVersion,
      };
      // Payload đổi (giá mới) => fingerprint đổi => key mới, tránh IDEMPOTENCY_KEY_REUSED.
      const key = orderKey.current.forRequest(orderFingerprint(request));
      setSubmitting(true);
      setFormError('');
      setNotice('');
      try {
        const created = await bookingApi.createOrder(request, key);
        setPendingPrice(null);
        setFeeQuote({
          ticketSubtotalMinor: created.ticketSubtotalMinor,
          platformFeeMinor: created.platformFeeMinor,
          vatOnFeeMinor: created.vatOnFeeMinor,
          buyerTotalMinor: created.buyerTotalMinor,
          currency: created.currency,
          feeBearer: created.feeBearer ?? 'Organizer',
          feePolicyId: created.feePolicyId,
          feePolicyVersion: created.feePolicyVersion,
        });
        setOrder(created);
        checkoutStorage.rememberOrder({ orderId: created.orderId, holdId });
      } catch (error: unknown) {
        const changed = priceChangedAmount(error);
        if (changed) {
          // Server gửi kèm currency; chuẩn hoá về mã hợp lệ để formatter dùng đúng
          // quy tắc thập phân thay vì tin bừa chuỗi lạ.
          if (changed.buyerTotalMinor === undefined || changed.ticketSubtotalMinor === undefined
            || changed.platformFeeMinor === undefined || changed.vatOnFeeMinor === undefined
            || changed.feeBearer === undefined || changed.feePolicyVersion === undefined) {
            setFormError('Giá hoặc chính sách phí đã thay đổi. Vui lòng tải lại báo giá trước khi xác nhận.');
            return;
          }
          setPendingPrice({
            buyerTotalMinor: changed.buyerTotalMinor,
            ticketSubtotalMinor: changed.ticketSubtotalMinor,
            platformFeeMinor: changed.platformFeeMinor,
            vatOnFeeMinor: changed.vatOnFeeMinor,
            feeBearer: changed.feeBearer,
            feePolicyVersion: changed.feePolicyVersion,
            currency: resolveCurrency(changed.currency),
          });
          setFormError('');
          return;
        }
        setFormError(orderErrorMessage(error));
      } finally {
        setSubmitting(false);
      }
    },

    [acceptedCurrency, acceptedFeePolicyVersion, acceptedTotal, buyer, feeQuoteError, holdId, remainingMs, shownQuote, submitting, termsAccepted],
  );

  const startPayment = useCallback(
    async (provider: 'vnpay' | 'paypal') => {
      if (payingWith || !order) return;
      setPayingWith(provider);
      setNotice('');
      const key = paymentKey.current[provider].forRequest(`${provider}|${order.orderId}`);
      try {
        if (provider === 'vnpay') {
          const attempt = await paymentApi.createVnpayAttempt(order.orderId, key);
          redirectToProvider(attempt.redirectUrl);
          return;
        }
        const attempt = await paymentApi.createPaypalAttempt(order.orderId, key);
        if (attempt.redirectUrl) {
          // Replay cùng key, hoặc attempt Pending sẵn có khi quay lại checkout với key mới:
          // server trả lại ĐÚNG approval URL đã lưu của attempt đó. Tiếp tục với nó.
          redirectToProvider(attempt.redirectUrl);
          return;
        }
        // Attempt không còn dùng được (hết hạn / đã trả / đã hoàn tiền) → URL cũ không còn
        // hiệu lực. Không được bịa URL; đưa buyer về bước đọc trạng thái đơn.
        setNotice(
          `Yêu cầu thanh toán PayPal cho đơn này đang ở trạng thái "${attempt.status}" nên không thể mở lại đường dẫn phê duyệt. Vui lòng kiểm tra trạng thái đơn.`,
        );
      } catch (error: unknown) {
        // checkout_creation_failed giữ nguyên key sẽ fail mãi — phải xoá key để lần bấm
        // sau sinh key mới, đúng như server yêu cầu.
        if (retryWithNewKey(error)) paymentKey.current[provider].reset();
        if (paymentErrorCode(error) === 'payment_pending_reconciliation')
          setPollingPaymentStatus(true);
        setNotice(paymentErrorMessage(error));
      } finally {
        setPayingWith(null);
      }
    },
    [order, payingWith],
  );

  const cancelHold = useCallback(async () => {
    if (cancelling) return;
    setCancelling(true);
    try {
      await bookingApi.cancelHold(holdId);
      checkoutStorage.forgetHold();
      navigate(pointer ? `/event/${pointer.eventId}` : '/catalog', { replace: true });
    } catch (error: unknown) {
      setNotice(cancelMessage(error));
      setCancelling(false);
    }
  }, [cancelling, holdId, navigate, pointer]);

  const cancelOrder = useCallback(async () => {
    if (!order || order.status !== 'PendingPayment' || cancelling) return;
    setCancelling(true);
    setNotice('');
    try {
      await bookingApi.cancelOrder(order.orderId);
      checkoutStorage.forgetOrder();
      checkoutStorage.forgetHold();
      navigate(pointer ? `/event/${pointer.eventId}/booking` : '/catalog', {
        replace: true,
        state: pointer ? { showId: pointer.showId } : undefined,
      });
    } catch (error: unknown) {
      setNotice(cancelOrderMessage(error));
      try {
        const latest = await bookingApi.getOrder(order.orderId);
        setOrder(latest);
      } catch { /* Keep the current order visible; buyer can retry the idempotent cancellation. */ }
    } finally {
      setCancelling(false);
    }
  }, [cancelling, navigate, order, pointer]);

  const requestCancelHold = async () => {
    if (cancelling) return;
    if (await confirm({
      title: 'Hủy lượt giữ vé?',
      description: 'Lượt giữ vé sẽ kết thúc và ghế được mở bán lại cho người khác.',
      confirmLabel: 'Hủy lượt giữ vé',
      tone: 'danger',
    })) await cancelHold();
  };

  const requestCancelOrder = async () => {
    if (!order || order.status !== 'PendingPayment' || cancelling) return;
    if (await confirm({
      title: 'Hủy đơn hàng?',
      description: 'Các vé trong đơn sẽ được mở bán lại. Nếu bạn đã thanh toán tại cổng, giao dịch vẫn cần được xác minh; hủy đơn không đồng nghĩa với xác nhận hoàn tiền.',
      confirmLabel: 'Hủy đơn hàng',
      tone: 'danger',
    })) await cancelOrder();
  };

  const refreshPaymentStatus = async () => {
    if (!orderId || refreshingPaymentStatus || paymentStatusRequestInFlight.current) return;
    paymentStatusRequestInFlight.current = true;
    setRefreshingPaymentStatus(true);
    try {
      const latest = await bookingApi.getOrder(orderId);
      setOrder(latest);
      setPollingPaymentStatus(isAwaitingVerification(latest.status));
      setNotice(latest.status === 'Paid' ? 'Thanh toán đã được xác nhận.' : `Trạng thái đơn: ${ORDER_STATUS_LABEL[latest.status] || latest.status}.`);
    } catch (error) {
      if (error instanceof ApiError && error.status === 429) {
        const seconds = error.retryAfterSeconds ?? 15;
        setNotice(`Máy chủ đang giới hạn yêu cầu. Vui lòng chờ ${seconds} giây rồi thử lại.`);
      } else {
        setNotice('Chưa tải được trạng thái đơn. Vui lòng thử lại.');
        setPollingPaymentStatus(true);
      }
    } finally {
      paymentStatusRequestInFlight.current = false;
      setRefreshingPaymentStatus(false);
    }
  };

  if (load.phase === 'loading') return <main className="page"><LoadingState label="Đang tải phiên giữ chỗ..." /></main>;

  if (load.phase === 'unavailable') {
    return (
      <main className="page">
        <section className="mx-auto max-w-2xl rounded-2xl border border-border bg-surface p-6 text-center">
          <h1 className="text-lg font-bold text-ink">
            {load.retryable ? 'Tạm thời chưa tải được đơn hàng' : 'Không thể tiếp tục thanh toán'}
          </h1>
          <p className="mt-2 text-sm text-muted">{load.message}</p>
          <div className="mt-4 flex flex-wrap justify-center gap-3">
            {load.retryable && (
              <button
                type="button"
                onClick={() => setReload((value) => value + 1)}
                className="rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black"
              >
                Thử lại
              </button>
            )}
            <Link to="/catalog" className="rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink">Danh sách sự kiện</Link>
            {pointer && <Link to={`/event/${pointer.eventId}`} className="rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black">Chọn vé lại</Link>}
          </div>
        </section>
      </main>
    );
  }

  if (order && !paypalReturn && (order.status === 'Expired' || (order.status === 'PendingPayment' && remainingMs <= 0))) {
    const eventHref = pointer ? `/event/${pointer.eventId}` : '/catalog';
    const bookingHref = pointer ? `/event/${pointer.eventId}/booking` : '/catalog';

    return (
      <main className="min-h-screen bg-bg px-4 py-8 text-ink sm:px-6 sm:py-10">
        <div className="mx-auto max-w-[720px]">
          <header className="flex items-center justify-between gap-4">
            <Link to={eventHref} className="inline-flex min-h-11 items-center gap-2 text-sm font-semibold text-muted transition-colors hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent">
              <ChevronLeft className="h-4 w-4" aria-hidden="true" />
              Về trang sự kiện
            </Link>
            <span className="inline-flex shrink-0 items-center gap-2 rounded-full bg-red-400/10 px-3 py-1.5 text-xs font-bold text-red-300 sm:text-sm">
              <span className="h-2 w-2 rounded-full bg-red-300" aria-hidden="true" />
              Đơn đã hết hạn
            </span>
          </header>

          <section aria-labelledby="expired-order-title" className="mt-5 rounded-3xl border border-border bg-surface px-5 py-8 sm:px-8 sm:py-10">
            <div className="mx-auto flex h-[72px] w-[72px] items-center justify-center rounded-2xl bg-red-400/10 text-red-300">
              <Clock3 className="h-8 w-8" aria-hidden="true" />
            </div>
            <h1 id="expired-order-title" className="mt-6 text-center text-2xl font-extrabold tracking-tight text-ink sm:text-[28px]">
              Đơn hàng đã hết hạn giữ chỗ
            </h1>
            <p className="mx-auto mt-3 max-w-[470px] text-center text-sm leading-6 text-muted sm:text-base">
              Đơn hàng không còn hiệu lực. Vé được giữ trong 15 phút, hết giờ ghế đã được mở bán lại. Vui lòng quay lại chọn vé để bắt đầu lượt thanh toán mới.
            </p>

            <div className="mt-7 rounded-2xl border border-border bg-bg p-4 sm:p-5">
              <h2 className="text-xs font-bold uppercase tracking-wider text-muted">Đơn hàng đã tạo</h2>
              <dl className="mt-3 divide-y divide-border text-sm">
                <div className="flex items-start justify-between gap-4 py-3 first:pt-0">
                  <dt className="shrink-0 text-muted">Mã đơn</dt>
                  <dd className="break-all text-right font-medium text-ink">{order.orderId}</dd>
                </div>
                <div className="flex items-start justify-between gap-4 py-3">
                  <dt className="shrink-0 text-muted">Sự kiện</dt>
                  <dd className="text-right font-semibold text-ink">{order.eventName || eventContext?.title || 'Sự kiện'}</dd>
                </div>
                <div className="flex items-start justify-between gap-4 py-3">
                  <dt className="shrink-0 text-muted">Vé</dt>
                  <dd className="space-y-1 text-right font-medium text-ink">
                    {order.items.map((item) => (
                      <div key={item.ticketTypeId}>
                        <span>{item.ticketTypeName || 'Vé'} × {item.quantity}</span>
                        <span className="ml-2 whitespace-nowrap tabular-nums text-muted">{formatMinor(item.quantity * item.unitPriceMinor, order.currency)}</span>
                      </div>
                    ))}
                  </dd>
                </div>
                <div className="flex items-center justify-between gap-4 py-3">
                  <dt className="text-muted">Số tiền</dt>
                  <dd className="font-bold tabular-nums text-ink">{formatMinor(order.buyerTotalMinor, order.currency)}</dd>
                </div>
                <div className="flex items-center justify-between gap-4 pb-0 pt-3">
                  <dt className="text-muted">Trạng thái</dt>
                  <dd><span className="rounded-full bg-red-400/10 px-3 py-1 text-xs font-bold text-red-300">Đã hết hạn</span></dd>
                </div>
              </dl>
            </div>

            <div className="mt-6 grid gap-3">
              <Link
                to={bookingHref}
                state={pointer ? { showId: pointer.showId } : undefined}
                className="inline-flex min-h-14 items-center justify-center gap-2 rounded-xl bg-accent px-5 text-base font-bold text-black transition-[filter] hover:brightness-110 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
              >
                Chọn lại vé <ArrowRight className="h-5 w-5" aria-hidden="true" />
              </Link>
              <Link
                to={eventHref}
                className="inline-flex min-h-12 items-center justify-center rounded-xl border border-border px-5 text-sm font-bold text-ink transition-colors hover:bg-surface-elevated focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
              >
                Về trang sự kiện
              </Link>
            </div>

            <p className="mt-6 flex items-start gap-3 rounded-xl bg-bg px-4 py-3 text-sm leading-5 text-muted">
              <Info className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
              <span>Nếu bạn đã trả tiền mặt hoặc chuyển khoản cho ban tổ chức, hãy liên hệ ban tổ chức kèm mã đơn ở trên để được xác nhận và hỗ trợ.</span>
            </p>
          </section>
        </div>
      </main>
    );
  }

  const eventHref = pointer ? `/event/${pointer.eventId}` : '/catalog';
  const eventTitle = order?.eventName || eventContext?.title || 'Sự kiện';
  const eventEndTime = eventContext?.showTime.split('–')[1]?.trim();
  const showTime = order?.showStartAt
    ? `${formatDateOnly(order.showStartAt)} · ${formatTimeOnly(order.showStartAt)}${eventEndTime ? ` – ${eventEndTime}` : ''}`
    : eventContext?.showTime || '';
  const locationName = order?.venueName || eventContext?.locationName || 'Địa điểm đang cập nhật';
  const locationAddress = eventContext?.locationAddress || '';
  const summaryCurrency = order?.currency || shownQuote?.currency || priced?.currency;
  const summaryTotal = order?.buyerTotalMinor ?? shownQuote?.buyerTotalMinor ?? acceptedTotal;
  const summaryLines = order
    ? order.items.map((item) => ({
      ticketTypeId: item.ticketTypeId,
      name: item.ticketTypeName || 'Vé',
      quantity: item.quantity,
      unitPriceMinor: item.unitPriceMinor,
      seats: ticketLines.find((line) => line.ticketTypeId === item.ticketTypeId)?.seats ?? [],
    }))
    : ticketLines;
  const canPay = Boolean(order && isAwaitingVerification(order.status) && !expired);
  const isPaypalVerification = Boolean(order && paypalReturn && !paypalReturn.cancelled);
  const paypalAwaiting = order ? isAwaitingVerification(order.status) : false;
  const paypalPaid = order?.status === 'Paid';
  const paypalStatusLabel = order
    ? paypalAwaiting ? 'Chờ xác nhận' : ORDER_STATUS_LABEL[order.status] || order.status
    : 'Đang xử lý';

  return (
    <main className="min-h-screen bg-[#090b0d] px-4 py-6 text-ink sm:px-6 sm:py-8">
      <div className="mx-auto max-w-[1120px]">
        <header className="flex min-h-8 items-center justify-between gap-4">
          {isPaypalVerification ? (
            <span className="inline-flex min-h-11 items-center gap-2 text-sm font-extrabold uppercase tracking-wider text-accent">
              <CreditCard className="h-4 w-4" aria-hidden="true" /> PayPal
            </span>
          ) : order && buyer.fullName ? (
            <button type="button" onClick={() => setShowInformationStep(true)} className="inline-flex min-h-11 items-center gap-2 text-sm font-semibold text-muted transition-colors hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent">
              <ChevronLeft className="h-4 w-4" aria-hidden="true" />
              Quay lại thông tin nhận vé
            </button>
          ) : (
            <Link
              to={eventHref}
              state={pointer ? { showId: pointer.showId } : undefined}
              className="inline-flex min-h-11 items-center gap-2 text-sm font-semibold text-muted transition-colors hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
            >
              <ChevronLeft className="h-4 w-4" aria-hidden="true" />
              Quay lại chọn vé
            </Link>
          )}
          {isPaypalVerification && (
            <span className={`inline-flex shrink-0 items-center gap-2 rounded-full px-3 py-1.5 text-xs font-bold sm:text-sm ${paypalPaid ? 'bg-accent/15 text-accent' : paypalAwaiting ? 'bg-amber-400/10 text-amber-300' : 'bg-red-400/10 text-red-300'}`}>
              <span className={`h-2 w-2 rounded-full ${paypalPaid ? 'bg-accent' : paypalAwaiting ? 'bg-amber-300' : 'bg-red-300'}`} aria-hidden="true" />
              {paypalStatusLabel}
            </span>
          )}
        </header>

        <CheckoutProgress activeStep={isPaypalVerification ? paypalPaid ? 5 : 4 : order && !showInformationStep ? 3 : 2} />

        <section className="mt-5 flex flex-wrap items-center justify-between gap-4 rounded-[20px] border border-border bg-surface px-5 py-4 sm:px-6">
          <div className="flex min-w-0 items-center gap-4">
            <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl ${isPaypalVerification ? paypalPaid ? 'bg-accent/15 text-accent' : paypalAwaiting ? 'bg-amber-400/10 text-amber-300' : 'bg-red-400/10 text-red-300' : 'bg-accent/15 text-accent'}`}>
              {isPaypalVerification
                ? paypalPaid
                  ? <Check className="h-5 w-5" aria-hidden="true" />
                  : paypalAwaiting
                    ? <Loader2 className="h-5 w-5 animate-spin" aria-hidden="true" />
                    : <CircleAlert className="h-5 w-5" aria-hidden="true" />
                : <Clock3 className="h-5 w-5" aria-hidden="true" />}
            </span>
            <div>
              <h1 className="text-lg font-extrabold text-ink">
                {isPaypalVerification
                  ? paypalPaid ? 'Thanh toán đã được xác nhận' : paypalAwaiting ? 'Đang xác minh thanh toán' : 'Trạng thái đơn hàng đã cập nhật'
                  : order ? 'Thanh toán đơn hàng' : 'Hoàn tất đơn hàng'}
              </h1>
              <p className="mt-0.5 text-sm text-muted">
                {isPaypalVerification
                  ? paypalPaid
                    ? 'Thanh toán đã được máy chủ xác nhận. Vé sẽ xuất hiện trong ví vé của bạn.'
                    : paypalAwaiting
                      ? 'Đã quay lại từ PayPal. Hệ thống đang chờ xác nhận từ nhà cung cấp.'
                      : `Trạng thái đơn được đọc từ máy chủ: ${paypalStatusLabel}.`
                  : 'Vé được giữ trong 15 phút. Hết giờ, ghế sẽ được mở bán lại.'}
              </p>
            </div>
          </div>
          {isPaypalVerification ? (
            <span className={`inline-flex items-center rounded-xl border px-4 py-2 text-sm font-bold ${paypalPaid ? 'border-accent/30 bg-accent/10 text-accent' : paypalAwaiting ? 'border-amber-400/30 bg-amber-400/10 text-amber-300' : 'border-red-400/30 bg-red-400/10 text-red-300'}`}>
              {paypalStatusLabel}
            </span>
          ) : (
            <>
              <div className="flex items-center gap-3 rounded-xl border border-border bg-[#0d1013] px-3 py-2">
                <span className="text-sm text-muted">Còn lại</span>
                <span role="timer" aria-live="off" className={`rounded-lg px-3 py-1 text-2xl font-extrabold leading-none tabular-nums ${countdownTone}`}>
                  {expired ? '00:00' : formatRemaining(remainingMs)}
                </span>
              </div>
              <div className="h-1 w-full overflow-hidden rounded-full bg-[#262c33]" aria-hidden="true">
                <div className={`h-full rounded-full transition-[width] duration-1000 ${expired ? 'w-0 bg-red-400' : 'bg-accent'}`} style={{ width: `${Math.max(0, Math.min(100, (remainingMs / (15 * 60 * 1000)) * 100))}%` }} />
              </div>
            </>
          )}
        </section>

        {expired && !isPaypalVerification && (
          <div role="alert" className="mt-4 rounded-xl border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
            {order
              ? 'Đơn hàng không còn hiệu lực. Vui lòng quay lại chọn vé để bắt đầu lượt thanh toán mới.'
              : 'Thời gian giữ vé đã hết. Ghế không còn được giữ — vui lòng chọn vé lại.'}
          </div>
        )}

        <div className="mt-6 grid items-start gap-5 lg:grid-cols-[minmax(0,2fr)_minmax(320px,0.96fr)] lg:gap-6">
          {isPaypalVerification && order && paypalReturn ? (
            paypalPaid ? (
              <PaidTicketReceipt
                order={order}
                eventTitle={eventTitle}
                showTime={showTime}
                locationName={locationName}
                locationAddress={locationAddress}
                ticketName={summaryLines[0]?.name}
              />
            ) : (
            <section className="rounded-[20px] border border-border bg-surface p-5 sm:p-7 lg:p-8">
              <div className={`mx-auto flex h-[72px] w-[72px] items-center justify-center rounded-2xl ${paypalPaid ? 'bg-accent/15 text-accent' : paypalAwaiting ? 'bg-amber-400/10 text-amber-300' : 'bg-red-400/10 text-red-300'}`}>
                {paypalPaid ? <Check className="h-8 w-8" aria-hidden="true" /> : paypalAwaiting ? <Loader2 className="h-8 w-8 animate-spin" aria-hidden="true" /> : <CircleAlert className="h-8 w-8" aria-hidden="true" />}
              </div>
              <h2 className="mt-5 text-center text-2xl font-extrabold tracking-tight text-ink sm:text-[28px]">
                {paypalPaid ? 'Thanh toán đã được xác nhận' : paypalAwaiting ? 'Đang xác minh thanh toán' : 'Trạng thái thanh toán đã cập nhật'}
              </h2>
              <p className="mx-auto mt-3 max-w-[470px] text-center text-sm leading-6 text-muted sm:text-base">
                {paypalPaid
                  ? 'PayPal đã được xác minh ở phía máy chủ. Bạn có thể mở ví vé để xem vé của mình.'
                  : paypalAwaiting
                    ? 'Bạn đã quay lại từ PayPal. Thanh toán chỉ được ghi nhận khi webhook PayPal đã xác minh; trình duyệt không tự đánh dấu đã thanh toán.'
                    : `Trạng thái đơn được đọc từ máy chủ: ${paypalStatusLabel}.`}
              </p>

              <div className="mt-7 rounded-2xl border border-border bg-[#0d1013] p-4 sm:p-5">
                <h3 className="text-xs font-bold uppercase tracking-wider text-muted">Thông tin đơn hàng</h3>
                <dl className="mt-3 divide-y divide-border text-sm">
                  <div className="flex items-start justify-between gap-4 py-3 first:pt-0">
                    <dt className="shrink-0 text-muted">Mã đơn</dt>
                    <dd className="break-all text-right font-medium text-ink">{order.orderId}</dd>
                  </div>
                  <div className="flex items-center justify-between gap-4 py-3">
                    <dt className="text-muted">Trạng thái</dt>
                    <dd><span className={`rounded-full px-3 py-1 text-xs font-bold ${paypalPaid ? 'bg-accent/15 text-accent' : paypalAwaiting ? 'bg-amber-400/10 text-amber-300' : 'bg-red-400/10 text-red-300'}`}>{paypalStatusLabel}</span></dd>
                  </div>
                  <div className="flex items-center justify-between gap-4 pb-0 pt-3">
                    <dt className="text-muted">Số tiền</dt>
                    <dd className="text-xl font-extrabold tabular-nums text-ink sm:text-2xl">{formatMinor(order.buyerTotalMinor, order.currency)}</dd>
                  </div>
                </dl>
              </div>

              <h3 className="mt-7 text-base font-extrabold text-ink">Tiến trình thanh toán</h3>
              <ol className="mt-3 space-y-0">
                <VerificationStep number={1} state="done" title="Đã quay lại từ PayPal" detail="Trình duyệt đã nhận kết quả chuyển hướng, chưa phải xác nhận thanh toán." />
                <VerificationStep
                  number={2}
                  state={paypalReturn.captureStatus ? 'done' : 'active'}
                  title={paypalReturn.captureStatus ? 'Đã gửi yêu cầu capture' : paypalReturn.captureError ? 'Chưa gửi được yêu cầu capture' : 'Đang kiểm tra kết quả capture'}
                  detail={paypalReturn.captureStatus ? `Kết quả yêu cầu: ${paypalReturn.captureStatus}.` : paypalReturn.captureError || 'Kết quả chuyển hướng sẽ được xác nhận từ máy chủ.'}
                />
                <VerificationStep number={3} state={paypalPaid ? 'done' : paypalAwaiting ? 'active' : 'waiting'} title="Webhook PayPal xác minh" detail={paypalPaid ? 'Máy chủ đã xác nhận thanh toán.' : 'Đang chờ nhà cung cấp xác nhận ở phía máy chủ.'} />
                <VerificationStep number={4} state={paypalPaid ? 'active' : 'waiting'} title="Phát hành vé và gửi email" detail={paypalPaid ? 'Vé sẽ xuất hiện trong ví vé và được gửi tới email.' : 'Vé điện tử được gửi sau khi thanh toán được xác minh.'} last />
              </ol>

              {paypalAwaiting && <p role="status" className="mt-6 flex items-start gap-3 rounded-xl border border-amber-400/30 bg-amber-400/10 px-4 py-3 text-sm leading-5 text-amber-200"><Info className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" /><span>{notice || paypalReturn.captureError || 'Đang xác minh thanh toán. Hệ thống chỉ ghi nhận khi nhà cung cấp xác nhận ở phía máy chủ; trạng thái được đọc lại từ máy chủ sau mỗi lần tải.'}</span></p>}
              {paypalPaid && <Link to="/account/tickets" className="mt-6 inline-flex min-h-14 w-full items-center justify-center rounded-xl bg-accent px-5 text-base font-extrabold text-black">Mở ví vé của tôi</Link>}

              <button
                type="button"
                onClick={() => void refreshPaymentStatus()}
                disabled={refreshingPaymentStatus}
                className="mt-6 inline-flex min-h-14 w-full items-center justify-center gap-3 rounded-xl bg-accent px-5 text-base font-extrabold text-black transition-[filter] hover:brightness-110 disabled:cursor-wait disabled:opacity-70"
              >
                <RefreshCw className={`h-5 w-5 ${refreshingPaymentStatus ? 'animate-spin' : ''}`} aria-hidden="true" />
                {refreshingPaymentStatus ? 'Đang tải trạng thái…' : 'Tải lại trạng thái'}
              </button>
              {paypalAwaiting && <p className="mt-3 text-center text-sm text-muted">Thường mất vài giây. Nếu quá 2 phút chưa có cập nhật, hãy tải lại trạng thái.</p>}
              <Link to="/catalog" className="mt-6 block text-center text-sm font-semibold text-muted underline underline-offset-4 transition-colors hover:text-ink">Về danh sách sự kiện</Link>

              <details className="mt-8 border-t border-border pt-5">
                <summary className="flex min-h-11 cursor-pointer list-none items-center justify-between gap-3 text-sm font-semibold text-muted focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent">
                  Thông tin kỹ thuật <ChevronDown className="h-4 w-4" aria-hidden="true" />
                </summary>
                <dl className="mt-4 space-y-3 text-xs sm:text-sm">
                  <TechnicalRow label="Kết quả capture" value={paypalReturn.captureStatus || paypalReturn.captureError || 'Đang chờ'} />
                  <TechnicalRow label="Trạng thái máy chủ" value={order.status} />
                </dl>
              </details>
            </section>
            )
          ) : !order || showInformationStep ? (
            <section className="rounded-[20px] border border-border bg-surface p-5 sm:p-7 lg:p-8">
              <div className="mb-6">
                <h2 className="text-xl font-extrabold tracking-tight text-ink">Thông tin nhận vé</h2>
                <p className="mt-1 text-sm text-muted">Vé điện tử sẽ được gửi tới email bên dưới. Vui lòng kiểm tra kỹ trước khi tiếp tục.</p>
              </div>
              {order && <p className="mb-5 rounded-xl border border-border bg-[#0d1013] px-4 py-3 text-sm text-muted">Thông tin nhận vé đã được lưu cùng đơn hàng.</p>}

              <form
                className="space-y-5"
                onSubmit={(event) => {
                  event.preventDefault();
                  if (order) setShowInformationStep(false);
                  else void submitOrder();
                }}
              >
                <Field
                  id="buyer-fullName"
                  label="Họ và tên"
                  value={buyer.fullName}
                  error={errors.fullName}
                  onChange={(value) => setBuyer((state) => ({ ...state, fullName: value }))}
                  onBlur={() => setErrors((current) => ({ ...current, fullName: validateBuyer(buyer, termsAccepted).fullName }))}
                  placeholder="Nguyễn Văn A"
                  autoComplete="name"
                  icon={<UserRound className="h-4 w-4" aria-hidden="true" />}
                  disabled={Boolean(order)}
                />
                <div className="grid gap-5 sm:grid-cols-2">
                  <Field
                    id="buyer-email"
                    label="Email nhận vé"
                    type="email"
                    value={buyer.email}
                    error={errors.email}
                    onChange={(value) => setBuyer((state) => ({ ...state, email: value }))}
                    onBlur={() => setErrors((current) => ({ ...current, email: validateBuyer(buyer, termsAccepted).email }))}
                    placeholder="ban@email.com"
                    autoComplete="email"
                    inputMode="email"
                    helper="Vé điện tử sẽ được gửi tới email này."
                    icon={<Mail className="h-4 w-4" aria-hidden="true" />}
                    disabled={Boolean(order)}
                  />
                  <Field
                    id="buyer-phone"
                    label="Số điện thoại"
                    value={buyer.phone}
                    error={errors.phone}
                    onChange={(value) => setBuyer((state) => ({ ...state, phone: value }))}
                    onBlur={() => setErrors((current) => ({ ...current, phone: validateBuyer(buyer, termsAccepted).phone }))}
                    placeholder="09xx xxx xxx"
                    autoComplete="tel"
                    inputMode="tel"
                    helper="Ban tổ chức dùng số này để liên hệ khi cần."
                    icon={<Phone className="h-4 w-4" aria-hidden="true" />}
                    disabled={Boolean(order)}
                  />
                </div>

                <label htmlFor="checkout-terms" className="flex min-h-[56px] cursor-pointer items-center gap-3 rounded-xl border border-border bg-[#0d1013] px-4 py-3 text-sm text-muted">
                  <input
                    id="checkout-terms"
                    type="checkbox"
                    required
                    disabled={Boolean(order)}
                    aria-invalid={errors.terms ? true : undefined}
                    aria-describedby={errors.terms ? 'checkout-terms-error' : !termsAccepted ? 'checkout-terms-help' : undefined}
                    className="h-5 w-5 shrink-0 accent-accent"
                    checked={termsAccepted}
                    onChange={(event) => {
                      const accepted = event.target.checked;
                      setTermsAccepted(accepted);
                      setErrors((current) => ({ ...current, terms: accepted ? undefined : validateBuyer(buyer, accepted).terms }));
                    }}
                  />
                  <span>
                    Tôi đồng ý với{' '}
                    <Link to="/terms" target="_blank" rel="noreferrer" className="font-semibold text-accent underline underline-offset-2 hover:text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent">
                      Điều khoản mua vé
                    </Link>. Đánh dấu đồng ý để tiếp tục.
                  </span>
                </label>
                {errors.terms && <p id="checkout-terms-error" role="alert" className="text-sm text-red-400">{errors.terms}</p>}

                {pendingPrice && (
                  <div role="alert" className="rounded-xl border border-amber-500/30 bg-amber-500/10 p-3 text-sm text-amber-200">
                    Giá vé hoặc phí đã thay đổi. Báo giá mới: vé{' '}
                    <strong className="tabular-nums">{formatMinor(pendingPrice.ticketSubtotalMinor, pendingPrice.currency)}</strong>, tổng phải trả{' '}
                    <strong className="tabular-nums">{formatMinor(pendingPrice.buyerTotalMinor, pendingPrice.currency)}</strong>. Hãy xác nhận lại.
                  </div>
                )}
                {feeQuoteError && <p role="alert" className="text-sm text-red-400">{feeQuoteError}</p>}
                {formError && <p role="alert" className="text-sm text-red-400">{formError}</p>}

                <button
                  type="submit"
                  disabled={order ? expired : submitting || expired || !shownQuote || !buyerCanContinue}
                  className="min-h-14 w-full rounded-xl bg-accent px-5 text-base font-extrabold text-black transition-[filter] hover:brightness-110 active:brightness-95 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-not-allowed disabled:bg-[#1b2026] disabled:text-[#7d8793] disabled:opacity-100"
                >
                  {order
                    ? 'Tiếp tục thanh toán'
                    : submitting
                      ? 'Đang xử lý...'
                      : pendingPrice
                        ? 'Xác nhận giá mới và tạo đơn'
                        : shownQuote
                          ? `Tiếp tục thanh toán · ${formatMinor(acceptedTotal, acceptedCurrency)}`
                          : 'Đang tính tổng thanh toán…'}
                </button>
                <p className="text-center text-sm text-muted">
                  {order
                    ? 'Thông tin người nhận vé đã được lưu cho đơn hàng này.'
                    : !buyerCanContinue
                    ? 'Nhập đủ họ tên, email, số điện thoại và đồng ý điều khoản để tiếp tục.'
                    : shownQuote
                      ? 'Thông tin vé sẽ được gửi tới email sau khi thanh toán thành công.'
                      : feeQuoteLoading
                        ? 'Đang tải tổng thanh toán để bạn kiểm tra.'
                        : feeQuoteError || 'Chưa xác định được tổng thanh toán. Vui lòng tải lại trang để thử lại.'}
                </p>
                <div className="text-center">
                  <button
                    type="button"
                    onClick={() => { if (order) void requestCancelOrder(); else void requestCancelHold(); }}
                    disabled={cancelling || expired}
                    className="min-h-11 px-2 text-sm font-semibold text-muted underline underline-offset-4 hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-50"
                  >
                    {cancelling ? 'Đang hủy...' : order ? 'Hủy đơn hàng' : 'Hủy và quay lại chọn vé'}
                  </button>
                </div>
              </form>
            </section>
          ) : (
            <section className="rounded-[20px] border border-border bg-surface p-5 sm:p-7 lg:p-8">
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div>
                  <h2 className="text-xl font-extrabold tracking-tight text-ink">Chọn phương thức thanh toán</h2>
                  <p className="mt-1 text-sm text-muted">Đơn hàng đã được tạo. Chọn một cách thanh toán để hoàn tất.</p>
                </div>
                <span className="inline-flex shrink-0 items-center gap-2 rounded-full bg-amber-400/10 px-3 py-1.5 text-xs font-bold text-amber-300">
                  <span className="h-2 w-2 rounded-full bg-amber-300" aria-hidden="true" />
                  {ORDER_STATUS_LABEL[order.status] || 'Chờ thanh toán'}
                </span>
              </div>

              <div className="mt-6 flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border bg-[#0d1013] px-4 py-3">
                <div className="min-w-0">
                  <p className="text-xs font-bold uppercase tracking-wider text-muted">Mã đơn hàng</p>
                  <p className="mt-1 break-all text-sm font-medium text-ink">{order.orderId}</p>
                </div>
                <p className="shrink-0 text-xl font-extrabold tabular-nums text-ink">{formatMinor(order.buyerTotalMinor, order.currency)}</p>
              </div>

              {notice && <p role="alert" className="mt-4 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-300">{notice}</p>}
              {pollingPaymentStatus && (
                <div className="mt-3 flex flex-wrap items-center justify-between gap-3 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
                  <p role="status">Đơn hàng đang chờ máy chủ xác nhận. Hãy kiểm tra trạng thái trước khi thử thanh toán lại.</p>
                  <button type="button" disabled={refreshingPaymentStatus} onClick={() => void refreshPaymentStatus()} className="min-h-10 rounded-lg border border-amber-300/30 px-3 font-semibold disabled:opacity-60">
                    {refreshingPaymentStatus ? 'Đang kiểm tra…' : 'Kiểm tra trạng thái'}
                  </button>
                </div>
              )}

              <fieldset className="mt-6 space-y-3" disabled={!canPay || pollingPaymentStatus || payingWith !== null}>
                <legend className="mb-3 text-sm font-bold text-ink">Phương thức thanh toán</legend>
                <PaymentMethodOption
                  value="vnpay"
                  selected={paymentMethod === 'vnpay'}
                  onSelect={setPaymentMethod}
                  icon={<QrCode className="h-5 w-5" aria-hidden="true" />}
                  title="VNPay"
                  description="Quét mã QR hoặc thanh toán bằng thẻ ATM nội địa, Internet Banking."
                  badge="Phổ biến"
                />
                <PaymentMethodOption
                  value="paypal"
                  selected={paymentMethod === 'paypal'}
                  onSelect={setPaymentMethod}
                  icon={<CreditCard className="h-5 w-5" aria-hidden="true" />}
                  title="PayPal"
                  description="Thanh toán bằng tài khoản PayPal hoặc thẻ quốc tế."
                />
                <PaymentMethodOption
                  value="organizer"
                  selected={paymentMethod === 'organizer'}
                  onSelect={setPaymentMethod}
                  icon={<Building2 className="h-5 w-5" aria-hidden="true" />}
                  title="Thanh toán trực tiếp với ban tổ chức"
                  description="Tiền mặt hoặc chuyển khoản theo hướng dẫn của ban tổ chức."
                />
              </fieldset>

              {order.status === 'Paid' && <Link to="/account/tickets" className="mt-6 inline-flex min-h-14 w-full items-center justify-center rounded-xl bg-accent px-4 text-base font-bold text-black">Mở ví vé của tôi</Link>}
              {canPay && (
                <button
                  type="button"
                  disabled={payingWith !== null || pollingPaymentStatus}
                  onClick={() => {
                    if (paymentMethod === 'vnpay' || paymentMethod === 'paypal') void startPayment(paymentMethod);
                    else {
                      setNotice('Đang theo dõi xác nhận thanh toán cho đơn hàng. Vé chỉ được phát hành sau khi ban tổ chức xác nhận tiền thực nhận.');
                      setPollingPaymentStatus(true);
                    }
                  }}
                  className="mt-6 inline-flex min-h-14 w-full items-center justify-center gap-3 rounded-xl bg-accent px-5 text-base font-extrabold text-black transition-[filter] hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-60"
                >
                  {paymentMethod === 'organizer' ? <ShieldCheck className="h-5 w-5" aria-hidden="true" /> : <LockKeyhole className="h-5 w-5" aria-hidden="true" />}
                  {payingWith === 'vnpay'
                    ? 'Đang chuyển tới VNPay...'
                    : payingWith === 'paypal'
                      ? 'Đang chuyển tới PayPal...'
                      : paymentMethod === 'organizer'
                        ? pollingPaymentStatus ? 'Đang chờ xác nhận thanh toán…' : 'Theo dõi xác nhận thanh toán'
                        : `Thanh toán ${formatMinor(order.buyerTotalMinor, order.currency)} qua ${paymentMethod === 'vnpay' ? 'VNPay' : 'PayPal'}`}
                </button>
              )}
              {order.status === 'PendingPayment' && (
                <button
                  type="button"
                  disabled={cancelling || payingWith !== null || pollingPaymentStatus}
                  onClick={() => void requestCancelOrder()}
                  className="mt-3 min-h-12 w-full rounded-xl border border-red-400/30 px-5 py-2 text-sm font-bold text-red-300 transition-colors hover:bg-red-500/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-50"
                >
                  {cancelling ? 'Đang hủy đơn…' : 'Hủy đơn hàng'}
                </button>
              )}
              <p className="mt-4 text-center text-sm text-muted">Số tiền được giữ theo thông tin của đơn hàng.</p>
            </section>
          )}

          <CheckoutEventSummary
            eventTitle={eventTitle}
            showTime={showTime}
            locationName={locationName}
            locationAddress={locationAddress}
            imageUrl={eventContext?.imageUrl}
            lines={summaryLines}
            currency={summaryCurrency}
            totalMinor={summaryTotal}
            isPaymentStep={Boolean(order && !showInformationStep)}
            buyer={buyer}
            feeQuote={shownQuote}
            pricingMessage={pricing === 'loading' ? 'Đang xác định giá vé…' : 'Chưa xác định được giá vé.'}
            eTicketNotice={!order || showInformationStep}
          />
        </div>
      </div>
    </main>
  );
}

function PaidTicketReceipt({
  order,
  eventTitle,
  showTime,
  locationName,
  locationAddress,
  ticketName,
}: {
  order: OrderView;
  eventTitle: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
  ticketName?: string;
}) {
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [receipt, setReceipt] = useState<OrderReceiptView | null>(null);
  const [phase, setPhase] = useState<'loading' | 'ready' | 'pending' | 'error'>('loading');
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setPhase('loading');
    setTickets([]);
    setQr(null);
    setReceipt(null);

    void bookingApi.getOrderReceipt(order.orderId, controller.signal)
      .then((value) => { if (!controller.signal.aborted) setReceipt(value); })
      .catch(() => { /* Receipt details stay optional; the ticket and order remain visible. */ });

    void (async () => {
      try {
        let issued: TicketView[] = [];
        const delays = [0, 2_000, 5_000, 10_000];
        for (const delay of delays) {
          if (delay > 0) await waitFor(delay, controller.signal);
          if (controller.signal.aborted) return;
          const page = await ticketApi.list(controller.signal, undefined, 100);
          issued = page.items.filter((ticket) => ticket.orderId === order.orderId && ticket.status === 'Issued');
          if (issued.length > 0) break;
        }
        if (controller.signal.aborted) return;
        setTickets(issued);
        if (issued.length === 0) { setPhase('pending'); return; }
        const ticketQr = await ticketApi.qr(issued[0].ticketId, controller.signal);
        if (controller.signal.aborted) return;
        setQr(ticketQr);
        setPhase('ready');
      } catch {
        if (!controller.signal.aborted) setPhase('error');
      }
    })();

    return () => controller.abort();
  }, [attempt, order.orderId]);

  const ticket = tickets[0];
  const email = receipt?.buyerEmail || 'email nhận vé đã cung cấp';
  const orderCode = order.orderId.slice(0, 8).toUpperCase();

  return (
    <section className="rounded-[20px] border border-border bg-surface p-5 sm:p-7 lg:p-8">
      <div className="mx-auto flex h-16 w-16 items-center justify-center rounded-2xl bg-accent/15 text-accent">
        <Check className="h-8 w-8" aria-hidden="true" />
      </div>
      <h2 className="mt-4 text-center text-2xl font-extrabold tracking-tight text-ink sm:text-[28px]">Đặt vé thành công!</h2>
      <p className="mx-auto mt-2 max-w-xl text-center text-sm leading-6 text-muted">
        Vé điện tử đã được gửi tới <strong className="font-bold text-ink">{email}</strong>. Bạn cũng có thể dùng vé bên dưới để vào cổng.
      </p>

      <div className="mt-6 overflow-hidden rounded-2xl border border-border bg-[#0d1013]">
        <div className="grid sm:grid-cols-[minmax(0,1fr)_190px]">
          <div className="relative overflow-hidden bg-[radial-gradient(ellipse_at_0%_0%,rgba(34,197,94,0.23),transparent_68%),radial-gradient(ellipse_at_100%_100%,rgba(14,165,233,0.14),transparent_58%),#111519] p-5 sm:p-6">
            <span className="inline-flex rounded-lg bg-[#07120d]/90 px-3 py-1 text-xs font-extrabold uppercase tracking-wide text-accent">
              Vé điện tử · {ticketName || order.items[0]?.ticketTypeName || 'Vé'}
            </span>
            <h3 className="mt-4 text-xl font-extrabold leading-snug text-ink">{eventTitle}</h3>
            <p className="mt-4 flex items-start gap-3 text-sm font-semibold text-ink">
              <CalendarDays className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
              <span>{showTime || (order.showStartAt ? `${formatDateOnly(order.showStartAt)} · ${formatTimeOnly(order.showStartAt)}` : 'Thời gian đang cập nhật')}</span>
            </p>
            <p className="mt-3 flex items-start gap-3 text-sm text-ink">
              <MapPin className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
              <span>{locationName}{locationAddress && <span className="mt-1 block leading-5 text-muted">{locationAddress}</span>}</span>
            </p>
            <div className="mt-5 grid grid-cols-2 gap-4 border-t border-white/10 pt-4 text-sm sm:grid-cols-3">
              <div><p className="text-xs font-bold uppercase tracking-wide text-muted">Hạng vé</p><p className="mt-1 font-extrabold text-ink">{ticketName || order.items[0]?.ticketTypeName || 'Vé điện tử'}</p></div>
              <div><p className="text-xs font-bold uppercase tracking-wide text-muted">Ghế</p><p className="mt-1 font-extrabold text-ink">{ticket?.seatLabel || '—'}</p></div>
              <div className="col-span-2 sm:col-span-1"><p className="text-xs font-bold uppercase tracking-wide text-muted">Người nhận</p><p className="mt-1 font-extrabold text-ink">{receipt?.buyerFullName || 'Người mua vé'}</p></div>
            </div>
          </div>

          <div className="flex min-h-[220px] flex-col items-center justify-center border-t border-dashed border-border p-5 text-center sm:border-l sm:border-t-0">
            {phase === 'ready' && qr ? (
              <div className="rounded-2xl bg-white p-3" role="img" aria-label={`Mã QR vé ${eventTitle}`}>
                <QRCodeCanvas value={qr.token} size={148} marginSize={1} />
              </div>
            ) : phase === 'loading' ? (
              <div role="status" className="flex h-[172px] items-center justify-center text-sm text-muted">Đang tải vé…</div>
            ) : (
              <div className="flex h-[172px] flex-col items-center justify-center gap-2 text-sm text-muted">
                <QrCode className="h-8 w-8 text-accent" aria-hidden="true" />
                {phase === 'pending' ? 'Vé đang được phát hành' : 'Chưa tải được mã QR'}
                <button type="button" onClick={() => setAttempt((value) => value + 1)} className="font-bold text-accent underline underline-offset-4">Thử lại</button>
              </div>
            )}
            {ticket && <><p className="mt-3 text-sm font-bold text-ink">Quét mã tại cổng soát vé</p><p className="mt-1 font-mono text-xs tracking-wide text-muted">{orderCode} · {ticket.seatLabel || 'GA'}</p></>}
          </div>
        </div>
      </div>

      <div className="mt-4 grid gap-2 sm:grid-cols-3">
        <button type="button" onClick={() => window.print()} title="Chọn Lưu thành PDF trong hộp thoại in" className="inline-flex min-h-12 items-center justify-center gap-2 rounded-xl bg-accent px-3 text-sm font-extrabold text-black transition-[filter] hover:brightness-110">
          <Download className="h-4 w-4" aria-hidden="true" /> Tải vé (PDF)
        </button>
        <button type="button" disabled={!order.showStartAt} onClick={() => downloadCalendarEvent(eventTitle, order.showStartAt!, locationName, order.orderId)} className="inline-flex min-h-12 items-center justify-center gap-2 rounded-xl border border-border px-3 text-sm font-bold text-ink transition-colors hover:bg-white/5 disabled:cursor-not-allowed disabled:opacity-50">
          <CalendarPlus className="h-4 w-4" aria-hidden="true" /> Thêm vào lịch
        </button>
        <button type="button" disabled title="Hệ thống chưa hỗ trợ gửi lại email từ màn này. Email vé được gửi tự động sau khi thanh toán." className="inline-flex min-h-12 items-center justify-center gap-2 rounded-xl border border-border px-3 text-sm font-bold text-ink disabled:cursor-not-allowed disabled:opacity-60">
          <Mail className="h-4 w-4" aria-hidden="true" /> Gửi lại email
        </button>
      </div>
      <p className="mt-2 text-center text-xs leading-5 text-muted">Email vé được gửi tự động sau khi thanh toán. Nếu chưa nhận, hãy kiểm tra thư rác hoặc mở ví vé.</p>

      <div className="mt-5 grid gap-4 sm:grid-cols-2">
        <section className="rounded-2xl border border-border bg-[#111519] p-4">
          <h3 className="font-extrabold text-ink">Chi tiết đơn hàng</h3>
          <dl className="mt-3 space-y-2.5 text-sm">
            <ReceiptRow label="Mã đơn" value={order.orderId} />
            <ReceiptRow label="Email nhận vé" value={receipt?.buyerEmail || 'Email đã cung cấp lúc đặt vé'} />
            {receipt?.buyerPhone && <ReceiptRow label="Số điện thoại" value={receipt.buyerPhone} />}
            <ReceiptRow label="Phương thức" value="PayPal" />
            <div className="flex items-center justify-between gap-3 border-t border-border pt-3 font-extrabold text-ink"><dt>Đã thanh toán</dt><dd className="text-lg tabular-nums">{formatMinor(order.buyerTotalMinor, order.currency)}</dd></div>
          </dl>
        </section>

        <section className="rounded-2xl border border-border bg-[#111519] p-4">
          <h3 className="font-extrabold text-ink">Lưu ý khi vào cổng</h3>
          <ul className="mt-3 space-y-3 text-sm leading-5 text-muted">
            <li className="flex gap-2.5"><Check className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />Xuất trình mã QR trên điện thoại hoặc bản in tại cổng soát vé.</li>
            <li className="flex gap-2.5"><Check className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />Không chia sẻ ảnh mã QR công khai để tránh bị người khác dùng trước.</li>
            <li className="flex gap-2.5"><Check className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />Chưa thấy email? Kiểm tra thư rác hoặc mở ví vé để xem vé đã cấp.</li>
          </ul>
          <p className="mt-4 text-sm leading-5 text-muted">Cần hỗ trợ? Hãy liên hệ ban tổ chức và cung cấp mã đơn ở bên cạnh.</p>
        </section>
      </div>

      <Link to="/catalog" className="mt-5 block min-h-11 text-center text-sm font-semibold text-muted underline underline-offset-4 transition-colors hover:text-ink">Về danh sách sự kiện</Link>
    </section>
  );
}

function ReceiptRow({ label, value }: { label: string; value: string }) {
  return <div className="flex items-start justify-between gap-3"><dt className="shrink-0 text-muted">{label}</dt><dd className="break-all text-right font-medium text-ink">{value}</dd></div>;
}

function downloadCalendarEvent(title: string, startsAt: string, location: string, orderId: string) {
  const escape = (value: string) => value.replace(/\\/g, '\\\\').replace(/\n/g, '\\n').replace(/,/g, '\\,').replace(/;/g, '\\;');
  const start = new Date(startsAt);
  if (!Number.isFinite(start.getTime())) return;
  const date = start.toISOString().replace(/[-:]/g, '').replace(/\.\d{3}Z$/, 'Z');
  const content = [
    'BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//Ticketing//Checkout//VI', 'BEGIN:VEVENT',
    `UID:${orderId}@ticketing`, `DTSTAMP:${new Date().toISOString().replace(/[-:]/g, '').replace(/\.\d{3}Z$/, 'Z')}`,
    `DTSTART:${date}`, `SUMMARY:${escape(title)}`, `LOCATION:${escape(location)}`, 'END:VEVENT', 'END:VCALENDAR', '',
  ].join('\r\n');
  const url = URL.createObjectURL(new Blob([content], { type: 'text/calendar;charset=utf-8' }));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `ticket-${orderId.slice(0, 8)}.ics`;
  anchor.click();
  URL.revokeObjectURL(url);
}

function waitFor(delayMs: number, signal: AbortSignal) {
  return new Promise<void>((resolve) => {
    const finish = () => {
      window.clearTimeout(timer);
      signal.removeEventListener('abort', finish);
      resolve();
    };
    const timer = window.setTimeout(finish, delayMs);
    signal.addEventListener('abort', finish, { once: true });
    if (signal.aborted) finish();
  });
}

function Field({
  id,
  label,
  value,
  onChange,
  error,
  type = 'text',
  placeholder,
  autoComplete,
  inputMode,
  helper,
  icon,
  disabled = false,
  onBlur,
}: {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  error?: string;
  type?: string;
  placeholder?: string;
  autoComplete?: string;
  inputMode?: 'email' | 'tel';
  helper?: string;
  icon?: ReactNode;
  disabled?: boolean;
  onBlur: () => void;
}) {
  const descriptionId = [helper && `${id}-help`, error && `${id}-error`].filter(Boolean).join(' ') || undefined;
  return (
    <div>
      <label htmlFor={id} className="block text-sm font-semibold text-ink">{label}<span aria-hidden="true" className="text-red-400"> *</span><span className="sr-only"> (bắt buộc)</span></label>
      <div className="relative mt-1">
        {icon && <span className="pointer-events-none absolute inset-y-0 left-4 flex items-center text-muted">{icon}</span>}
        <input
          id={id}
          type={type}
          required
          disabled={disabled}
          autoComplete={autoComplete}
          inputMode={inputMode}
          placeholder={placeholder}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          onBlur={onBlur}
          aria-invalid={error ? true : undefined}
          aria-describedby={descriptionId}
          className={`min-h-[52px] w-full scroll-mt-32 rounded-xl border border-border bg-[#0d1013] py-3 pr-4 text-base text-ink outline-none placeholder:text-muted focus-visible:border-accent focus-visible:ring-2 focus-visible:ring-accent disabled:cursor-not-allowed disabled:opacity-70 ${icon ? 'pl-12' : 'pl-4'}`}
        />
      </div>
      {helper && <p id={`${id}-help`} className="mt-1 text-sm text-muted">{helper}</p>}
      {error && <p id={`${id}-error`} role="alert" className="mt-1 text-sm text-red-400">{error}</p>}
    </div>
  );
}

function CheckoutProgress({ activeStep }: { activeStep: 2 | 3 | 4 | 5 }) {
  const steps = ['Chọn vé', 'Thông tin', 'Thanh toán', 'Chờ xử lý', 'Nhận vé'];
  return (
    <nav aria-label="Tiến trình đặt vé" className="mt-5 overflow-x-auto py-1">
      <ol className="flex min-w-[680px] items-center">
        {steps.map((label, index) => {
          const step = index + 1;
          const complete = step < activeStep;
          const active = step === activeStep;
          return (
            <li key={label} className={`flex min-w-0 items-center ${step < steps.length ? 'flex-1' : ''}`}>
              <div className="flex shrink-0 items-center gap-2.5">
                <span className={`flex h-7 w-7 items-center justify-center rounded-full border text-sm font-bold ${complete ? 'border-accent bg-accent text-black' : active ? 'border-accent text-accent' : 'border-[#293039] text-muted'}`}>
                  {complete ? <Check className="h-4 w-4" aria-hidden="true" /> : step}
                </span>
                <span className={`text-sm font-bold ${complete || active ? 'text-ink' : 'text-muted'}`}>{label}</span>
              </div>
              {step < steps.length && <span className={`mx-3 h-0.5 min-w-4 flex-1 rounded-full ${complete ? 'bg-accent' : 'bg-[#293039]'}`} aria-hidden="true" />}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}

function VerificationStep({
  number,
  state,
  title,
  detail,
  last = false,
}: {
  number: number;
  state: 'done' | 'active' | 'waiting';
  title: string;
  detail: string;
  last?: boolean;
}) {
  return (
    <li className="flex gap-3">
      <span className="flex w-8 shrink-0 flex-col items-center">
        <span className={`z-10 flex h-7 w-7 items-center justify-center rounded-full border text-sm font-bold ${state === 'done' ? 'border-accent bg-accent text-black' : state === 'active' ? 'border-amber-400 text-amber-300 ring-4 ring-amber-400/10' : 'border-[#293039] text-muted'}`}>
          {state === 'done' ? <Check className="h-4 w-4" aria-hidden="true" /> : number}
        </span>
        {!last && <span className={`-mt-px min-h-4 w-px flex-1 ${state === 'done' ? 'bg-accent' : 'bg-[#293039]'}`} aria-hidden="true" />}
      </span>
      <span className={`pb-5 ${last ? 'pb-0' : ''}`}>
        <span className={`block text-sm font-bold ${state === 'waiting' ? 'text-muted' : 'text-ink'}`}>{title}</span>
        <span className="mt-1 block text-sm leading-5 text-muted">{detail}</span>
      </span>
    </li>
  );
}

function TechnicalRow({ label, value }: { label: string; value: string }) {
  return <div className="grid gap-1 sm:grid-cols-[160px_minmax(0,1fr)] sm:gap-3"><dt className="text-muted">{label}</dt><dd className="break-all text-ink">{value}</dd></div>;
}

type SummaryLine = { ticketTypeId: string; name: string; quantity: number; unitPriceMinor: number; seats: string[] };

function CheckoutEventSummary({
  eventTitle,
  showTime,
  locationName,
  locationAddress,
  imageUrl,
  lines,
  currency,
  totalMinor,
  isPaymentStep,
  buyer,
  feeQuote,
  pricingMessage,
  eTicketNotice,
}: {
  eventTitle: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
  imageUrl?: string;
  lines: SummaryLine[];
  currency?: SupportedCurrency;
  totalMinor: number;
  isPaymentStep: boolean;
  buyer: { fullName: string; email: string; phone: string };
  feeQuote: FeeQuote | null | { buyerTotalMinor: number; ticketSubtotalMinor: number; platformFeeMinor: number; vatOnFeeMinor: number; feeBearer: 'Buyer' | 'Organizer'; currency: SupportedCurrency };
  pricingMessage: string;
  eTicketNotice: boolean;
}) {
  return (
    <aside aria-label="Tóm tắt đơn vé" className="overflow-hidden rounded-[20px] border border-border bg-surface">
      <div className="relative h-36 overflow-hidden bg-[radial-gradient(ellipse_at_0%_0%,rgba(34,197,94,0.50),transparent_62%),radial-gradient(ellipse_at_100%_100%,rgba(14,165,233,0.32),transparent_58%),#101519]">
        {imageUrl && <img src={imageUrl} alt="" className="absolute inset-0 z-0 h-full w-full object-cover" onError={(event) => { event.currentTarget.hidden = true; }} />}
        {imageUrl && <div className="absolute inset-0 z-[5] bg-gradient-to-t from-black/45 via-transparent to-black/10" aria-hidden="true" />}
        <div className="absolute -right-2 -top-12 z-10 h-44 w-44 rounded-full border border-white/10" aria-hidden="true" />
        <div className="absolute right-4 top-[-28px] z-10 h-36 w-36 rounded-full border border-white/10" aria-hidden="true" />
        {!isPaymentStep && <span className="absolute bottom-4 left-5 z-10 rounded-lg bg-[#090d10]/90 px-3 py-1 text-xs font-extrabold uppercase tracking-wide text-ink">Sự kiện trực tiếp</span>}
      </div>
      <div className="p-5 sm:p-6">
        <h2 className="text-lg font-extrabold leading-snug text-ink">{eventTitle}</h2>
        {showTime && <p className="mt-4 flex items-start gap-3 text-sm font-semibold text-ink"><CalendarDays className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" /><span>{showTime}</span></p>}
        <p className="mt-3 flex items-start gap-3 text-sm text-ink">
          <MapPin className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />
          <span>{locationName}{locationAddress && <span className="mt-1 block leading-5 text-muted">{locationAddress}</span>}</span>
        </p>

        <div className="relative mt-5 border-t border-dashed border-[#293039] pt-5">
          <span className="absolute -left-8 -top-3 h-6 w-6 rounded-full border-r border-border bg-[#090b0d]" aria-hidden="true" />
          <span className="absolute -right-8 -top-3 h-6 w-6 rounded-full border-l border-border bg-[#090b0d]" aria-hidden="true" />
          {isPaymentStep && (buyer.fullName || buyer.email || buyer.phone) && (
            <div className="mb-5 border-b border-border pb-4">
              <h3 className="text-xs font-bold uppercase tracking-wider text-muted">Người nhận vé</h3>
              {buyer.fullName && <p className="mt-2 text-sm font-bold text-ink">{buyer.fullName}</p>}
              {(buyer.email || buyer.phone) && <p className="mt-1 break-words text-sm text-muted">{[buyer.email, buyer.phone].filter(Boolean).join(' · ')}</p>}
            </div>
          )}
          <h3 className="text-xs font-bold uppercase tracking-wider text-muted">{isPaymentStep ? 'Vé đã đặt' : 'Vé đang giữ'}</h3>
          {lines.length > 0 ? (
            <ul className="mt-3 space-y-3">
              {lines.map((line) => <li key={line.ticketTypeId} className="flex items-start justify-between gap-3 text-sm">
                <span className="min-w-0 font-semibold text-ink">{line.name} × {line.quantity}{line.seats.length > 0 && <span className="mt-1 block text-xs font-normal text-muted">Ghế {line.seats.join(', ')}</span>}</span>
                <span className="shrink-0 font-bold tabular-nums text-ink">{formatMinor(line.quantity * line.unitPriceMinor, currency)}</span>
              </li>)}
            </ul>
          ) : <p className="mt-3 text-sm text-muted">{pricingMessage}</p>}

          {!isPaymentStep && feeQuote?.feeBearer === 'Buyer' && (feeQuote.platformFeeMinor > 0 || feeQuote.vatOnFeeMinor > 0) && (
            <div className="mt-4 space-y-2 border-t border-border pt-3 text-sm">
              <p className="flex justify-between gap-3"><span className="text-muted">Tiền vé</span><span className="tabular-nums text-ink">{formatMinor(feeQuote.ticketSubtotalMinor, feeQuote.currency)}</span></p>
              {feeQuote.platformFeeMinor > 0 && <p className="flex justify-between gap-3"><span className="text-muted">Phí dịch vụ</span><span className="tabular-nums text-ink">{formatMinor(feeQuote.platformFeeMinor, feeQuote.currency)}</span></p>}
              {feeQuote.vatOnFeeMinor > 0 && <p className="flex justify-between gap-3"><span className="text-muted">Thuế trên phí dịch vụ</span><span className="tabular-nums text-ink">{formatMinor(feeQuote.vatOnFeeMinor, feeQuote.currency)}</span></p>}
            </div>
          )}
          <div className="mt-4 flex items-start justify-between gap-3 border-t border-border pt-4">
            <h3 className="max-w-[100px] text-base font-extrabold leading-tight text-ink">Tổng thanh toán</h3>
            <p className="text-2xl font-extrabold leading-tight tabular-nums text-ink">{formatMinor(totalMinor, currency)}</p>
          </div>
        </div>

        {eTicketNotice && <p className="mt-5 flex items-start gap-3 rounded-xl bg-[#0d1013] px-4 py-3 text-sm leading-5 text-muted"><ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" /><span>Vé điện tử được gửi qua email ngay sau khi thanh toán thành công.</span></p>}
      </div>
    </aside>
  );
}

type PaymentMethod = 'vnpay' | 'paypal' | 'organizer';

function PaymentMethodOption({
  value,
  selected,
  onSelect,
  icon,
  title,
  description,
  badge,
}: {
  value: PaymentMethod;
  selected: boolean;
  onSelect: (value: PaymentMethod) => void;
  icon: ReactNode;
  title: string;
  description: string;
  badge?: string;
}) {
  return (
    <label className={`flex min-h-[78px] cursor-pointer items-center gap-3 rounded-2xl border px-4 py-3 transition-colors ${selected ? 'border-accent bg-accent/10' : 'border-border bg-[#0d1013] hover:border-[#3b444f]'} has-[:disabled]:cursor-not-allowed has-[:disabled]:opacity-60`}>
      <input type="radio" name="checkout-payment-method" value={value} checked={selected} onChange={() => onSelect(value)} className="h-5 w-5 shrink-0 accent-accent" />
      <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl border border-border ${selected ? 'bg-accent/10 text-accent' : 'bg-[#1b2026] text-muted'}`}>{icon}</span>
      <span className="min-w-0 flex-1">
        <span className="flex flex-wrap items-center gap-2 text-sm font-extrabold text-ink">{title}{badge && <span className="rounded-full bg-accent/15 px-2.5 py-1 text-xs font-bold text-accent">{badge}</span>}</span>
        <span className="mt-0.5 block text-xs leading-5 text-muted sm:text-sm">{description}</span>
      </span>
    </label>
  );
}

/**
 * Lỗi tạm thời khi tải lại đơn đã tạo. Con trỏ vẫn còn nên thông điệp phải nói rõ
 * "đơn chưa mất" — nếu buyer hiểu là mất đơn thì họ sẽ đi tạo đơn mới và bị từ chối.
 */
function restoreMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 401) {
    return 'Phiên đăng nhập đã hết hạn nên chưa đọc được đơn hàng. Mã đơn vẫn được giữ trong trình duyệt — đăng nhập lại rồi thử tải lại.';
  }
  return 'Chưa đọc được đơn hàng đã tạo. Đơn vẫn còn hiệu lực và mã đơn vẫn được giữ trong trình duyệt — vui lòng thử lại.';
}

function holdLoadMessage(error: unknown): string {  if (error instanceof ApiError && error.status === 404) {
    return 'Không tìm thấy phiên giữ chỗ này. Vui lòng chọn vé lại.';
  }
  if (error instanceof ApiError && error.status === 401) {
    return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại để tiếp tục.';
  }
  return 'Không tải được phiên giữ chỗ. Vui lòng thử lại.';
}

function orderErrorMessage(error: unknown): string {
  switch (bookingErrorCode(error)) {
    case 'HOLD_EXPIRED':
    case 'HOLD_EXPIRING_TOO_SOON':
      return 'Phiên giữ chỗ đã hết hạn. Vui lòng chọn vé lại.';
    case 'HOLD_NOT_ACTIVE':
      return 'Phiên giữ chỗ không còn hiệu lực. Vui lòng chọn vé lại.';
    case 'INVENTORY_UNAVAILABLE':
      return 'Vé đã chọn không còn khả dụng. Vui lòng quay lại sự kiện và chọn lại.';
    case 'TICKET_TYPE_NOT_ACTIVE':
      return 'Hạng vé không còn mở bán. Vui lòng chọn hạng vé khác.';
    case 'ORDER_ALREADY_CREATED':
      return 'Phiên giữ chỗ này đã có đơn. Vui lòng kiểm tra đơn của bạn.';
    case 'ORDER_QUANTITY_OUT_OF_RANGE':
      return 'Số lượng vé vượt quá giới hạn cho phép. Vui lòng chọn lại.';
    case 'CONCURRENT_MODIFICATION':
      return 'Yêu cầu trước với cùng mã đang xử lý. Vui lòng thử lại sau vài giây.';
    case 'IDEMPOTENCY_KEY_REUSED':
      return 'Mã yêu cầu đã dùng cho nội dung khác. Vui lòng thử lại.';
    case 'VALIDATION_ERROR':
      return 'Thông tin thanh toán không hợp lệ. Vui lòng kiểm tra lại.';
    case 'AUTH_REQUIRED':
      return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
    default:
      return 'Không tạo được đơn hàng. Vui lòng thử lại.';
  }
}

function paymentErrorMessage(error: unknown): string {
  switch (paymentErrorCode(error)) {
    case 'order_not_payable':
      return 'Đơn hàng không còn ở trạng thái chờ thanh toán. Vui lòng tải lại trạng thái đơn.';
    case 'payment_pending_reconciliation':
      return 'Nhà cung cấp đang xác nhận yêu cầu thanh toán trước đó. Không tạo giao dịch mới; trạng thái đơn sẽ được kiểm tra tự động.';
    case 'payment_amount_not_positive':
      return 'Đơn hàng không có số tiền cần thanh toán nên chưa thể mở cổng. Vui lòng kiểm tra lại giá vé với đơn vị tổ chức.';
    case 'hold_expiring':
      return 'Thời hạn giữ chỗ còn dưới 3 phút nên không thể bắt đầu phiên thanh toán mới. Hãy quay lại sự kiện và giữ chỗ lại sau khi đơn hiện tại hết hạn.';
    case 'payment_attempt_active':
      return blockingProviderMessage(error);
    case 'checkout_creation_failed':
      return retryWithNewKey(error)
        ? 'Không khởi tạo được phiên thanh toán PayPal. Bấm lại để bắt đầu phiên mới.'
        : 'Không khởi tạo được phiên thanh toán PayPal. Vui lòng thử lại sau.';
    case 'approval_url_unavailable':
      return 'Yêu cầu thanh toán PayPal đang chờ nhưng máy chủ không còn lưu đường dẫn phê duyệt. Vui lòng kiểm tra trạng thái đơn hoặc thử lại sau.';
    case 'idempotency_key_provider_mismatch': {
      // Server trả cờ retryWithNewIdempotencyKey nên khoá đã được xoay tự động ở catch;
      // thông báo chỉ cần nói rõ vì sao lần này bị chặn.
      const owner = knownProvider(blockingPaymentProvider(error));
      return owner === null
        ? 'Khóa yêu cầu thanh toán này đã được dùng cho phương thức thanh toán khác. Bấm lại để bắt đầu phiên mới.'
        : `Khóa yêu cầu thanh toán này đã được dùng cho ${owner}. Bấm lại để bắt đầu phiên thanh toán mới.`;
    }
    case 'currency_not_supported': {
      // Không phải lỗi tạm thời: provider không hỗ trợ tiền tệ của đơn nên không có cách
      // nào làm nó thành công. Nói rõ cổng + tiền tệ để buyer chuyển cổng thay vì bấm lại
      // vô ích. Server không tạo attempt nào cho lỗi này nên cũng không mất idempotency key.
      const label = knownProvider(blockingPaymentProvider(error)) ?? 'thanh toán này';
      const code = unsupportedPaymentCurrency(error);
      return code
        ? `Cổng ${label} không hỗ trợ loại tiền tệ ${code} của đơn này. Vui lòng chọn phương thức thanh toán khác.`
        : `Cổng ${label} không hỗ trợ loại tiền tệ của đơn này. Vui lòng chọn phương thức thanh toán khác.`;
    }
    default:
      return 'Không khởi tạo được yêu cầu thanh toán. Vui lòng thử lại.';
  }
}

/**
 * Tên provider server gửi kèm, nếu client này nhận diện được. Provider lạ (client mới hơn
 * server) trả null để rơi về thông báo chung — không đoán màn hình nào đang hiện.
 */
function knownProvider(provider: string | undefined): string | null {
  return provider === 'VNPay' || provider === 'PayPal' ? provider : null;
}

/**
 * Server trả kèm `provider` khi attempt Pending đang chặn thuộc provider khác (ví dụ
 * buyer mở phiên VNPay rồi đổi sang PayPal). Gọi tên provider giúp buyer biết phải đi hoàn
 * tất hoặc chờ hết hạn phiên nào, thay vì một thông báo chung chung.
 */
function blockingProviderMessage(error: unknown): string {
  const known = knownProvider(blockingPaymentProvider(error));
  if (known === null) {
    return 'Đang có một yêu cầu thanh toán chưa hoàn tất cho đơn này và không thể mở lại. Vui lòng kiểm tra trạng thái đơn trước khi thử lại.';
  }
  return `Đơn này đang có một phiên thanh toán ${known} chưa hoàn tất. Vui lòng hoàn tất phiên ${known} đó hoặc chờ nó hết hạn trước khi thanh toán bằng PayPal.`;
}

function cancelMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 401) {
    return 'Phiên đăng nhập đã hết hạn nên không hủy được giữ chỗ. Vui lòng đăng nhập lại.';
  }
  return 'Không hủy được phiên giữ chỗ. Vui lòng thử lại.';
}

function cancelOrderMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 401) {
    return 'Phiên đăng nhập đã hết hạn nên chưa hủy được đơn. Vui lòng đăng nhập lại.';
  }
  if (bookingErrorCode(error) === 'ORDER_ALREADY_CREATED') {
    return 'Đơn đã được thanh toán hoặc không còn ở trạng thái có thể hủy. Hãy tải lại trạng thái đơn.';
  }
  return 'Chưa hủy được đơn hàng. Vui lòng thử lại; trạng thái đơn sẽ được kiểm tra lại trước khi hủy.';
}
