import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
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
} from '../shared/bookingApi';
import { ApiError } from '../shared/apiTypes';
import { catalogApi, type PublicTicketTypeDto } from '../shared/catalogApi';
import { inventoryApi } from '../shared/inventoryApi';
import { LoadingState } from '../components/ui/LoadingState';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { formatDateOnly, formatTimeOnly } from '../catalog/catalogUtils';
import { formatMinor, resolveCurrency, toMinor, type SupportedCurrency } from '../shared/money';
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
import { CalendarDays, MapPin } from 'lucide-react';

type LoadState =
  | { phase: 'loading' }
  | { phase: 'unavailable'; message: string; retryable?: boolean }
  | { phase: 'ready' };

type CheckoutEventContext = {
  title: string;
  showTime: string;
  locationName: string;
  locationAddress: string;
};

type CheckoutTicketLine = { ticketTypeId: string; name: string; quantity: number; unitPriceMinor: number; seats: string[] };

export function CheckoutPage() {
  const { holdId = '' } = useParams<{ holdId: string }>();
  const navigate = useNavigate();
  const confirm = useConfirm();
  const [load, setLoad] = useState<LoadState>({ phase: 'loading' });
  const [order, setOrder] = useState<OrderView | null>(null);
  const [notice, setNotice] = useState('');
  const [pollingPaymentStatus, setPollingPaymentStatus] = useState(false);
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
  const orderId = order?.orderId;

  useEffect(() => {
    if (!pollingPaymentStatus || !orderId) return;
    const controller = new AbortController();
    let timer: number | undefined;

    const poll = async () => {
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
      } catch {
        if (controller.signal.aborted) return;
      }

      if (!controller.signal.aborted)
        timer = window.setTimeout(poll, 2000);
    };

    void poll();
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
          const venue = await catalogApi.getVenue(event.venueId, abort.signal);
          locationName = venue.name;
          locationAddress = [venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean).join(', ');
        } catch { /* Event and show details remain useful if venue lookup is unavailable. */ }
      }
      if (!abort.signal.aborted && show) setEventContext({
        title: event.title,
        showTime: `${formatDateOnly(show.startAt)} · ${formatTimeOnly(show.startAt)} – ${formatTimeOnly(show.endAt)}`,
        locationName,
        locationAddress,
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
  const restoreOrder = useCallback((orderId: string, hold: HoldView, signal: AbortSignal) => {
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
          continueWithHold(hold, signal);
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
    bookingApi
      .getHold(holdId, abort.signal)
      .then((hold) => {
        if (abort.signal.aborted) return;
        holdRef.current = { expiresAt: hold.expiresAt, serverTime: hold.serverTime };
        setLoadedAt(Date.now());
        setRemainingMs(holdRemainingMs(hold.expiresAt, hold.serverTime, Date.now(), Date.now()));

        // Ưu tiên đơn đã tạo: bỏ qua cả nhánh hold hết hạn lẫn form buyer.
        const stored = checkoutStorage.order();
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

  }, [holdId, reload, pointer, continueWithHold, restoreOrder]);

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
  const buyerCanContinue = Object.keys(validateBuyer(buyer, termsAccepted)).length === 0;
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

  return (
    <main className="page">
      <div className="mx-auto max-w-3xl space-y-5">
        <header className="sticky top-0 z-20 rounded-2xl border border-border bg-surface/95 p-4 shadow-card backdrop-blur lg:static lg:p-5">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <h1 className="text-lg font-bold text-ink">Hoàn tất đơn hàng</h1>
            <span role="timer" aria-live="off" className={`rounded-lg px-3 py-1 text-sm font-bold tabular-nums ${countdownTone}`}>
              {expired ? (order ? 'Đơn đã hết hạn' : 'Hết hạn') : `Còn ${formatRemaining(remainingMs)}${order ? ' để thanh toán' : ''}`}
            </span>
          </div>
          <p className="mt-2 text-sm text-muted">
            Vé được giữ trong 15 phút. Hết giờ, ghế sẽ được mở bán lại.
          </p>
        </header>

        {expired && (
          <div role="alert" className="rounded-lg border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
            {order
              ? 'Đơn hàng không còn hiệu lực. Vui lòng quay lại chọn vé để bắt đầu lượt thanh toán mới.'
              : 'Thời gian giữ vé đã hết. Ghế không còn được giữ — vui lòng chọn vé lại.'}
          </div>
        )}

        {notice && (
          <p role="alert" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-300">
            {notice}
          </p>
        )}
        {pollingPaymentStatus && (
          <p role="status" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
            Đang tự kiểm tra trạng thái đơn. Vui lòng chờ xác nhận trước khi thử thanh toán lại.
          </p>
        )}

        {!order && (
          <section className="grid gap-5 rounded-2xl border border-border bg-surface p-5 lg:grid-cols-[minmax(0,1fr)_minmax(18rem,0.85fr)] lg:gap-8">
            <div className="rounded-xl border border-border bg-base p-4 lg:col-start-2 lg:row-start-1">
              <h2 className="text-sm font-bold uppercase tracking-wider text-ink">Thông tin sự kiện & vé</h2>
              {eventContext ? <>
                <p className="mt-3 text-base font-bold leading-snug text-ink">{eventContext.title}</p>
                <p className="mt-3 flex items-start gap-2 text-sm text-muted"><CalendarDays className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" />{eventContext.showTime}</p>
                <p className="mt-2 flex items-start gap-2 text-sm text-muted"><MapPin className="mt-0.5 h-4 w-4 shrink-0 text-accent" aria-hidden="true" /><span>{eventContext.locationName}{eventContext.locationAddress && <span className="mt-1 block text-sm text-muted">{eventContext.locationAddress}</span>}</span></p>
              </> : <p className="mt-3 text-sm text-muted">{pointer ? 'Đang tải thông tin sự kiện…' : 'Không có thông tin sự kiện trong phiên này.'}</p>}
              <div className="mt-4 border-t border-border pt-3">
                <h3 className="text-sm font-semibold text-ink">Vé đang giữ</h3>
                {ticketLines.length ? <ul className="mt-3 space-y-3 text-sm">
                  {ticketLines.map((line) => <li key={line.ticketTypeId} className="flex justify-between gap-3">
                    <span className="min-w-0 text-muted">{line.name} × {line.quantity}{line.seats.length > 0 && <span className="mt-1 block text-xs text-muted">Ghế {line.seats.join(', ')}</span>}</span>
                    <span className="shrink-0 tabular-nums text-ink">{formatMinor(line.quantity * line.unitPriceMinor, priced?.currency)}</span>
                  </li>)}
                </ul> : priced?.complete ? <ul className="mt-3 space-y-2 text-sm text-muted">
                  {priced.lines.map((line) => <li key={line.label} className="flex justify-between gap-3"><span>{line.label}{line.quantity > 1 ? ` × ${line.quantity}` : ''}</span><span className="tabular-nums text-ink">{formatMinor(line.quantity * line.unitPriceMinor, priced.currency)}</span></li>)}
                </ul> : <p className="mt-2 text-sm text-muted">{pricing === 'loading' ? 'Đang xác định giá vé…' : 'Chưa xác định được giá vé.'}</p>}
                {feeQuoteError && <p role="alert" className="mt-3 text-sm text-red-400">{feeQuoteError}</p>}
                {feeQuoteLoading && <p role="status" className="mt-3 text-sm text-muted">Đang tính tổng thanh toán…</p>}
                {shownQuote && <div className="mt-4 space-y-2 border-t border-border pt-3 text-sm">
                  {shownQuote.feeBearer === 'Buyer' && (shownQuote.platformFeeMinor > 0 || shownQuote.vatOnFeeMinor > 0) && <p className="flex justify-between gap-3"><span className="text-muted">Tiền vé</span><span className="tabular-nums text-ink">{formatMinor(shownQuote.ticketSubtotalMinor, shownQuote.currency)}</span></p>}
                  {shownQuote.feeBearer === 'Buyer' && shownQuote.platformFeeMinor > 0 && <p className="flex justify-between gap-3"><span className="text-muted">Phí dịch vụ</span><span className="tabular-nums text-ink">{formatMinor(shownQuote.platformFeeMinor, shownQuote.currency)}</span></p>}
                  {shownQuote.feeBearer === 'Buyer' && shownQuote.vatOnFeeMinor > 0 && <p className="flex justify-between gap-3"><span className="text-muted">Thuế trên phí dịch vụ</span><span className="tabular-nums text-ink">{formatMinor(shownQuote.vatOnFeeMinor, shownQuote.currency)}</span></p>}
                  <p className="flex justify-between border-t border-border pt-3 text-base font-bold text-ink"><span>Tổng thanh toán</span><span className="tabular-nums">{formatMinor(shownQuote.buyerTotalMinor, shownQuote.currency)}</span></p>
                </div>}
              </div>
            </div>

            <form
              className="space-y-4 lg:col-start-1 lg:row-start-1"
              onSubmit={(event) => {
                event.preventDefault();
                void submitOrder();
              }}
            >
              <div className="grid gap-4 sm:grid-cols-2">
                <Field
                  id="buyer-fullName"
                  label="Họ và tên"
                  value={buyer.fullName}
                  error={errors.fullName}
                  onChange={(value) => setBuyer((state) => ({ ...state, fullName: value }))}
                  onBlur={() => setErrors((current) => ({ ...current, fullName: validateBuyer(buyer, termsAccepted).fullName }))}
                  placeholder="Nguyễn Văn A"
                  autoComplete="name"
                />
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
                />
              </div>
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
              />

              <label htmlFor="checkout-terms" className="flex min-h-11 cursor-pointer items-start gap-3 rounded-lg py-2 text-sm text-muted">
                <input
                  id="checkout-terms"
                  type="checkbox"
                  required
                  aria-invalid={errors.terms ? true : undefined}
                  aria-describedby={errors.terms ? 'checkout-terms-error' : !termsAccepted ? 'checkout-terms-help' : undefined}
                  className="mt-1 h-5 w-5 shrink-0 accent-accent"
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
                  </Link>.
                </span>
              </label>
              {errors.terms ? <p id="checkout-terms-error" role="alert" className="text-sm text-red-400">{errors.terms}</p> : !termsAccepted && <p id="checkout-terms-help" className="text-sm text-muted">Đánh dấu đồng ý để tiếp tục.</p>}

              {pendingPrice && (
                <div role="alert" className="rounded-lg border border-amber-500/30 bg-amber-500/10 p-3 text-sm text-amber-200">
                  <p>
                    Giá vé hoặc phí đã thay đổi. Báo giá mới: vé{' '}
                    <strong className="tabular-nums">{formatMinor(pendingPrice.ticketSubtotalMinor, pendingPrice.currency)}</strong>, tổng phải trả{' '}
                    <strong className="tabular-nums">{formatMinor(pendingPrice.buyerTotalMinor, pendingPrice.currency)}</strong>. Hãy xác nhận lại.
                  </p>
                </div>
              )}

              {formError && <p role="alert" className="text-sm text-red-400">{formError}</p>}

              <button
                type="submit"
                disabled={submitting || expired || !shownQuote || !buyerCanContinue}
                className="w-full rounded-lg bg-accent px-5 py-3 text-sm font-bold text-black transition-[filter] hover:brightness-110 active:brightness-95 disabled:cursor-not-allowed disabled:opacity-50"
              >
                {submitting ? 'Đang xử lý...' : shownQuote ? `Tiếp tục thanh toán · ${formatMinor(acceptedTotal, acceptedCurrency)}` : 'Đang tính tổng thanh toán…'}
              </button>
              <p className="text-sm text-muted">
                {!buyerCanContinue
                  ? 'Nhập đủ họ tên, email, số điện thoại và đồng ý điều khoản để tiếp tục.'
                  : shownQuote
                    ? 'Bạn sẽ chọn phương thức thanh toán ở bước tiếp theo.'
                    : feeQuoteLoading
                      ? 'Đang tải tổng thanh toán để bạn kiểm tra.'
                      : feeQuoteError || 'Chưa xác định được tổng thanh toán. Vui lòng tải lại trang để thử lại.'}
              </p>
              <button
                type="button"
                onClick={() => void requestCancelHold()}
                disabled={cancelling || expired}
                className="min-h-11 rounded-lg px-2 text-sm font-semibold text-muted underline underline-offset-4 hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-50"
              >
                {cancelling ? 'Đang hủy...' : 'Hủy và quay lại chọn vé'}
              </button>
            </form>
          </section>
        )}

        {order && (
          <section className="rounded-2xl border border-border bg-surface p-5">
            <h2 className="text-sm font-bold uppercase tracking-wider text-ink">Đơn hàng đã tạo</h2>
            <p className="mt-2 text-sm text-muted">
              Mã đơn <code className="text-ink">{order.orderId}</code> ·{' '}
              <strong className="tabular-nums text-ink">{formatMinor(order.buyerTotalMinor, order.currency)}</strong>
            </p>
            <p className="mt-1 text-sm text-muted">
              Trạng thái: <strong className="text-ink">{ORDER_STATUS_LABEL[order.status]}</strong>
              {isAwaitingVerification(order.status) ? ' — chờ xác nhận thanh toán.' : '.'}
            </p>

            <div className="mt-4 space-y-2">
              {order.status === 'PendingPayment' && <div className="mb-4 space-y-3 rounded-xl border border-border bg-base p-4">
                <h3 className="text-sm font-semibold text-ink">Thanh toán trực tiếp với ban tổ chức</h3>
                <p className="text-sm text-muted">Nếu ban tổ chức đã hướng dẫn trả tiền mặt hoặc chuyển khoản, hãy cung cấp mã đơn ở trên để xác nhận trước khi hết hạn giữ chỗ. Vé chỉ được phát hành sau khi ban tổ chức xác nhận tiền thực nhận. Không mở thêm phiên thanh toán online cho cùng khoản tiền.</p>
                <button type="button" disabled={payingWith !== null || pollingPaymentStatus} onClick={() => { setNotice('Đang theo dõi xác nhận thanh toán cho đơn hàng.'); setPollingPaymentStatus(true); }} className="min-h-11 w-full rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-50">{pollingPaymentStatus ? 'Đang chờ xác nhận thanh toán…' : 'Theo dõi xác nhận thanh toán'}</button>
              </div>}
              {order.status === 'Paid' && <Link to="/account/tickets" className="inline-flex min-h-11 w-full items-center justify-center rounded-lg bg-accent px-4 py-2 text-sm font-bold text-black">Mở ví vé của tôi</Link>}
              <button
                type="button"
                disabled={payingWith !== null || pollingPaymentStatus || !isAwaitingVerification(order.status)}
                onClick={() => void startPayment('vnpay')}
                className="w-full rounded-lg bg-accent px-5 py-3 text-sm font-bold text-black disabled:opacity-50"
              >
                {payingWith === 'vnpay' ? 'Đang chuyển tới VNPay...' : 'Thanh toán bằng VNPay'}
              </button>
              <button
                type="button"
                disabled={payingWith !== null || pollingPaymentStatus || !isAwaitingVerification(order.status)}
                onClick={() => void startPayment('paypal')}
                className="w-full rounded-lg border border-border px-5 py-3 text-sm font-bold text-ink disabled:opacity-50"
              >
                {payingWith === 'paypal' ? 'Đang chuyển tới PayPal...' : 'Thanh toán bằng PayPal'}
              </button>
              {order.status === 'PendingPayment' && (
                <button
                  type="button"
                  disabled={cancelling || payingWith !== null || pollingPaymentStatus}
                  onClick={() => void requestCancelOrder()}
                  className="min-h-11 w-full rounded-lg border border-red-400/40 px-5 py-2 text-sm font-semibold text-red-300 hover:bg-red-500/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-50"
                >
                  {cancelling ? 'Đang hủy đơn…' : 'Hủy đơn hàng'}
                </button>
              )}
            </div>

            <p className="mt-4 text-xs text-muted">
              Số tiền được giữ theo thông tin của đơn hàng.
            </p>
          </section>
        )}

      </div>

    </main>
  );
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
  onBlur: () => void;
}) {
  const descriptionId = [helper && `${id}-help`, error && `${id}-error`].filter(Boolean).join(' ') || undefined;
  return (
    <div>
      <label htmlFor={id} className="block text-sm font-semibold text-ink">{label}<span aria-hidden="true" className="text-red-400"> *</span><span className="sr-only"> (bắt buộc)</span></label>
      <input
        id={id}
        type={type}
        required
        autoComplete={autoComplete}
        inputMode={inputMode}
        placeholder={placeholder}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onBlur={onBlur}
        aria-invalid={error ? true : undefined}
        aria-describedby={descriptionId}
        className="mt-1 min-h-11 w-full scroll-mt-32 rounded-lg border border-muted/60 bg-base-light px-3 py-2.5 text-base text-ink outline-none placeholder:text-muted focus-visible:border-accent focus-visible:ring-2 focus-visible:ring-accent"
      />
      {helper && <p id={`${id}-help`} className="mt-1 text-sm text-muted">{helper}</p>}
      {error && <p id={`${id}-error`} role="alert" className="mt-1 text-sm text-red-400">{error}</p>}
    </div>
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
