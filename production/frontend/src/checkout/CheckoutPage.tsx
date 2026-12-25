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
import { OrganizerTransfer } from './OrganizerTransfer';
import { QrReveal } from '../tickets/QrReveal';
import { TicketPaperCard } from '../tickets/TicketPaperCard';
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
  Building2,
  CalendarDays,
  CalendarPlus,
  Check,
  ChevronLeft,
  Clock3,
  CreditCard,
  Download,
  Info,
  LockKeyhole,
  Mail,
  MapPin,
  QrCode,
  RefreshCw,
  ShieldCheck,
  Ticket,
} from 'lucide-react';
import './checkout.css';
import { CheckoutResult } from './CheckoutResult';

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

type CheckoutTicketLine = {
  ticketTypeId: string;
  name: string;
  quantity: number;
  unitPriceMinor: number;
  seats: string[];
};
type PayPalReturnState = { cancelled: boolean; captureStatus?: string; captureError?: string };

export function CheckoutPage() {
  const { holdId = '' } = useParams<{ holdId: string }>();
  const location = useLocation();
  const navigate = useNavigate();
  const confirm = useConfirm();
  const checkoutQuery = new URLSearchParams(location.search);
  const routePayPalReturn =
    (location.state as { paypalReturn?: PayPalReturnState } | null)?.paypalReturn ??
    (checkoutQuery.get('step') === '4' && checkoutQuery.get('provider') === 'paypal'
      ? (checkoutStorage.paypalReturn(holdId) ?? { cancelled: false })
      : null);
  const [load, setLoad] = useState<LoadState>({ phase: 'loading' });
  const [order, setOrder] = useState<OrderView | null>(null);
  const [notice, setNotice] = useState('');
  const [paypalReturn, setPaypalReturn] = useState<PayPalReturnState | null>(
    () => routePayPalReturn
  );
  const [showInformationStep, setShowInformationStep] = useState(false);
  const [pollingPaymentStatus, setPollingPaymentStatus] = useState(false);
  const [refreshingPaymentStatus, setRefreshingPaymentStatus] = useState(false);
  const [automaticCheckEnded, setAutomaticCheckEnded] = useState(false);
  const [pollCycle, setPollCycle] = useState(0);
  const [ticketsReady, setTicketsReady] = useState(false);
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
  const [paymentMethod, setPaymentMethod] = useState<'vnpay' | 'paypal' | 'organizer'>(() =>
    new URLSearchParams(location.search).get('method') === 'organizer' ? 'organizer' : 'vnpay'
  );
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
  const eventId = order?.eventId ?? pointer?.eventId;
  const showId = order?.showId ?? pointer?.showId;
  const orderKey = useRef(new IdempotencyKey());
  const paymentKey = useRef<Record<'vnpay' | 'paypal', IdempotencyKey>>({
    vnpay: new IdempotencyKey(),
    paypal: new IdempotencyKey(),
  });
  const holdRef = useRef<{ expiresAt: string; serverTime: string } | null>(null);
  const paymentStatusRequestInFlight = useRef(false);
  const orderId = order?.orderId;
  useEffect(() => {
    if (!orderId) return;
    const controller = new AbortController();
    void bookingApi.getOrderCheckout(orderId, controller.signal).then((contact) => {
      if (!controller.signal.aborted) setBuyer({
        fullName: contact.buyerFullName ?? '', email: contact.buyerEmail ?? '', phone: contact.buyerPhone ?? '',
      });
    }).catch(() => { /* Keep the order visible if contact details are temporarily unavailable. */ });
    return () => controller.abort();
  }, [orderId]);

  useEffect(() => {
    if (!paypalReturn) return;
    if (paypalReturn.cancelled) {
      setNotice('Bạn đã hủy thanh toán tại PayPal. Hãy chọn phương thức thanh toán để tiếp tục.');
      setPaypalReturn(null);
    } else if (order) {
      if (isAwaitingVerification(order.status)) {
        setNotice('');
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
    setAutomaticCheckEnded(false);
    const startedAt = Date.now();
    let timer: number | undefined;
    const poll = async () => {
      if (controller.signal.aborted) return;
      if (Date.now() - startedAt >= 120_000) {
        setAutomaticCheckEnded(true);
        return;
      }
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
          setNotice(
            latest.status === 'Paid'
              ? 'Thanh toán đã được xác nhận.'
              : latest.status === 'LateSuccessRefundPending'
                ? 'Thanh toán đến muộn; hệ thống đang xử lý hoàn tiền.'
                : `Trạng thái đơn đã cập nhật: ${latest.status}.`
          );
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
      } else if (!controller.signal.aborted) {
        setAutomaticCheckEnded(true);
      }
    };

    timer = window.setTimeout(() => void poll(), 8_000);
    return () => {
      controller.abort();
      if (timer !== undefined) window.clearTimeout(timer);
    };
  }, [orderId, pollingPaymentStatus, pollCycle]);

  useEffect(() => {
    if (
      new URLSearchParams(location.search).get('step') === '4' &&
      order?.status === 'PendingPayment'
    )
      setPollingPaymentStatus(true);
  }, [location.search, order?.status]);

  useEffect(() => {
    if (!eventId || !showId) return;
    const abort = new AbortController();
    catalogApi
      .getPublicEvent(eventId, abort.signal)
      .then(async (event) => {
        const show = event.shows.find((candidate) => candidate.id === showId);
        let locationName = event.mode === 1 ? 'Sự kiện trực tuyến' : 'Địa điểm đang cập nhật';
        let locationAddress = '';
        if (event.venueId) {
          try {
            const venue =
              event.venueSnapshot ?? (await catalogApi.getVenue(event.venueId, abort.signal));
            locationName = venue.name;
            locationAddress = [venue.addressDetail, venue.ward, venue.district, venue.province]
              .filter(Boolean)
              .join(', ');
          } catch {
            /* Event and show details remain useful if venue lookup is unavailable. */
          }
        }
        if (!abort.signal.aborted && show)
          setEventContext({
            title: event.title,
            showTime: `${formatDateOnly(show.startAt)} · ${formatTimeOnly(show.startAt)} – ${formatTimeOnly(show.endAt)}`,
            locationName,
            locationAddress,
            imageUrl: mediaUrl(event.bannerMediaId || event.bannerMobileMediaId),
          });
      })
      .catch(() => {
        /* The payment flow remains usable if event metadata is unavailable. */
      });
    return () => abort.abort();
  }, [eventId, showId]);

  // Định giá lại lựa chọn từ đúng nguồn server dùng: inventory → ticket type → giá Catalog.
  // Không đọc được (mất sessionStorage, sự kiện không còn công khai…) thì báo thay vì đoán.
  const priceFromCatalog = useCallback(
    async (
      target: { showId: string; eventId: string },
      items: { inventoryUnitId: string | null; bucketId: string | null; quantity: number }[],
      signal: AbortSignal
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
          const seat = item.inventoryUnitId
            ? availability.seats.find((candidate) => candidate.id === item.inventoryUnitId)
            : undefined;
          const bucket = item.bucketId
            ? availability.buckets.find((candidate) => candidate.id === item.bucketId)
            : undefined;
          const ticketTypeId = seat?.ticketTypeId ?? bucket?.ticketTypeId;
          const ticket = ticketTypes.find((candidate) => candidate.id === ticketTypeId);
          if (!ticketTypeId || !ticket) continue;
          const row = groups.get(ticketTypeId) ?? {
            ticketTypeId,
            name: ticket.name,
            quantity: 0,
            unitPriceMinor: toMinor(ticket.price, event.currency),
            seats: [],
          };
          row.quantity += item.quantity;
          if (seat) row.seats.push(`${seat.rowLabel}${seat.seatNumber}`);
          groups.set(ticketTypeId, row);
        }
        setTicketLines([...groups.values()]);
        setPriced(
          priceSelection(
            items,
            availability,
            ticketTypes,
            (unitId) => {
              const seat = availability.seats.find((candidate) => candidate.id === unitId);
              return seat ? `${seat.rowLabel}${seat.seatNumber}` : unitId;
            },
            event.currency
          )
        );
        setPricing('ready');
      } catch {
        if (!signal.aborted) {
          setPriced(null);
          setPricing('unavailable');
          setNotice('Không tải được giá vé. Vui lòng quay lại sự kiện và chọn lại.');
        }
      }
    },
    []
  );

  /**
   * Nhánh chưa tạo order: kiểm tra hold rồi định giá lựa chọn.
   * Tách riêng để nhánh khôi phục đơn có thể quay lại đây khi con trỏ đơn không dùng được.
   */
  const continueWithHold = useCallback(
    (hold: HoldView, signal: AbortSignal) => {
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
        setLoad({
          phase: 'unavailable',
          message: 'Vui lòng chọn vé lại từ trang sự kiện để tiếp tục.',
        });
        return;
      }
      setLoad({ phase: 'ready' });
      setFeeQuote(null);
      setFeeQuoteError('');
      setFeeQuoteLoading(true);
      void bookingApi
        .getFeeQuote(hold.id, signal)
        .then((value) => {
          if (!signal.aborted) setFeeQuote(value);
        })
        .catch(() => {
          if (!signal.aborted) setFeeQuoteError('Chưa tải được thông tin phí. Vui lòng thử lại.');
        })
        .finally(() => {
          if (!signal.aborted) setFeeQuoteLoading(false);
        });
      if (pointer) {
        void priceFromCatalog(pointer, hold.items, signal);
      } else {
        setPriced(null);
        setPricing('unavailable');
        setNotice(
          'Không tìm thấy giá vé cho lựa chọn này. Vui lòng quay lại sự kiện và chọn vé để xem tổng tiền.'
        );
      }
    },
    [pointer, priceFromCatalog]
  );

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
  const restoreOrder = useCallback(
    (orderId: string, hold: HoldView | null, signal: AbortSignal) => {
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
              setLoad({
                phase: 'unavailable',
                message:
                  'Không tìm thấy đơn hàng vừa thanh toán. Vui lòng kiểm tra ví vé hoặc liên hệ ban tổ chức.',
              });
            }
            return;
          }
          setLoad({ phase: 'unavailable', message: restoreMessage(error), retryable: true });
        });
    },
    [continueWithHold]
  );

  // Hold là nguồn sự thật cho việc còn hạn hay không; client chỉ đếm ngược từ nó.
  useEffect(() => {
    if (!holdId) {
      setLoad({
        phase: 'unavailable',
        message: 'Thiếu mã giữ chỗ. Vui lòng chọn vé lại từ trang sự kiện.',
      });
      return;
    }
    const abort = new AbortController();
    setLoad({ phase: 'loading' });
    const stored = checkoutStorage.order();
    // PayPal có thể quay về sau khi hold đã được chuyển trạng thái hoặc hết hạn.
    // Ở màn xác minh, mã đơn mới là thứ cần tải; không chặn bởi GET /holds/{id}.
    if (
      ((paypalReturn && !paypalReturn.cancelled) ||
        new URLSearchParams(location.search).get('step') === '4') &&
      stored?.holdId === holdId
    ) {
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
  }, [holdId, reload, pointer, continueWithHold, restoreOrder, paypalReturn, location.search]);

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

  const countdownTone = expired
    ? 'text-red-300'
    : remainingMs <= 60_000
      ? 'text-red-300'
      : remainingMs <= 180_000
        ? 'text-amber-300'
        : 'text-accent';

  const submitOrder = useCallback(async () => {
    if (submitting) return;
    const validation = validateBuyer(buyer, termsAccepted);
    setErrors(validation);
    if (Object.keys(validation).length > 0) {
      const first = validation.fullName
        ? 'buyer-fullName'
        : validation.email
          ? 'buyer-email'
          : validation.phone
            ? 'buyer-phone'
            : 'checkout-terms';
      document.getElementById(first)?.focus();
      return;
    }
    if (!shownQuote || acceptedFeePolicyVersion === undefined || !acceptedCurrency) {
      setFormError(
        feeQuoteError || 'Chưa xác định được tổng phải trả. Vui lòng thử tải lại phiên giữ chỗ.'
      );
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
        if (
          changed.buyerTotalMinor === undefined ||
          changed.ticketSubtotalMinor === undefined ||
          changed.platformFeeMinor === undefined ||
          changed.vatOnFeeMinor === undefined ||
          changed.feeBearer === undefined ||
          changed.feePolicyVersion === undefined
        ) {
          setFormError(
            'Giá hoặc chính sách phí đã thay đổi. Vui lòng tải lại báo giá trước khi xác nhận.'
          );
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
  }, [
    acceptedCurrency,
    acceptedFeePolicyVersion,
    acceptedTotal,
    buyer,
    feeQuoteError,
    holdId,
    remainingMs,
    shownQuote,
    submitting,
    termsAccepted,
  ]);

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
          `Yêu cầu thanh toán PayPal cho đơn này đang ở trạng thái "${attempt.status}" nên không thể mở lại đường dẫn phê duyệt. Vui lòng kiểm tra trạng thái đơn.`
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
    [order, payingWith]
  );

  const cancelHold = useCallback(async () => {
    if (cancelling) return;
    setCancelling(true);
    try {
      await bookingApi.cancelHold(holdId);
      checkoutStorage.forgetHold();
      navigate(eventId ? `/event/${eventId}` : '/catalog', { replace: true });
    } catch (error: unknown) {
      setNotice(cancelMessage(error));
      setCancelling(false);
    }
  }, [cancelling, holdId, navigate, eventId]);

  const cancelOrder = useCallback(async () => {
    if (!order || order.status !== 'PendingPayment' || cancelling) return;
    setCancelling(true);
    setNotice('');
    try {
      await bookingApi.cancelOrder(order.orderId);
      checkoutStorage.forgetOrder();
      checkoutStorage.forgetHold();
      navigate(eventId ? `/event/${eventId}/booking` : '/catalog', {
        replace: true,
        state: showId ? { showId } : undefined,
      });
    } catch (error: unknown) {
      setNotice(cancelOrderMessage(error));
      try {
        const latest = await bookingApi.getOrder(order.orderId);
        setOrder(latest);
      } catch {
        /* Keep the current order visible; buyer can retry the idempotent cancellation. */
      }
    } finally {
      setCancelling(false);
    }
  }, [cancelling, navigate, order, eventId, showId]);

  const requestCancelHold = async () => {
    if (cancelling) return;
    if (
      await confirm({
        title: 'Hủy lượt giữ vé?',
        description: 'Lượt giữ vé sẽ kết thúc và ghế được mở bán lại cho người khác.',
        confirmLabel: 'Hủy lượt giữ vé',
        tone: 'danger',
      })
    )
      await cancelHold();
  };

  const requestCancelOrder = async () => {
    if (!order || order.status !== 'PendingPayment' || cancelling) return;
    if (
      await confirm({
        title: 'Hủy đơn hàng?',
        description:
          'Các vé trong đơn sẽ được mở bán lại. Nếu bạn đã thanh toán tại cổng, giao dịch vẫn cần được xác minh; hủy đơn không đồng nghĩa với xác nhận hoàn tiền.',
        confirmLabel: 'Hủy đơn hàng',
        tone: 'danger',
      })
    )
      await cancelOrder();
  };

  const refreshPaymentStatus = async () => {
    if (!orderId || refreshingPaymentStatus || paymentStatusRequestInFlight.current) return;
    paymentStatusRequestInFlight.current = true;
    setRefreshingPaymentStatus(true);
    setAutomaticCheckEnded(false);
    setPollCycle((value) => value + 1);
    try {
      const latest = await bookingApi.getOrder(orderId);
      setOrder(latest);
      setPollingPaymentStatus(isAwaitingVerification(latest.status));
      setNotice(
        latest.status === 'Paid'
          ? 'Thanh toán đã được xác nhận.'
          : `Trạng thái đơn: ${ORDER_STATUS_LABEL[latest.status] || latest.status}.`
      );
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

  const isStep4Return =
    checkoutQuery.get('step') === '4' ||
    Boolean(paypalReturn && !paypalReturn.cancelled);

  if (load.phase === 'loading' && isStep4Return)
    return (
      <main className="checkout-page mx-auto w-full max-w-page px-4 pb-14 pt-6 text-ink sm:pt-8">
        <div className="space-y-6">
          <CheckoutProgress activeStep={4} completed={false} />
          <section
            aria-label="Đang xác nhận thanh toán"
            className="flex min-w-0 flex-col items-center gap-5 py-6 sm:gap-6 sm:py-10"
          >
            <div className="relative grid h-20 w-20 place-items-center">
              <progress
                aria-hidden="true"
                className="checkout-spinner absolute h-[72px] w-[72px]"
              />
              <CreditCard
                className="h-[26px] w-[26px] text-[var(--checkout-supporting)]"
                aria-hidden="true"
              />
            </div>
            <p className="text-sm leading-[1.5] text-muted">
              {checkoutQuery.get('method') === 'organizer'
                ? 'Đang tải trạng thái xác nhận của ban tổ chức…'
                : 'Hệ thống đang chờ kết quả từ cổng thanh toán. Vé sẽ được cấp khi giao dịch được xác nhận.'}
            </p>
          </section>
        </div>
      </main>
    );

  if (load.phase === 'loading')
    return (
      <main className="page">
        <LoadingState label="Đang tải phiên giữ chỗ..." />
      </main>
    );

  if (load.phase === 'unavailable')
    return (
      <CheckoutResult
        title={load.retryable ? 'Tạm thời chưa tải được đơn hàng' : 'Phiên đặt vé không khả dụng'}
        description={load.message}
        onRetry={load.retryable ? () => setReload((value) => value + 1) : undefined}
        primaryLabel={pointer ? 'Chọn vé lại' : 'Mở ví vé'}
        primaryHref={eventId ? `/event/${eventId}/booking` : '/account/tickets'}
      />
    );

  if (
    order &&
    (order.status === 'Expired' ||
      (order.status === 'PendingPayment' &&
        remainingMs <= 0 &&
        !paypalReturn &&
        new URLSearchParams(location.search).get('step') !== '4' &&
        !pollingPaymentStatus))
  ) {
    return (
      <CheckoutResult
        title="Đơn hàng đã hết hạn"
        description="Đơn hàng không được hoàn tất trong thời gian quy định. Ghế đã được mở bán lại."
        notice="Nếu tài khoản đã bị trừ tiền, kiểm tra trạng thái với ban tổ chức."
        orderId={order.orderId}
        primaryLabel="Chọn vé lại"
        primaryHref={eventId ? `/event/${eventId}/booking` : '/catalog'}
      />
    );
  }
  if (order?.status === 'Cancelled')
    return (
      <CheckoutResult
        title="Đơn hàng đã được hủy"
        description="Đơn hàng này đã được hủy. Ghế đang giữ đã được mở bán lại."
        orderId={order.orderId}
        primaryLabel="Chọn vé lại"
        primaryHref={eventId ? `/event/${eventId}/booking` : '/catalog'}
      />
    );
  if (order?.status === 'LateSuccessRefundPending')
    return (
      <CheckoutResult
        title="Thanh toán đến muộn"
        description="Đơn hàng đã hết hạn trước khi thanh toán được xác nhận. Hệ thống đang xử lý hoàn tiền."
        orderId={order.orderId}
        notice="Vui lòng kiểm tra ví vé hoặc liên hệ ban tổ chức để được hỗ trợ."
      />
    );

  const eventHref = eventId ? `/event/${eventId}` : '/catalog';
  const eventTitle = order?.eventName || eventContext?.title || 'Sự kiện';
  const eventEndTime = order?.showEndAt ? formatTimeOnly(order.showEndAt) : eventContext?.showTime.split('–')[1]?.trim();
  const showTime = order?.showStartAt
    ? `${formatDateOnly(order.showStartAt)} · ${formatTimeOnly(order.showStartAt)}${eventEndTime ? ` – ${eventEndTime}` : ''}`
    : eventContext?.showTime || '';
  const locationName = order?.venueName || eventContext?.locationName || 'Địa điểm đang cập nhật';
  const locationAddress = order?.venueAddress || eventContext?.locationAddress || '';
  const summaryCurrency = order?.currency || shownQuote?.currency || priced?.currency;
  const summaryTotal = order?.buyerTotalMinor ?? shownQuote?.buyerTotalMinor ?? acceptedTotal;
  const summaryLines = order
    ? order.items.map((item) => ({
        ticketTypeId: item.ticketTypeId,
        name: item.ticketTypeName || 'Vé',
        quantity: item.quantity,
        unitPriceMinor: item.unitPriceMinor,
        seats: item.seats?.map((seat) => seat.seatLabel)
          ?? ticketLines.find((line) => line.ticketTypeId === item.ticketTypeId)?.seats ?? [],
      }))
    : ticketLines;
  const canPay = Boolean(order && isAwaitingVerification(order.status) && !expired);
  const paymentReturnProvider = checkoutQuery.get('provider');
  const isWaiting = Boolean(
    order &&
    isAwaitingVerification(order.status) &&
    (pollingPaymentStatus ||
      (paypalReturn && !paypalReturn.cancelled) ||
      checkoutQuery.get('step') === '4')
  );
  const isPaid = order?.status === 'Paid';
  const isResult = isPaid || isWaiting || Boolean(order && order.status !== 'PendingPayment');
  const paymentProvider =
    paypalReturn && !paypalReturn.cancelled
      ? 'PayPal'
      : paymentReturnProvider === 'vnpay'
        ? 'VNPay'
        : checkoutQuery.get('method') === 'organizer'
          ? 'Chuyển khoản cho ban tổ chức'
          : undefined;

  return (
    <main className="checkout-page mx-auto w-full max-w-page px-4 pb-14 pt-6 text-ink sm:pt-8">
      <div className="space-y-6">
        {!isResult && (
          <div className="flex min-h-10 items-center">
            {order && buyer.fullName ? (
              <button
                type="button"
                onClick={() => setShowInformationStep(true)}
                className="inline-flex min-h-10 items-center gap-2 text-sm text-muted hover:text-ink"
              >
                <ChevronLeft className="h-4 w-4" aria-hidden="true" />
                Thông tin nhận vé
              </button>
            ) : (
              <Link
                to={eventHref}
                state={showId ? { showId } : undefined}
                className="inline-flex min-h-10 items-center gap-2 text-sm text-muted hover:text-ink"
              >
                <ChevronLeft className="h-4 w-4" aria-hidden="true" />
                Quay lại chọn vé
              </Link>
            )}
          </div>
        )}
        <CheckoutProgress
          activeStep={isPaid && ticketsReady ? 5 : isPaid || isWaiting ? 4 : order && !showInformationStep ? 3 : 2}
          completed={isPaid && ticketsReady}
        />
        {!isResult && (
          <header className="flex flex-col justify-between gap-4 sm:flex-row sm:items-center">
            <div>
              <h1 className="text-[27px] font-bold tracking-tight sm:text-[32px]">
                {order && !showInformationStep ? 'Chọn cách thanh toán' : 'Thông tin nhận vé'}
              </h1>
              <p className="mt-1.5 text-sm text-muted">
                {order && !showInformationStep
                  ? 'Kiểm tra đơn hàng và chọn phương thức phù hợp.'
                  : 'Chỉ còn vài bước để đến với sự kiện bạn yêu thích.'}
              </p>
            </div>
            <div className="inline-flex shrink-0 items-center gap-3 self-start py-1">
              <Clock3 className="h-5 w-5 text-accent" aria-hidden="true" />
              <span className="text-sm text-muted">Giữ vé còn</span>
              <span
                role="timer"
                aria-live="off"
                className={`text-xl font-bold tabular-nums ${countdownTone}`}
              >
                {expired ? '00:00' : formatRemaining(remainingMs)}
              </span>
            </div>
          </header>
        )}
        {expired && !isResult && (
          <p role="alert" className="border-l-2 border-red-400 py-1 pl-3 text-sm text-red-300">
            Thời gian giữ vé đã hết. Ghế không còn được giữ — vui lòng chọn vé lại.
          </p>
        )}
        {!order && (
          <details className="border-y border-[var(--checkout-line)] py-3 lg:hidden">
            <summary className="cursor-pointer text-sm font-semibold">
              {summaryLines.reduce((sum, line) => sum + line.quantity, 0)} vé ·{' '}
              {formatMinor(summaryTotal, summaryCurrency)}
              <span className="ml-2 text-muted">Xem đơn hàng</span>
            </summary>
            <p className="mt-3 text-sm text-muted">{eventTitle}</p>
            {summaryLines.map((line) => (
              <p key={line.ticketTypeId} className="mt-2 text-sm">
                {line.name} × {line.quantity}
                {line.seats.length > 0 && ` · Ghế ${line.seats.join(', ')}`}
              </p>
            ))}
          </details>
        )}
        <div
          className={`grid items-start gap-6 ${isPaid ? '' : 'lg:grid-cols-[minmax(0,1fr)_384px]'}`}
        >
          {isPaid && order ? (
            <PaidTicketReceipt
              order={order}
              eventTitle={eventTitle}
              showTime={showTime}
              locationName={locationName}
              locationAddress={locationAddress}
              ticketName={summaryLines[0]?.name}
              onReady={setTicketsReady}
            />
          ) : isWaiting ? (
            <PendingPayment
              refreshing={refreshingPaymentStatus}
              automatic={!automaticCheckEnded}
              onRefresh={() => void refreshPaymentStatus()}
              notice={notice}
              organizer={
                order && (paymentMethod === 'organizer' || checkoutQuery.get('method') === 'organizer')
                  ? {
                      orderId: order.orderId,
                      reference: order.orderId.slice(0, 8).toUpperCase(),
                      deadline: formatDeadline(order.expiresAt),
                      remaining: expired ? '00:00' : formatRemaining(remainingMs),
                      amount: formatMinor(order.buyerTotalMinor, order.currency),
                    }
                  : undefined
              }
            />
          ) : !order || showInformationStep ? (
            <section className="py-1">
              <div className="mb-6">
                <h2 className="text-xl font-semibold text-ink">Vé sẽ được gửi cho ai?</h2>
                <p className="mt-1 text-sm text-muted">Các trường có dấu * là bắt buộc.</p>
              </div>
              {order && (
                <p className="mb-5 border-l-2 border-[var(--checkout-line)] py-1 pl-3 text-sm text-muted">
                  Thông tin nhận vé đã được lưu cùng đơn hàng.
                </p>
              )}

              <form
                className="space-y-5"
                noValidate
                aria-label="Thông tin nhận vé"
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
                  onChange={(value) => {
                    setBuyer((state) => ({ ...state, fullName: value }));
                    setErrors((current) => ({ ...current, fullName: undefined }));
                  }}
                  onBlur={() =>
                    setErrors((current) => ({
                      ...current,
                      fullName: validateBuyer(buyer, termsAccepted).fullName,
                    }))
                  }
                  placeholder="Nguyễn Văn A"
                  autoComplete="name"
                  helper="Tên người nhận vé."
                  disabled={Boolean(order)}
                />
                <div className="grid gap-5">
                  <Field
                    id="buyer-email"
                    label="Email nhận vé"
                    type="email"
                    value={buyer.email}
                    error={errors.email}
                    onChange={(value) => {
                      setBuyer((state) => ({ ...state, email: value }));
                      setErrors((current) => ({ ...current, email: undefined }));
                    }}
                    onBlur={() =>
                      setErrors((current) => ({
                        ...current,
                        email: validateBuyer(buyer, termsAccepted).email,
                      }))
                    }
                    placeholder="ban@email.com"
                    autoComplete="email"
                    inputMode="email"
                    helper="Vé điện tử sẽ được gửi tới email này."
                    disabled={Boolean(order)}
                  />
                  <Field
                    id="buyer-phone"
                    label="Số điện thoại"
                    type="tel"
                    value={buyer.phone}
                    error={errors.phone}
                    onChange={(value) => {
                      setBuyer((state) => ({ ...state, phone: value }));
                      setErrors((current) => ({ ...current, phone: undefined }));
                    }}
                    onBlur={() =>
                      setErrors((current) => ({
                        ...current,
                        phone: validateBuyer(buyer, termsAccepted).phone,
                      }))
                    }
                    placeholder="09xx xxx xxx"
                    autoComplete="tel"
                    inputMode="tel"
                    helper="Ban tổ chức dùng số này để liên hệ khi cần."
                    disabled={Boolean(order)}
                  />
                </div>

                <label
                  htmlFor="checkout-terms"
                  className="flex min-h-12 cursor-pointer items-start gap-3 py-2 text-sm text-muted"
                >
                  <input
                    id="checkout-terms"
                    type="checkbox"
                    required
                    disabled={Boolean(order)}
                    aria-invalid={errors.terms ? true : undefined}
                    aria-describedby={
                      errors.terms
                        ? 'checkout-terms-error'
                        : !termsAccepted
                          ? 'checkout-terms-help'
                          : undefined
                    }
                    className="h-5 w-5 shrink-0 accent-accent"
                    checked={termsAccepted}
                    onChange={(event) => {
                      const accepted = event.target.checked;
                      setTermsAccepted(accepted);
                      setErrors((current) => ({
                        ...current,
                        terms: accepted ? undefined : validateBuyer(buyer, accepted).terms,
                      }));
                    }}
                  />
                  <span>
                    Tôi đồng ý với{' '}
                    <Link
                      to="/terms"
                      target="_blank"
                      rel="noreferrer"
                      className="font-semibold text-accent underline underline-offset-2 hover:text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
                    >
                      Điều khoản mua vé
                    </Link>
                    .
                  </span>
                </label>
                {!termsAccepted && !errors.terms && !order && (
                  <p id="checkout-terms-help" className="text-sm text-muted">
                    Đánh dấu đồng ý điều khoản để tiếp tục thanh toán.
                  </p>
                )}
                {errors.terms && (
                  <p id="checkout-terms-error" role="alert" className="text-sm text-red-400">
                    {errors.terms}
                  </p>
                )}

                {pendingPrice && (
                  <div
                    role="alert"
                    className="border-l-2 border-amber-400 py-1 pl-3 text-sm text-amber-200"
                  >
                    Giá vé hoặc phí đã thay đổi. Báo giá mới: vé{' '}
                    <strong className="tabular-nums">
                      {formatMinor(pendingPrice.ticketSubtotalMinor, pendingPrice.currency)}
                    </strong>
                    , tổng phải trả{' '}
                    <strong className="tabular-nums">
                      {formatMinor(pendingPrice.buyerTotalMinor, pendingPrice.currency)}
                    </strong>
                    . Hãy xác nhận lại.
                  </div>
                )}
                {feeQuoteError && (
                  <p role="alert" className="text-sm text-red-400">
                    {feeQuoteError}
                  </p>
                )}
                {formError && (
                  <p role="alert" className="text-sm text-red-400">
                    {formError}
                  </p>
                )}

                <button
                  type="submit"
                  disabled={order ? expired : submitting || expired || !shownQuote || !termsAccepted}
                  className="min-h-[52px] w-full rounded-lg bg-accent px-5 text-base font-extrabold text-black transition-[filter] hover:brightness-110 active:brightness-95 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-not-allowed disabled:bg-[#1b2026] disabled:text-[#7d8793] disabled:opacity-100"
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
                    : shownQuote
                      ? 'Thông tin vé sẽ được gửi tới email sau khi thanh toán thành công.'
                      : feeQuoteLoading
                        ? 'Đang tải tổng thanh toán để bạn kiểm tra.'
                        : feeQuoteError ||
                          'Chưa xác định được tổng thanh toán. Vui lòng tải lại trang để thử lại.'}
                </p>
                <div className="text-center">
                  <button
                    type="button"
                    onClick={() => {
                      if (order) void requestCancelOrder();
                      else void requestCancelHold();
                    }}
                    disabled={cancelling || expired}
                    className="min-h-11 px-2 text-sm font-semibold text-muted underline underline-offset-4 hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-50"
                  >
                    {cancelling
                      ? 'Đang hủy...'
                      : order
                        ? 'Hủy đơn hàng'
                        : 'Hủy và quay lại chọn vé'}
                  </button>
                </div>
              </form>
            </section>
          ) : (
            <section className="py-1">
              <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[var(--checkout-line)] pb-5 text-sm">
                <p className="text-muted">
                  Mã đơn{' '}
                  <span title={order.orderId} className="font-medium text-ink">
                    #{order.orderId.slice(0, 8).toUpperCase()}
                  </span>
                </p>
                <span className="text-xs font-semibold text-amber-300">
                  {ORDER_STATUS_LABEL[order.status]}
                </span>
              </div>
              {notice && (
                <p
                  role="alert"
                  className="mt-4 border-l-2 border-amber-400 py-1 pl-3 text-sm text-amber-300"
                >
                  {notice}
                </p>
              )}
              {pollingPaymentStatus && (
                <div className="mt-3 flex flex-wrap items-center justify-between gap-3 border-l-2 border-amber-400 py-1 pl-3 text-sm text-amber-200">
                  <p role="status">
                    Đơn hàng đang chờ máy chủ xác nhận. Hãy kiểm tra trạng thái trước khi thử thanh
                    toán lại.
                  </p>
                  <button
                    type="button"
                    disabled={refreshingPaymentStatus}
                    onClick={() => void refreshPaymentStatus()}
                    className="min-h-10 rounded-lg border border-amber-300/30 px-3 font-semibold disabled:opacity-60"
                  >
                    {refreshingPaymentStatus ? 'Đang kiểm tra…' : 'Kiểm tra trạng thái'}
                  </button>
                </div>
              )}

              <fieldset
                className="mt-6 divide-y divide-[var(--checkout-line)] border-y border-[var(--checkout-line)]"
                disabled={!canPay || pollingPaymentStatus || payingWith !== null}
              >
                <legend className="mb-4 text-xl font-semibold text-ink">
                  Phương thức thanh toán
                </legend>
                <PaymentMethodOption
                  value="vnpay"
                  selected={paymentMethod === 'vnpay'}
                  onSelect={setPaymentMethod}
                  icon={<QrCode className="h-5 w-5" aria-hidden="true" />}
                  title="VNPay"
                  description="Quét mã QR hoặc thanh toán bằng thẻ ATM nội địa, Internet Banking."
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
                  title="Thanh toán với ban tổ chức"
                  description="Chuyển khoản trực tiếp cho ban tổ chức; vé phát hành khi họ xác nhận tiền đến."
                />
              </fieldset>

              {canPay && paymentMethod === 'organizer' && (
                <OrganizerTransfer orderId={order.orderId} deadline={formatDeadline(order.expiresAt)} />
              )}
              {canPay && paymentMethod !== 'organizer' && (
                <p className="mt-5 flex items-start gap-3 text-[13px] leading-5 text-[var(--checkout-supporting)]">
                  <LockKeyhole className="mt-0.5 h-5 w-5 shrink-0 text-accent" aria-hidden="true" />
                  <span>
                    {`Bạn sẽ chuyển đến ${paymentMethod === 'paypal' ? 'PayPal' : 'VNPay'} để thanh toán an toàn, sau đó quay lại đây để nhận vé.`}
                  </span>
                </p>
              )}
              {canPay && (
                <button
                  type="button"
                  disabled={payingWith !== null || pollingPaymentStatus}
                  onClick={() => {
                    if (paymentMethod === 'vnpay' || paymentMethod === 'paypal')
                      void startPayment(paymentMethod);
                    else {
                      setNotice('');
                      // Giữ lựa chọn trên URL để tải lại trang vẫn hiện đúng màn chờ ban tổ chức.
                      const next = new URLSearchParams(location.search);
                      next.set('step', '4');
                      next.set('method', 'organizer');
                      navigate({ search: `?${next.toString()}` }, { replace: true });
                      setPollingPaymentStatus(true);
                    }
                  }}
                  className="mt-5 inline-flex min-h-[52px] w-full items-center justify-center gap-3 rounded-lg bg-accent px-5 text-base font-extrabold text-black transition-[filter] hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-60"
                >
                  {paymentMethod === 'organizer' ? (
                    <Check className="h-5 w-5" aria-hidden="true" />
                  ) : (
                    <LockKeyhole className="h-5 w-5" aria-hidden="true" />
                  )}
                  {payingWith === 'vnpay'
                    ? 'Đang chuyển tới VNPay...'
                    : payingWith === 'paypal'
                      ? 'Đang chuyển tới PayPal...'
                      : paymentMethod === 'organizer'
                        ? 'Tôi đã chuyển khoản'
                        : `Thanh toán ${formatMinor(order.buyerTotalMinor, order.currency)} qua ${paymentMethod === 'vnpay' ? 'VNPay' : 'PayPal'}`}
                </button>
              )}
              <p className="mt-4 text-center text-sm text-muted">
                {paymentMethod === 'organizer'
                  ? 'Bấm sau khi chuyển xong. Vé phát hành ngay khi ban tổ chức xác nhận tiền đến.'
                  : 'Chỉ thanh toán một lần. Kết quả được xác nhận tự động.'}
              </p>
              {order.status === 'PendingPayment' && (
                // Tách khỏi nút thanh toán bằng đường chia để không bấm nhầm.
                <div className="mt-8 flex flex-wrap items-center justify-between gap-3 border-t border-[var(--checkout-line)] pt-5">
                  <p className="text-[13px] text-muted">Đổi ý? Hủy đơn để trả chỗ cho người khác.</p>
                  <button
                    type="button"
                    disabled={cancelling || payingWith !== null || pollingPaymentStatus}
                    onClick={() => void requestCancelOrder()}
                    className="min-h-11 rounded-lg px-3 text-sm font-semibold text-red-300 transition-colors hover:bg-red-500/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-50"
                  >
                    {cancelling ? 'Đang hủy đơn…' : 'Hủy đơn hàng'}
                  </button>
                </div>
              )}
            </section>
          )}

          {!isPaid && (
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
              pricingMessage={
                pricing === 'loading' ? 'Đang xác định giá vé…' : 'Chưa xác định được giá vé.'
              }
              eTicketNotice={!order || showInformationStep}
              pending={isWaiting}
              orderId={order?.orderId}
              provider={paymentProvider}
            />
          )}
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
  onReady,
}: {
  order: OrderView;
  eventTitle: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
  ticketName?: string;
  onReady: (ready: boolean) => void;
}) {
  const [tickets, setTickets] = useState<TicketView[]>([]);
  const [qr, setQr] = useState<TicketQr | null>(null);
  const [receipt, setReceipt] = useState<OrderReceiptView | null>(null);
  const [confirmedProvider, setConfirmedProvider] = useState<string | null>(null);
  const [phase, setPhase] = useState<'loading' | 'ready' | 'pending' | 'error'>('loading');
  const [attempt, setAttempt] = useState(0);
  const [selectedTicket, setSelectedTicket] = useState(0);
  // QR che mặc định; tự che lại khi rời trang để không bị chụp lén lúc để máy trên bàn.
  const [qrRevealed, setQrRevealed] = useState(false);
  const expectedTicketCount = order.items.reduce((sum, item) => sum + item.quantity, 0);

  useEffect(() => {
    const controller = new AbortController();
    setPhase('loading');
    setTickets([]);
    setQr(null);
    setReceipt(null);
    setConfirmedProvider(null);
    void paymentApi.getOrderConfirmation(order.orderId, controller.signal)
      .then((value) => { if (!controller.signal.aborted) setConfirmedProvider(value.paymentProvider); })
      .catch(() => { /* Display an unavailable method until settlement data can be read. */ });

    void bookingApi
      .getOrderReceipt(order.orderId, controller.signal)
      .then((value) => {
        if (!controller.signal.aborted) setReceipt(value);
      })
      .catch(() => {
        /* Receipt details stay optional; the ticket and order remain visible. */
      });

    void (async () => {
      try {
        let issued: TicketView[] = [];
        const delays = [0, 2_000, 5_000, 10_000];
        for (const delay of delays) {
          if (delay > 0) await waitFor(delay, controller.signal);
          if (controller.signal.aborted) return;
          let cursor: string | null | undefined;
          const seen = new Set<string>();
          issued = [];
          do {
            const page = await ticketApi.list(controller.signal, cursor, 100);
            issued.push(
              ...page.items.filter(
                (ticket) => ticket.orderId === order.orderId && ticket.status === 'Issued'
              )
            );
            cursor = page.hasMore ? page.nextCursor : null;
            if (cursor && seen.has(cursor)) break;
            if (cursor) seen.add(cursor);
          } while (cursor && !controller.signal.aborted);
          if (issued.length > 0) break;
        }
        if (controller.signal.aborted) return;
        setTickets(issued);
        if (issued.length === 0) {
          setPhase('pending');
          return;
        }
        const ticketQr = await ticketApi.qr(
          issued[Math.min(selectedTicket, issued.length - 1)].ticketId,
          controller.signal
        );
        if (controller.signal.aborted) return;
        setQr(ticketQr);
        setPhase('ready');
      } catch {
        if (!controller.signal.aborted) setPhase('error');
      }
    })();

    return () => controller.abort();
  }, [attempt, order.orderId, selectedTicket]);

  useEffect(() => {
    if (!qr) return;
    const delay = Math.max(0, Date.parse(qr.expiresAt) - Date.now() - 15_000);
    if (!Number.isFinite(delay)) return;
    const timer = window.setTimeout(
      () => setAttempt((value) => value + 1),
      Math.max(1000, Math.min(delay, 2_147_483_647))
    );
    return () => window.clearTimeout(timer);
  }, [qr]);

  useEffect(() => {
    const hide = () => { if (document.hidden) setQrRevealed(false); };
    document.addEventListener('visibilitychange', hide);
    return () => document.removeEventListener('visibilitychange', hide);
  }, []);

  const ticket = tickets[Math.min(selectedTicket, tickets.length - 1)];
  useEffect(() => { onReady(phase === 'ready' && tickets.length >= expectedTicketCount); }, [phase, tickets.length, expectedTicketCount, onReady]);
  const email = receipt?.buyerEmail || 'email nhận vé đã cung cấp';
  const orderCode = order.orderId.slice(0, 8).toUpperCase();

  return (
    <section className="min-w-0 space-y-6">
      <header className="flex items-center gap-4">
        <span className="grid h-[52px] w-[52px] shrink-0 place-items-center rounded-full bg-[var(--checkout-soft)] text-accent">
          <Check className="h-7 w-7" aria-hidden="true" />
        </span>
        <div>
          <h1 className="text-[25px] font-bold sm:text-[32px]">
            {phase === 'ready' ? 'Vé của bạn đã sẵn sàng!' : 'Thanh toán đã được xác nhận'}
          </h1>
          <p className="mt-1 text-sm text-muted">Thanh toán thành công · Đơn #{orderCode}</p>
        </div>
      </header>
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_336px]">
        <div className="min-w-0 space-y-5">
          {phase === 'ready' && tickets.length < expectedTicketCount && (
            <p
              role="status"
              className="checkout-no-print rounded-lg border border-border p-4 text-sm text-muted"
            >
              Đã có {tickets.length}/{expectedTicketCount} vé. Các vé còn lại đang được phát hành.{' '}
              <button
                type="button"
                onClick={() => setAttempt((value) => value + 1)}
                className="min-h-12 font-semibold text-accent underline"
              >
                Kiểm tra vé
              </button>
            </p>
          )}
          {tickets.length > 1 && (
            <div className="checkout-no-print flex flex-wrap items-center gap-3 text-sm">
              <label htmlFor="checkout-ticket">Chọn vé</label>
              <select
                id="checkout-ticket"
                value={selectedTicket}
                onChange={(e) => setSelectedTicket(Number(e.target.value))}
                className="min-h-12 max-w-full rounded-lg border border-border bg-surface px-3 text-base"
              >
                {tickets.map((item, index) => (
                  <option key={item.ticketId} value={index}>
                    Vé {index + 1}
                    {item.seatLabel ? ` · ${item.seatLabel}` : ''}
                  </option>
                ))}
              </select>
            </div>
          )}
          <TicketPaperCard
            className="checkout-ticket-paper"
            eyebrow="VÉ ĐIỆN TỬ"
            indexLabel={`${String(selectedTicket + 1).padStart(2, '0')} / ${String(tickets.length || expectedTicketCount).padStart(2, '0')}`}
            title={eventTitle}
            showTime={showTime || 'Thời gian đang cập nhật'}
            venueName={locationName}
            venueAddress={locationAddress || undefined}
            facts={[
              // seatLabel null nghĩa là vé không có snapshot ghế: không vẽ ô "Ghế —" vô nghĩa.
              ...(ticket?.seatLabel ? [{ label: 'Ghế', value: ticket.seatLabel, large: true }] : []),
              {
                label: 'Hạng vé',
                value:
                  order.items.find((item) => item.orderItemId === ticket?.orderItemId)?.ticketTypeName
                || (order.items.length === 1 ? ticketName || order.items[0]?.ticketTypeName || 'Vé điện tử' : 'Thông tin hạng vé chưa khả dụng'),
              },
            ]}
            holder={{ label: 'Người nhận vé', value: receipt?.buyerFullName || 'Người mua vé' }}
            qr={
              <>
                {phase === 'ready' && qr ? (
                  <QrReveal
                    revealed={qrRevealed}
                    onReveal={() => setQrRevealed(true)}
                    onHide={() => setQrRevealed(false)}
                    labels={{ reveal: 'Chạm để hiện mã QR', hide: 'Ẩn mã' }}
                  >
                    <div className="bg-white p-4" role="img" aria-label={`Mã QR vé ${eventTitle}`}>
                      <QRCodeCanvas value={qr.token} size={184} marginSize={1} />
                    </div>
                  </QrReveal>
                ) : phase === 'loading' ? (
                  <p role="status" className="grid h-[216px] place-items-center text-sm text-[var(--paper-muted)]">
                    Đang tải vé…
                  </p>
                ) : (
                  <div className="flex min-h-[216px] flex-col items-center justify-center gap-3 text-sm">
                    <QrCode className="h-8 w-8" aria-hidden="true" />
                    <p>{phase === 'pending' ? 'Đã thanh toán, đang chuẩn bị vé' : 'Chưa tải được mã QR'}</p>
                    <button
                      type="button"
                      onClick={() => setAttempt((value) => value + 1)}
                      className="min-h-12 px-4 font-semibold underline"
                    >
                      Kiểm tra vé
                    </button>
                  </div>
                )}
                {ticket && (
                  <p className="font-mono text-xs text-[var(--paper-muted)]">
                    {orderCode} · {ticket.seatLabel || 'Vé điện tử'}
                  </p>
                )}
                <p className="text-[13px] font-semibold">Quét mã tại cổng soát vé</p>
                <p className="text-xs text-[var(--paper-muted)]">
                  {qrRevealed ? 'Mã tự ẩn khi bạn rời trang.' : 'Mã QR được ẩn để tránh bị chụp lén.'}
                </p>
              </>
            }
            footer={`${order.items.length === 1 ? ticketName || order.items[0]?.ticketTypeName || 'Vé điện tử' : 'Vé điện tử'} · ${expectedTicketCount} vé trong đơn`}
          />
          <div className="checkout-no-print grid gap-3 sm:grid-cols-2">
            <button
              type="button"
              disabled={phase !== 'ready'}
              onClick={() => {
                // Bản in/PDF cần mã QR: hiện mã rồi mới mở hộp thoại in.
                setQrRevealed(true);
                window.requestAnimationFrame(() => window.requestAnimationFrame(() => window.print()));
              }}
              title="Chọn Lưu thành PDF trong hộp thoại in; mã QR có thời hạn"
              className="inline-flex min-h-[52px] items-center justify-center gap-2.5 rounded-lg bg-accent px-4 text-sm font-semibold text-black disabled:cursor-not-allowed disabled:opacity-50"
            >
              <Download className="h-5 w-5" aria-hidden="true" />
              Tải vé PDF
            </button>
            <Link
              to="/account/tickets"
              className="inline-flex min-h-[52px] items-center justify-center gap-2.5 rounded-lg border border-[var(--checkout-control)] bg-transparent px-4 text-sm font-semibold"
            >
              <Ticket className="h-5 w-5" aria-hidden="true" />
              Mở ví vé
            </Link>
          </div>
          <div className="checkout-no-print space-y-2">
            <p className="break-words text-[13px] text-muted">Email nhận vé: {email}</p>
            <div className="flex flex-wrap gap-x-5">
              <button
                type="button"
                disabled={!order.showStartAt}
                onClick={() =>
                  downloadCalendarEvent(eventTitle, order.showStartAt!, locationName, order.orderId)
                }
                className="inline-flex min-h-12 items-center gap-2 text-[13px] disabled:opacity-50"
              >
                <CalendarPlus className="h-[18px] w-[18px]" aria-hidden="true" />
                Thêm vào lịch
              </button>
              <button
                type="button"
                disabled
                title="Gửi lại email hiện chưa khả dụng"
                className="inline-flex min-h-12 items-center gap-2 text-[13px] disabled:cursor-not-allowed disabled:opacity-50"
              >
                <Mail className="h-[18px] w-[18px]" aria-hidden="true" />
                Gửi lại email
              </button>
            </div>
          </div>
          <p className="checkout-no-print flex items-start gap-2.5 text-[13px] leading-5 text-[var(--checkout-supporting)]">
            <ShieldCheck className="h-5 w-5 shrink-0 text-accent" aria-hidden="true" />
            Xuất trình mã QR khi vào cổng. Không chia sẻ ảnh vé công khai. Mở ví vé để lấy mã mới
            khi cần.
          </p>
        </div>
        <aside
          aria-label="Chi tiết thanh toán"
          className="checkout-no-print space-y-[18px] border-t border-[var(--checkout-line)] pt-6"
        >
          <h2 className="text-xl font-semibold">Chi tiết thanh toán</h2>
          <dl className="space-y-4 text-sm">
            <ReceiptRow label="Mã đơn hàng" value={`#${orderCode}`} />
            <ReceiptRow label="Trạng thái" value="Đã thanh toán" />
            <ReceiptRow label="Phương thức" value={paymentProviderLabel(confirmedProvider)} />
          </dl>
          <div className="border-t border-[var(--checkout-line)] pt-[18px]">
            <p className="text-[13px] text-muted">Tổng đã thanh toán</p>
            <p className="mt-1 text-3xl font-bold tabular-nums">
              {formatMinor(order.buyerTotalMinor, order.currency)}
            </p>
          </div>
          <p className="text-[13px] leading-5 text-muted">
            Chưa thấy email? Kiểm tra thư rác hoặc mở ví vé để xem vé đã cấp.
          </p>
          <p className="border-t border-[var(--checkout-line)] pt-[18px] text-[13px] leading-5 text-muted">
            Cần hỗ trợ? Cung cấp mã đơn hàng cho ban tổ chức.
          </p>
        </aside>
      </div>
      <Link
        to="/catalog"
        className="checkout-no-print inline-flex min-h-12 items-center text-sm text-muted"
      >
        ← Khám phá thêm sự kiện
      </Link>
    </section>
  );
}

/** Tên phương thức theo provider của lần thanh toán đã xác nhận. */
function paymentProviderLabel(provider: string | null): string {
  switch (provider) {
    case 'BankTransfer':
      return 'Chuyển khoản · ban tổ chức xác nhận';
    case 'Cash':
      return 'Tiền mặt · ban tổ chức xác nhận';
    case null:
    case '':
      return 'Chưa có thông tin';
    default:
      return provider;
  }
}

/** Giờ hết hạn giữ chỗ theo giờ máy người mua, kèm ngày nếu không phải hôm nay. */
function formatDeadline(iso: string): string {
  const date = new Date(iso);
  if (!Number.isFinite(date.getTime())) return 'hạn giữ chỗ';
  const time = new Intl.DateTimeFormat('vi-VN', { hour: '2-digit', minute: '2-digit' }).format(date);
  const sameDay = date.toDateString() === new Date().toDateString();
  return sameDay ? `${time} hôm nay` : `${time} ngày ${new Intl.DateTimeFormat('vi-VN', { day: '2-digit', month: '2-digit' }).format(date)}`;
}

function ReceiptRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-start justify-between gap-3">
      <dt className="shrink-0 text-muted">{label}</dt>
      <dd className="break-all text-right font-medium text-ink">{value}</dd>
    </div>
  );
}

function downloadCalendarEvent(title: string, startsAt: string, location: string, orderId: string) {
  const escape = (value: string) =>
    value.replace(/\\/g, '\\\\').replace(/\n/g, '\\n').replace(/,/g, '\\,').replace(/;/g, '\\;');
  const start = new Date(startsAt);
  if (!Number.isFinite(start.getTime())) return;
  const date = start
    .toISOString()
    .replace(/[-:]/g, '')
    .replace(/\.\d{3}Z$/, 'Z');
  const content = [
    'BEGIN:VCALENDAR',
    'VERSION:2.0',
    'PRODID:-//Ticketing//Checkout//VI',
    'BEGIN:VEVENT',
    `UID:${orderId}@ticketing`,
    `DTSTAMP:${new Date()
      .toISOString()
      .replace(/[-:]/g, '')
      .replace(/\.\d{3}Z$/, 'Z')}`,
    `DTSTART:${date}`,
    `SUMMARY:${escape(title)}`,
    `LOCATION:${escape(location)}`,
    'END:VEVENT',
    'END:VCALENDAR',
    '',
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
  const descriptionId =
    [helper && `${id}-help`, error && `${id}-error`].filter(Boolean).join(' ') || undefined;
  return (
    <div>
      <label htmlFor={id} className="block text-sm font-semibold text-ink">
        {label}
        <span aria-hidden="true" className="text-red-400">
          {' '}
          *
        </span>
        <span className="sr-only"> (bắt buộc)</span>
      </label>
      {helper && (
        <p id={`${id}-help`} className="mt-2 text-[13px] text-muted">
          {helper}
        </p>
      )}
      <div className="relative mt-2">
        {icon && (
          <span className="pointer-events-none absolute inset-y-0 left-4 flex items-center text-muted">
            {icon}
          </span>
        )}
        <input
          id={id}
          name={id}
          type={type}
          autoCapitalize={type === 'email' ? 'none' : undefined}
          spellCheck={type === 'email' ? false : undefined}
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
          className={`min-h-[52px] w-full scroll-mt-32 rounded-lg border ${error ? 'border-red-300' : 'border-[var(--checkout-control)]'} bg-[var(--checkout-inset)] py-3 pr-4 text-base text-ink outline-none placeholder:text-muted focus-visible:border-accent focus-visible:ring-2 focus-visible:ring-accent disabled:cursor-not-allowed disabled:opacity-70 ${icon ? 'pl-12' : 'pl-4'}`}
        />
      </div>
      {error && (
        <p id={`${id}-error`} role="alert" className="mt-1 text-sm text-red-400">
          {error}
        </p>
      )}
    </div>
  );
}

function CheckoutProgress({
  activeStep,
  completed = false,
}: {
  activeStep: 2 | 3 | 4 | 5;
  completed?: boolean;
}) {
  const steps = ['Chọn vé', 'Thông tin', 'Thanh toán', 'Xác nhận', 'Nhận vé'];
  return (
    <nav aria-label="Tiến trình đặt vé" className="py-1">
      <ol className="flex items-start gap-1.5 sm:items-center sm:gap-3">
        {steps.map((label, index) => {
          const step = index + 1;
          const complete = step < activeStep || completed;
          const active = step === activeStep;
          return (
            <li
              key={label}
              aria-current={active ? 'step' : undefined}
              className="flex min-w-0 flex-1 items-center gap-3 last:sm:flex-none"
            >
              <div className="flex min-w-0 flex-1 flex-col items-center gap-1.5 sm:flex-none sm:flex-row sm:gap-2">
                <span
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-full border text-xs font-semibold ${complete ? 'border-accent bg-accent text-black' : active ? 'border-accent text-accent' : 'border-[var(--checkout-control)] text-muted'}`}
                >
                  {complete ? <Check className="h-4 w-4" aria-hidden="true" /> : step}
                </span>
                <span
                  className={`text-center text-[10px] sm:text-[13px] ${complete || active ? 'text-ink' : 'text-muted'}`}
                >
                  {label}
                  <span className="sr-only">
                    {complete ? ' (hoàn tất)' : active ? ' (hiện tại)' : ''}
                  </span>
                </span>
              </div>
              {step < steps.length && (
                <span
                  className={`hidden h-px flex-1 sm:block ${complete ? 'bg-accent' : 'bg-[var(--checkout-line)]'}`}
                  aria-hidden="true"
                />
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}

type OrganizerWait = {
  orderId: string;
  reference: string;
  deadline: string;
  remaining: string;
  amount: string;
};

function PendingPayment({
  refreshing,
  automatic,
  onRefresh,
  notice,
  organizer,
}: {
  refreshing: boolean;
  automatic: boolean;
  onRefresh: () => void;
  notice: string;
  /** Có giá trị khi buyer chọn "Thanh toán với ban tổ chức": chờ người, không chờ cổng thanh toán. */
  organizer?: OrganizerWait;
}) {
  const [showTransfer, setShowTransfer] = useState(false);
  const steps: { title: string; description: string; Icon: typeof Check; state: 'done' | 'current' | 'future' }[] =
    organizer
      ? [
          { title: 'Đơn hàng đã tạo', description: 'Đã giữ vé cho bạn', Icon: Check, state: 'done' },
          {
            title: 'Bạn báo đã chuyển khoản',
            description: `${organizer.amount} · nội dung ${organizer.reference}`,
            Icon: Check,
            state: 'done',
          },
          {
            title: 'Ban tổ chức xác nhận tiền đến',
            description: 'Đang chờ · vé được phát hành ngay sau đó',
            Icon: Clock3,
            state: 'current',
          },
        ]
      : [
          { title: 'Đơn hàng đã tạo', description: 'Đã ghi nhận thông tin đặt vé', Icon: Check, state: 'done' },
          { title: 'Xác nhận thanh toán', description: 'Đang chờ kết quả giao dịch', Icon: Clock3, state: 'current' },
          { title: 'Phát hành vé điện tử', description: 'Sau khi thanh toán được xác nhận', Icon: Ticket, state: 'future' },
        ];
  return (
    <section
      aria-labelledby="pending-title"
      className="flex min-w-0 flex-col items-center gap-5 py-6 sm:gap-6 sm:py-10"
    >
      <div className="relative grid h-20 w-20 place-items-center">
        <progress
          aria-label={organizer ? 'Đang chờ ban tổ chức xác nhận' : 'Đang xác nhận thanh toán'}
          className="checkout-spinner absolute h-[72px] w-[72px]"
        />
        {organizer ? (
          <Building2 className="h-[26px] w-[26px] text-[var(--checkout-supporting)]" aria-hidden="true" />
        ) : (
          <CreditCard className="h-[26px] w-[26px] text-[var(--checkout-supporting)]" aria-hidden="true" />
        )}
      </div>
      <div className="space-y-2 text-center">
        <p
          className={`text-[11px] font-semibold tracking-wide ${organizer ? 'text-amber-300' : 'text-[var(--checkout-green)]'}`}
        >
          {organizer ? 'CHỜ BAN TỔ CHỨC XÁC NHẬN' : 'ĐANG XỬ LÝ'}
        </p>
        <h1 id="pending-title" className="text-[26px] font-bold leading-normal sm:text-[30px]">
          {organizer ? 'Đang chờ ban tổ chức xác nhận' : 'Đang xác nhận thanh toán'}
        </h1>
        <p className="text-sm leading-[1.5] text-muted">
          {organizer
            ? 'Bạn đã báo chuyển khoản. Vé phát hành ngay khi ban tổ chức thấy tiền đến tài khoản.'
            : 'Hệ thống đang chờ kết quả từ cổng thanh toán. Vé sẽ được cấp khi giao dịch được xác nhận.'}
        </p>
      </div>
      <p className="flex flex-wrap items-center justify-center gap-2 text-xs text-[var(--checkout-supporting)]">
        <RefreshCw className="h-3.5 w-3.5 text-[var(--checkout-green)]" aria-hidden="true" />
        {automatic ? 'Tự động cập nhật kết quả' : 'Chưa có xác nhận · Hãy kiểm tra lại trạng thái'}
        {organizer && (
          <span>
            · giữ chỗ đến {organizer.deadline} (còn{' '}
            <span role="timer" aria-live="off" className="tabular-nums">
              {organizer.remaining}
            </span>
            )
          </span>
        )}
      </p>
      <ol className="w-full space-y-4 border-y border-[var(--checkout-line)] py-4 sm:py-5">
        {steps.map(({ title, description, Icon, state }) => (
          <li
            key={title}
            aria-current={state === 'current' ? 'step' : undefined}
            className="flex items-start gap-3"
          >
            <span
              className={`grid h-7 w-7 shrink-0 place-items-center rounded-full ${state === 'future' ? 'bg-[var(--checkout-neutral)] text-muted' : organizer && state === 'current' ? 'text-amber-300 ring-1 ring-amber-300' : 'bg-[var(--checkout-soft)] text-[var(--checkout-green)]'} ${!organizer && state === 'current' ? 'ring-1 ring-[var(--checkout-green)]' : ''}`}
            >
              <Icon className="h-4 w-4" aria-hidden="true" />
            </span>
            <span>
              <span
                className={`block text-sm ${state === 'current' ? 'font-semibold' : 'font-medium'} ${state === 'future' ? 'text-muted' : 'text-ink'}`}
              >
                {title}
              </span>
              <span className="mt-0.5 block text-xs text-muted">{description}</span>
            </span>
          </li>
        ))}
      </ol>
      {organizer ? (
        <div className="w-full">
          <button
            type="button"
            aria-expanded={showTransfer}
            onClick={() => setShowTransfer((value) => !value)}
            className="inline-flex min-h-11 items-start gap-2.5 text-left text-[13px] leading-5 text-[var(--checkout-supporting)] underline-offset-2 hover:underline"
          >
            <Info className="mt-0.5 h-[18px] w-[18px] shrink-0" aria-hidden="true" />
            {showTransfer
              ? 'Ẩn thông tin chuyển khoản'
              : 'Chưa chuyển hoặc chuyển sai nội dung? Xem lại thông tin chuyển khoản.'}
          </button>
          {showTransfer && <OrganizerTransfer orderId={organizer.orderId} deadline={organizer.deadline} />}
        </div>
      ) : (
        <p className="flex w-full items-start gap-2.5 text-[13px] leading-5 text-muted">
          <Info className="mt-0.5 h-[18px] w-[18px] shrink-0" aria-hidden="true" />
          Bạn không cần thanh toán lại trong lúc chờ xác nhận.
        </p>
      )}
      <div className="w-full space-y-3">
        <button
          type="button"
          onClick={onRefresh}
          disabled={refreshing}
          className="inline-flex min-h-12 w-full items-center justify-center gap-2.5 rounded-lg border border-[var(--checkout-control)] bg-transparent px-4 text-sm font-semibold text-ink hover:brightness-110 disabled:cursor-wait disabled:opacity-70"
        >
          <RefreshCw
            className={`h-[18px] w-[18px] ${refreshing ? 'animate-spin motion-reduce:animate-none' : ''}`}
            aria-hidden="true"
          />
          {refreshing ? 'Đang kiểm tra…' : 'Kiểm tra lại trạng thái'}
        </button>
        <Link
          to="/account/tickets"
          className="inline-flex min-h-12 w-full items-center justify-center gap-2 text-sm text-[var(--checkout-supporting)]"
        >
          <Ticket className="h-[18px] w-[18px]" aria-hidden="true" />
          Về ví vé
        </Link>
      </div>
      {organizer && (
        <p className="w-full text-[13px] leading-5 text-muted">
          Quá {organizer.deadline} chưa được xác nhận thì đơn tự hủy. Cần hỗ trợ, hãy gửi ban tổ chức mã đơn #
          {organizer.reference} kèm ảnh biên lai chuyển khoản.
        </p>
      )}
      {notice && (
        <p role="status" className="w-full text-sm text-muted">
          {notice}
        </p>
      )}
    </section>
  );
}

type SummaryLine = {
  ticketTypeId: string;
  name: string;
  quantity: number;
  unitPriceMinor: number;
  seats: string[];
};

function CheckoutEventSummary({
  eventTitle,
  showTime,
  locationName,
  locationAddress,
  lines,
  currency,
  totalMinor,
  isPaymentStep,
  buyer,
  feeQuote,
  pricingMessage,
  eTicketNotice,
  pending = false,
  orderId,
  provider,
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
  feeQuote:
    | FeeQuote
    | null
    | {
        buyerTotalMinor: number;
        ticketSubtotalMinor: number;
        platformFeeMinor: number;
        vatOnFeeMinor: number;
        feeBearer: 'Buyer' | 'Organizer';
        currency: SupportedCurrency;
      };
  pricingMessage: string;
  eTicketNotice: boolean;
  pending?: boolean;
  orderId?: string;
  provider?: string;
}) {
  return (
    <aside
      aria-label="Tóm tắt đơn vé"
      className={`min-w-0 space-y-[18px] lg:border-l lg:border-[var(--checkout-line)] lg:pl-8 ${!isPaymentStep ? 'hidden lg:block' : ''}`}
    >
      <p className="text-[11px] font-semibold tracking-wide text-muted">
        {pending ? 'ĐƠN ĐANG CHỜ XÁC NHẬN' : 'ĐƠN HÀNG CỦA BẠN'}
      </p>
      <h2 className="text-[17px] font-bold leading-[1.5]">{eventTitle}</h2>
      <div className={pending ? 'hidden space-y-3 lg:block' : 'space-y-3'}>
        {showTime && (
          <p className="flex items-start gap-2.5 text-[13px]">
            <CalendarDays className="h-5 w-5 shrink-0 text-accent" aria-hidden="true" />
            <span>{showTime}</span>
          </p>
        )}
        <p className="flex items-start gap-2.5 text-[13px] text-[var(--checkout-supporting)]">
          <MapPin className="h-5 w-5 shrink-0 text-accent" aria-hidden="true" />
          <span>
            {locationName}
            {locationAddress && (
              <span className="block leading-5 text-muted">{locationAddress}</span>
            )}
          </span>
        </p>
      </div>
      <div className="border-t border-[var(--checkout-line)] pt-[18px]">
        {lines.length > 0 ? (
          <ul className="space-y-4">
            {lines.map((line) => (
              <li key={line.ticketTypeId} className="space-y-2">
                <p className="text-sm font-semibold">{line.name}</p>
                <div className="flex justify-between gap-3 text-[13px]">
                  <span className="text-muted">
                    {line.quantity} vé{line.seats.length > 0 && ` · Ghế ${line.seats.join(', ')}`}
                  </span>
                  <span className="shrink-0 font-semibold tabular-nums">
                    {formatMinor(line.quantity * line.unitPriceMinor, currency)}
                  </span>
                </div>
              </li>
            ))}
          </ul>
        ) : (
          <p className="text-sm text-muted">{pricingMessage}</p>
        )}
      </div>
      {feeQuote?.feeBearer === 'Buyer' &&
        (feeQuote.platformFeeMinor > 0 || feeQuote.vatOnFeeMinor > 0) && (
          <dl className="space-y-2 text-sm">
            <ReceiptRow
              label="Tiền vé"
              value={formatMinor(feeQuote.ticketSubtotalMinor, feeQuote.currency)}
            />
            {feeQuote.platformFeeMinor > 0 && (
              <ReceiptRow
                label="Phí dịch vụ"
                value={formatMinor(feeQuote.platformFeeMinor, feeQuote.currency)}
              />
            )}
            {feeQuote.vatOnFeeMinor > 0 && (
              <ReceiptRow
                label="Thuế trên phí dịch vụ"
                value={formatMinor(feeQuote.vatOnFeeMinor, feeQuote.currency)}
              />
            )}
          </dl>
        )}
      <div className="flex items-center justify-between gap-3 border-t border-[var(--checkout-line)] pt-[18px]">
        <h3 className="text-sm font-semibold">{pending ? 'Tổng đơn hàng' : 'Tổng thanh toán'}</h3>
        <p className="text-[26px] font-bold tabular-nums">{formatMinor(totalMinor, currency)}</p>
      </div>
      <p className="break-words text-xs leading-5 text-muted">
        {pending && orderId
          ? `Mã đơn: #${orderId.slice(0, 8).toUpperCase()}${provider ? ` · Phương thức: ${provider}` : ''}`
          : `Đơn hàng được thanh toán bằng ${currency || 'tiền tệ của đơn'}.`}
      </p>
      {isPaymentStep && (buyer.fullName || buyer.email || buyer.phone) && (
        <div
          className={`space-y-2 border-t border-[var(--checkout-line)] pt-[18px] ${pending ? 'hidden lg:block' : ''}`}
        >
          <h3 className="text-[11px] font-semibold text-muted">NGƯỜI NHẬN VÉ</h3>
          <p className="text-[13px]">{buyer.fullName}</p>
          <p className="break-words text-[13px] text-muted">
            {[buyer.email, buyer.phone].filter(Boolean).join(' · ')}
          </p>
        </div>
      )}
      {pending && (
        <div className="space-y-1.5 pt-2">
          <h3 className="text-[13px] font-semibold">Chờ lâu hơn dự kiến?</h3>
          <p className="text-xs leading-5 text-muted">
            Liên hệ ban tổ chức và cung cấp mã đơn nếu kết quả chưa được cập nhật.
          </p>
        </div>
      )}
      {eTicketNotice && (
        <p className="flex items-start gap-2.5 text-xs leading-5 text-muted">
          <ShieldCheck className="h-5 w-5 shrink-0 text-accent" aria-hidden="true" />
          Vé điện tử được gửi qua email sau khi thanh toán thành công.
        </p>
      )}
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
    <label
      className={`flex min-h-[80px] cursor-pointer items-center gap-3.5 py-4 transition-colors ${selected ? '' : 'hover:[&_.checkout-choice-title]:text-accent'}`}
    >
      <input
        type="radio"
        name="checkout-payment-method"
        value={value}
        checked={selected}
        onChange={() => onSelect(value)}
        className="h-[22px] w-[22px] shrink-0 accent-accent"
      />
      <span className="min-w-0 flex-1">
        <span className={`checkout-choice-title block text-base font-semibold ${selected ? 'text-accent' : ''}`}>
          {title}
          {badge && <span className="ml-2 text-xs text-accent">{badge}</span>}
        </span>
        <span className="mt-1 block text-sm leading-5 text-muted">{description}</span>
      </span>
      <span className={`shrink-0 ${selected ? 'text-accent' : 'text-muted'}`}>{icon}</span>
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

function holdLoadMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 404) {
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
