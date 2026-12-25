import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CheckoutPage } from './CheckoutPage';
import { checkoutStorage } from './checkoutStorage';
import { bookingApi, paymentApi } from '../shared/bookingApi';
import { ticketApi } from '../shared/ticketApi';
import { ConfirmProvider } from '../components/ui/ConfirmDialog';

const redirect = vi.hoisted(() => ({ calls: [] as string[] }));
vi.mock('./redirect', () => ({ redirectToProvider: (url: string) => { redirect.calls.push(url); } }));

// `formatCurrency` dùng khoảng trắng không ngắt dòng (U+00A0) trước ký hiệu ₫
// nên phải match bằng regex thay vì so chuỗi thẳng.
const PRICE = /500\.000\s*₫/;
const NEW_PRICE = /650\.000\s*₫/;

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, extra: Record<string, unknown>) =>
  new Response(JSON.stringify({ status, message: 'conflict', correlationId: 'c1', ...extra }), {
    status, headers: { 'Content-Type': 'application/problem+json' },
  });

const EVENT = {
  id: 'event-1', title: 'Concert', status: 2, mode: 0,
  shows: [{ id: 'show-1', startAt: '2030-10-01T10:00:00Z', endAt: '2030-10-01T12:00:00Z',
    ticketTypes: [{ id: 'tt-vip', name: 'VIP', price: 500000, status: 1, minPerOrder: 1, maxPerOrder: 4 }] }],
};
const AVAILABILITY = {
  showId: 'show-1', snapshotVersion: 3, serverTime: '2030-10-01T10:00:00Z',
  seats: [{ id: 'unit-1', ticketTypeId: 'tt-vip', seatDefinitionId: 'sd-1', status: 0, version: 1, rowLabel: 'A', seatNumber: '1' }],
  buckets: [],
};
const HOLD = {
  id: 'hold-1', showId: 'show-1', status: 'Active', effectiveStatus: 'Active',
  expiresAt: '2030-10-01T10:15:00Z', serverTime: '2030-10-01T10:00:00Z',
  items: [{ inventoryUnitId: 'unit-1', bucketId: null, quantity: 1 }],
};
const ORDER = {
  orderId: 'order-1', holdId: 'hold-1', status: 'PendingPayment',
  amountMinor: 500000, currency: 'VND',
  expiresAt: '2030-10-01T10:15:00Z', createdAt: '2030-10-01T10:01:00Z',
  ticketSubtotalMinor: 500000, platformFeeMinor: 0, vatOnFeeMinor: 0, buyerTotalMinor: 500000,
  feeBearer: 'Organizer', feePolicyId: 'policy-1', feePolicyVersion: 1,
  items: [{ ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 500000 }],
};
const FEE_QUOTE = {
  ticketSubtotalMinor: 500000, platformFeeMinor: 0, vatOnFeeMinor: 0, buyerTotalMinor: 500000,
  currency: 'VND' as const, feeBearer: 'Organizer' as const, feePolicyId: 'policy-1', feePolicyVersion: 1,
};

const fetchMock = vi.fn();

it('keeps a paid order distinct from an issued ticket and does not show a QR before issuance', async () => {
  fetchMock.mockImplementation(withOrderLookup({ ...HOLD, status: 'Converted', effectiveStatus: 'Converted' }, { ...ORDER, status: 'Paid' }));
  vi.spyOn(ticketApi, 'list').mockResolvedValue({ items: [], hasMore: false });
  vi.spyOn(bookingApi, 'getOrderReceipt').mockResolvedValue({ buyerFullName: 'Nguyễn Văn A', buyerEmail: 'a@example.com', buyerPhone: null });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  expect(await screen.findByRole('heading', { name: 'Thanh toán đã được xác nhận' })).toBeInTheDocument();
  expect(screen.queryByRole('heading', { name: 'Vé của bạn đã sẵn sàng!' })).not.toBeInTheDocument();
  expect(screen.queryByRole('img', { name: /Mã QR/ })).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Tải vé PDF' })).toBeDisabled();
});

it('finds issued tickets beyond the first wallet page and uses the order venue snapshot', async () => {
  const paid = { ...ORDER, status: 'Paid', venueAddress: 'Địa chỉ đã lưu khi đặt vé' };
  fetchMock.mockImplementation(withOrderLookup({ ...HOLD, status: 'Converted', effectiveStatus: 'Converted' }, paid));
  const ticket = { ticketId: 'ticket-1', orderId: 'order-1', orderItemId: 'item-1', ordinal: 1, showId: 'show-1', status: 'Issued' as const, tokenVersion: 1, seatLabel: 'A-11', createdAt: ORDER.createdAt };
  const list = vi.spyOn(ticketApi, 'list').mockResolvedValueOnce({ items: [], nextCursor: 'next-page', hasMore: true }).mockResolvedValue({ items: [ticket], hasMore: false });
  vi.spyOn(ticketApi, 'qr').mockResolvedValue({ ticketId: 'ticket-1', showId: 'show-1', token: 'demo-token', kid: 'demo', expiresAt: new Date(Date.now() + 120000).toISOString() });
  vi.spyOn(bookingApi, 'getOrderReceipt').mockResolvedValue({ buyerFullName: 'Nguyễn Văn A', buyerEmail: 'a@example.com', buyerPhone: null });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  expect(await screen.findByRole('heading', { name: 'Vé của bạn đã sẵn sàng!' })).toBeInTheDocument();
  expect(list).toHaveBeenCalledWith(expect.any(AbortSignal), 'next-page', 100);
  expect(screen.getByText('Địa chỉ đã lưu khi đặt vé')).toBeInTheDocument();
  // QR che mặc định sau nút con mắt; bấm để hiện, "Ẩn mã" để che lại.
  expect(screen.queryByRole('img', { name: /Mã QR/ })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Chạm để hiện mã QR' }));
  expect(screen.getByRole('img', { name: /Mã QR/ })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Ẩn mã' }));
  expect(screen.queryByRole('img', { name: /Mã QR/ })).not.toBeInTheDocument();
  expect(screen.getByText('A-11')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Tải vé PDF' })).toBeEnabled();
});

it('lists the organizer transfer details, then waits for the organizer after the buyer reports the transfer', async () => {
  fetchMock.mockImplementation(withOrderLookup({ ...HOLD, status: 'Converted', effectiveStatus: 'Converted' }, ORDER));
  const transfer = vi.spyOn(bookingApi, 'getTransferInstructions').mockResolvedValue({
    available: true, reference: 'ORDER-1', amountMinor: ORDER.buyerTotalMinor, currency: ORDER.currency,
    expiresAt: ORDER.expiresAt, bankName: 'Vietcombank', bankBranch: 'CN Hà Nội',
    accountNumber: '0011004267890', accountHolder: 'CONG TY TNHH SU KIEN',
  });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  fireEvent.click(await screen.findByRole('radio', { name: /Thanh toán với ban tổ chức/ }));
  expect(await screen.findByText('0011004267890')).toBeInTheDocument();
  expect(transfer).toHaveBeenCalledWith('order-1', expect.any(AbortSignal));
  expect(screen.getByText('Vietcombank · CN Hà Nội')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Sao chép nội dung' })).toBeInTheDocument();

  fireEvent.click(screen.getByRole('button', { name: 'Tôi đã chuyển khoản' }));
  expect(await screen.findByRole('heading', { name: 'Đang chờ ban tổ chức xác nhận' })).toBeInTheDocument();
  expect(screen.queryByText(/cổng thanh toán/)).not.toBeInTheDocument();
  expect(screen.queryByText('Bạn không cần thanh toán lại trong lúc chờ xác nhận.')).not.toBeInTheDocument();
  expect(screen.getByText('Ban tổ chức xác nhận tiền đến')).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: /Xem lại thông tin chuyển khoản/ }));
  expect(await screen.findByText('0011004267890')).toBeInTheDocument();
});
type FetchImpl = (url: string, init?: RequestInit) => Promise<Response>;
beforeEach(() => {
  redirect.calls = [];
  vi.spyOn(paymentApi, 'getOrderConfirmation').mockResolvedValue({ paymentProvider: null });
  vi.spyOn(bookingApi, 'getOrderCheckout').mockResolvedValue({ buyerFullName: null, buyerEmail: null, buyerPhone: null });
  vi.spyOn(bookingApi, 'getFeeQuote').mockResolvedValue(FEE_QUOTE);
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

/** Mặc định: hold hợp lệ, giá đọc được từ catalog, POST /orders trả 201. */
function defaultRoutes(order?: () => Response) {
  return async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return order ? order() : raw(ORDER, 201);
    throw new Error(`unexpected request ${url}`);
  };
}

function renderCheckout() {
  return render(
    <ConfirmProvider>
      <MemoryRouter initialEntries={['/checkout/hold-1']}>
        <Routes><Route path="/checkout/:holdId" element={<CheckoutPage />} /></Routes>
      </MemoryRouter>
    </ConfirmProvider>,
  );
}

function open() {
  checkoutStorage.rememberHold({ holdId: 'hold-1', showId: 'show-1', eventId: 'event-1' });
  return renderCheckout();
}

function fillBuyer() {
  fireEvent.change(screen.getByLabelText(/Họ và tên/), { target: { value: 'Nguyễn Văn A' } });
  fireEvent.change(screen.getByLabelText(/Email nhận vé/), { target: { value: 'a@example.com' } });
  fireEvent.change(screen.getByLabelText(/Số điện thoại/), { target: { value: '0987654321' } });
  fireEvent.click(screen.getByRole('checkbox'));
}

async function paymentButton(provider: 'VNPay' | 'PayPal') {
  fireEvent.click(await screen.findByRole('radio', { name: new RegExp(provider) }));
  return screen.findByRole('button', { name: new RegExp(`Thanh toán .* qua ${provider}`) });
}

const orderCalls = () => fetchMock.mock.calls.filter(([url]) => String(url).endsWith('/api/booking/orders'));
const initOf = (call: unknown[]) => call[1] as RequestInit;
const bodyOf = (call: unknown[]) => JSON.parse(String(initOf(call).body));
const keyOf = (call: unknown[]) => new Headers(initOf(call).headers).get('Idempotency-Key');
/** Tổng tiền xuất hiện ở cả dòng tiền tạm tính và nút submit nên dùng findAll. */
const waitForPrice = () => screen.findAllByText(PRICE);

/** Route mặc định cộng thêm `GET /orders/{id}` — dùng cho nhánh khôi phục đơn. */
function withOrderLookup(hold: typeof HOLD = HOLD, order: typeof ORDER = ORDER): FetchImpl {
  return async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(hold);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders/order-1')) return raw(order);
    throw new Error(`unexpected request ${url}`);
  };
}

it('sends the verified checkout contract: buyer, terms, termsVersion and the confirmed total', async () => {
  fetchMock.mockImplementation(defaultRoutes());
  open();

  await waitForPrice();
  // Deadline 15 phút kể từ `serverTime` của DB, không phụ thuộc đồng hồ trình duyệt.
  expect(screen.getByRole('timer')).toHaveTextContent(/1[45]:\d\d/);

  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));

  await screen.findByText(/Mã đơn/);
  expect(bodyOf(orderCalls()[0])).toEqual({
    holdId: 'hold-1',
    buyer: { fullName: 'Nguyễn Văn A', email: 'a@example.com', phone: '0987654321' },
    termsAccepted: true,
    termsVersion: 'terms-2026-09',
    acceptedTotal: 500000,
    acceptedFeePolicyVersion: 1,
    // Chỉ để server so sánh — tiền và currency ghi vào order vẫn do server quyết định.
    acceptedCurrency: 'VND',
  });
  // Client không bao giờ gửi actorId — server tự resolve từ session.
  expect(bodyOf(orderCalls()[0]).actorId).toBeUndefined();
  expect(keyOf(orderCalls()[0])).toBeTruthy();
});

it('validates incomplete buyer fields on submit and focuses the first error before calling the API', async () => {
  fetchMock.mockImplementation(defaultRoutes());
  open();
  await waitForPrice();

  const submit = screen.getByRole('button', { name: /Tiếp tục thanh toán/ });
  // Chưa đồng ý điều khoản thì nút bị khoá và có dòng gợi ý gắn với ô đồng ý.
  expect(submit).toBeDisabled();
  expect(screen.getByRole('checkbox')).toHaveAttribute('aria-describedby', 'checkout-terms-help');
  expect(screen.getByText('Đánh dấu đồng ý điều khoản để tiếp tục thanh toán.')).toBeInTheDocument();
  fireEvent.click(screen.getByRole('checkbox'));
  expect(submit).toBeEnabled();
  fireEvent.click(submit);
  expect(orderCalls()).toHaveLength(0);
  expect(screen.getByLabelText(/Họ và tên/)).toHaveFocus();

  fireEvent.change(screen.getByLabelText(/Họ và tên/), { target: { value: 'Nguyễn Văn A' } });
  fireEvent.change(screen.getByLabelText(/Số điện thoại/), { target: { value: '0987654321' } });
  fireEvent.change(screen.getByLabelText(/Email nhận vé/), { target: { value: 'khong-hop-le' } });
  fireEvent.blur(screen.getByLabelText(/Email nhận vé/));
  expect(await screen.findByText('Email không hợp lệ.')).toBeInTheDocument();
  fireEvent.click(submit);
  expect(orderCalls()).toHaveLength(0);
});

it('disables continue again when the buyer unticks the terms', async () => {
  fetchMock.mockImplementation(defaultRoutes());
  open();
  await waitForPrice();
  fillBuyer();
  const submit = screen.getByRole('button', { name: /Tiếp tục thanh toán/ });
  expect(submit).toBeEnabled();
  fireEvent.click(screen.getByRole('checkbox'));
  expect(submit).toBeDisabled();
  fireEvent.click(submit);
  expect(orderCalls()).toHaveLength(0);
});

it('reuses one idempotency key for a retried identical checkout and blocks double-submit', async () => {
  let failNext = true;
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) {
      if (failNext) { failNext = false; return problem(409, { errorCode: 'CONCURRENT_MODIFICATION' }); }
      return raw(ORDER, 201);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();

  const submit = screen.getByRole('button', { name: /Tiếp tục thanh toán/ });
  // Double click khi request đang bay: chỉ một request thoát ra ngoài.
  fireEvent.click(submit);
  fireEvent.click(submit);
  await screen.findByText(/đang xử lý/);
  expect(orderCalls()).toHaveLength(1);

  fireEvent.click(submit);
  await screen.findByText(/Mã đơn/);
  // Payload giống nhau ⇒ tái dùng đúng key cũ để server replay, không tạo đơn trùng.
  expect(keyOf(orderCalls()[1])).toBe(keyOf(orderCalls()[0]));
  expect(orderCalls()).toHaveLength(2);
});

it('shows the server price on PRICE_CHANGED and only re-sends after the buyer confirms, with a new key', async () => {
  let attempt = 0;
  fetchMock.mockImplementation(defaultRoutes(() => (attempt++ === 0
    ? problem(409, {
      errorCode: 'PRICE_CHANGED',
      amountMinor: 650000,
      ticketSubtotalMinor: 650000,
      platformFeeMinor: 0,
      vatOnFeeMinor: 0,
      buyerTotalMinor: 650000,
      feeBearer: 'Organizer',
      feePolicyVersion: 1,
      currency: 'VND',
    })
    : raw({ ...ORDER, amountMinor: 650000, items: [{ ...ORDER.items[0], unitPriceMinor: 650000 }] }, 201))));
  open();
  await waitForPrice();
  fillBuyer();

  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  expect(await screen.findByText(/Giá vé hoặc phí đã thay đổi/)).toBeInTheDocument();
  // Giá server hiện ở cả bảng báo và nút submit nên dùng findAll.
  expect((await screen.findAllByText(NEW_PRICE)).length).toBeGreaterThan(0);
  // Chưa tự gửi lại trước khi buyer xác nhận.
  expect(orderCalls()).toHaveLength(1);

  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận giá mới và tạo đơn' }));
  await screen.findByText(/Mã đơn/);
  expect(bodyOf(orderCalls()[1]).acceptedTotal).toBe(650000);
  // Payload đổi ⇒ key mới, tránh IDEMPOTENCY_KEY_REUSED.
  expect(keyOf(orderCalls()[1])).not.toBe(keyOf(orderCalls()[0]));
});

it('redirects to the VNPay redirectUrl and sends no amount the client could tamper with', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/attempts')) return raw({ attemptId: 'att-1', redirectUrl: 'https://sandbox.vnpay.vn/pay?abc' }, 201);
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('VNPay');

  fireEvent.click(await paymentButton('VNPay'));
  await waitFor(() => expect(redirect.calls).toEqual(['https://sandbox.vnpay.vn/pay?abc']));

  const attempt = fetchMock.mock.calls.find(([url]) => String(url).endsWith('/api/payments/attempts'))!;
  expect(bodyOf(attempt)).toEqual({ orderId: 'order-1' });
  expect(bodyOf(attempt).amountMinor).toBeUndefined();
  expect(keyOf(attempt)).toBeTruthy();
  expect(checkoutStorage.order()).toEqual({ orderId: 'order-1', holdId: 'hold-1' });
});

it('continues the SAME PayPal approval when the server replays the attempt', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    // Replay 200: server trả lại approval URL ĐÃ LƯU của attempt đó.
    if (url.endsWith('/api/payments/paypal/attempts')) {
      return raw({
        attemptId: 'att-2', provider: 'PayPal', providerReference: 'PAYPAL-1',
        status: 'Pending', redirectUrl: 'https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-1',
      });
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');

  fireEvent.click(await paymentButton('PayPal'));
  await waitFor(() =>
    expect(redirect.calls).toEqual(['https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-1']));
  const attempt = fetchMock.mock.calls.find(([url]) =>
    String(url).endsWith('/api/payments/paypal/attempts'))!;
  expect(bodyOf(attempt)).toEqual({ orderId: 'order-1' });
  expect(keyOf(attempt)).toBeTruthy();
});

it('does not invent a PayPal approval URL when the attempt is no longer usable', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    // redirectUrl null = attempt đã hết hạn/đã trả. URL cũ không còn hiệu lực.
    if (url.endsWith('/api/payments/paypal/attempts')) {
      return raw({
        attemptId: 'att-2', provider: 'PayPal', providerReference: 'PAYPAL-1',
        status: 'Paid', redirectUrl: null,
      });
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');

  fireEvent.click(await paymentButton('PayPal'));
  expect(await screen.findByText(/đang ở trạng thái "Paid"/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
});

it('reports approval_url_unavailable instead of inventing a URL or claiming success', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/paypal/attempts')) {
      return raw({ error: 'approval_url_unavailable', attemptId: 'att-2', status: 'Pending' }, 409);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');

  fireEvent.click(await paymentButton('PayPal'));
  expect(await screen.findByText(/không còn lưu đường dẫn phê duyệt/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
});

it('rotates the PayPal idempotency key after checkout_creation_failed so the retry can succeed', async () => {
  const keys: string[] = [];
  fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/paypal/attempts')) {
      const key = new Headers(init?.headers).get('Idempotency-Key');
      keys.push(String(key));
      if (keys.length === 1) {
        return raw({ error: 'checkout_creation_failed', retryWithNewIdempotencyKey: true }, 409);
      }
      return raw({
        attemptId: 'att-3', provider: 'PayPal', providerReference: 'PAYPAL-3',
        status: 'Pending', redirectUrl: 'https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-3',
      }, 201);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  const paypal = await paymentButton('PayPal');

  fireEvent.click(paypal);
  expect(await screen.findByText(/bắt đầu phiên mới/i)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);

  // Dùng lại đúng key cũ sẽ fail mãi; lần bấm sau phải dùng key MỚI.
  fireEvent.click(await paymentButton('PayPal'));
  await waitFor(() =>
    expect(redirect.calls).toEqual(['https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-3']));
  expect(keys).toHaveLength(2);
  expect(keys[1]).not.toBe(keys[0]);
});

it('surfaces the payment conflict instead of retrying blindly', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/attempts')) return raw({ error: 'payment_attempt_active' }, 409);
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('VNPay');
  fireEvent.click(await paymentButton('VNPay'));

  expect(await screen.findByText(/Đang có một yêu cầu thanh toán chưa hoàn tất/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
});

it('lets the buyer manually refresh the order after an unresolved payment', async () => {
  const paidOrder = { ...ORDER, status: 'Paid' };
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/attempts'))
      return raw({ error: 'payment_pending_reconciliation' }, 409);
    if (url.endsWith('/api/booking/orders/order-1')) return raw(paidOrder);
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  fireEvent.click(await paymentButton('VNPay'));

  fireEvent.click(await screen.findByRole('button', { name: 'Kiểm tra lại trạng thái' }));
  expect(await screen.findByRole('heading', { name: 'Thanh toán đã được xác nhận' })).toBeInTheDocument();
  expect(screen.getByText('Đã thanh toán')).toBeInTheDocument();
  expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/api/booking/orders/order-1'))).toBe(true);
  expect(redirect.calls).toEqual([]);
});

it('names the blocking provider when another one is still in progress', async () => {  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    // Buyer mở phiên VNPay rồi đổi sang PayPal: server báo provider đang chặn.
    if (url.endsWith('/api/payments/paypal/attempts')) {
      return raw({ error: 'payment_attempt_active', provider: 'VNPay' }, 409);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');
  fireEvent.click(await paymentButton('PayPal'));

  expect(await screen.findByText(/phiên thanh toán VNPay chưa hoàn tất/)).toBeInTheDocument();
  // KHÔNG điều hướng tới PayPal khi phiên của provider khác vẫn đang mở.
  expect(redirect.calls).toEqual([]);
});

it('falls back to the generic conflict message for an unrecognised provider', async () => {  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/paypal/attempts')) {
      return raw({ error: 'payment_attempt_active', provider: 'MoMo' }, 409);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');
  fireEvent.click(await paymentButton('PayPal'));

  expect(await screen.findByText(/Đang có một yêu cầu thanh toán chưa hoàn tất/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
});

it('explains an unsupported currency instead of inviting a pointless retry', async () => {
  // PayPal không hỗ trợ VND. Server chặn trước khi tạo attempt, không gọi provider, và
  // KHÔNG bật cờ xoay khoá — key mới cũng hỏng y hệt nên phải nói đúng điều đó.
  let calls = 0;
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/paypal/attempts')) {
      calls += 1;
      return raw({ error: 'currency_not_supported', provider: 'PayPal', currency: 'VND' }, 409);
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');

  fireEvent.click(await paymentButton('PayPal'));
  expect(await screen.findByText(/Cổng PayPal không hỗ trợ loại tiền tệ/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
  // Bấm lại sẽ dùng CÙNG một khoá (không có cờ retry) — thông điệp không được hứa là bấm
  // lại được, và cũng không được tự xoay khoá trong lúc này.
  fireEvent.click(await paymentButton('PayPal'));
  await waitFor(() => expect(calls).toBe(2));
  expect(await screen.findByText(/Cổng PayPal không hỗ trợ loại tiền tệ/)).toBeInTheDocument();
});

it('explains that a zero-total order cannot start a payment session', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw({ ...ORDER, amountMinor: 0 }, 201);
    if (url.endsWith('/api/payments/paypal/attempts'))
      return raw({ error: 'payment_amount_not_positive' }, 409);
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  fireEvent.click(await paymentButton('PayPal'));

  expect(await screen.findByText(/không có số tiền cần thanh toán/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);
});

it('explains a key already consumed by the other provider and recovers on retry', async () => {
  // Cùng Idempotency-Key đã dùng cho route VNPay: server từ chối băng qua, trả provider
  // và cờ retry. Lần bấm lại phải tạo được phiên PayPal thật.
  let calls = 0;
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
    if (url.endsWith('/api/payments/paypal/attempts')) {
      calls += 1;
      return calls === 1
        ? raw(
            { error: 'idempotency_key_provider_mismatch', provider: 'VNPay', retryWithNewIdempotencyKey: true },
            409,
          )
        : raw(
            {
              attemptId: 'a-1',
              provider: 'PayPal',
              providerReference: 'PP-1',
              status: 'Pending',
              redirectUrl: 'https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-KEY',
            },
            201,
          );
    }
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
  await paymentButton('PayPal');

  fireEvent.click(await paymentButton('PayPal'));
  expect(await screen.findByText(/đã được dùng cho VNPay/)).toBeInTheDocument();
  expect(redirect.calls).toEqual([]);

  fireEvent.click(await paymentButton('PayPal'));
  await waitFor(() =>
    expect(redirect.calls).toEqual(['https://www.sandbox.paypal.com/checkoutnow?token=PAYPAL-KEY']));
});

it('stops the checkout on an expired hold without creating an order', async () => {
  fetchMock.mockImplementation(async (url: string) => {
    if (url.endsWith('/api/booking/holds/hold-1')) return raw({ ...HOLD, effectiveStatus: 'Expired' });
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    throw new Error(`unexpected request ${url}`);
  });
  open();

  expect(await screen.findByText(/Thời gian giữ vé đã hết/)).toBeInTheDocument();
  expect(orderCalls()).toHaveLength(0);
  expect(screen.getByRole('link', { name: 'Chọn vé lại' })).toHaveAttribute('href', '/event/event-1/booking');
});

it('reports an availability conflict and never claims an order was created', async () => {
  fetchMock.mockImplementation(defaultRoutes(() => problem(409, { errorCode: 'INVENTORY_UNAVAILABLE' })));
  open();
  await waitForPrice();
  fillBuyer();
  fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));

  expect(await screen.findByText(/không còn khả dụng/)).toBeInTheDocument();
  expect(screen.queryByText(/Mã đơn/)).not.toBeInTheDocument();
});

it('asks the buyer to re-select when the hold cannot be priced after a restore', async () => {
  fetchMock.mockImplementation(defaultRoutes());
  // Không có sessionStorage ⇒ không giá định ra được ⇒ không gửi acceptedTotal bịa.
  renderCheckout();

  expect(await screen.findByText('Chưa xác định được giá vé.')).toBeInTheDocument();
  expect(orderCalls()).toHaveLength(0);
});

it('cancels the hold through DELETE and forgets the stored pointer', async () => {
  fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
    if (init?.method === 'DELETE' && url.endsWith('/api/booking/holds/hold-1')) {
      return raw({ holdId: 'hold-1', status: 'Cancelled' });
    }
    if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
    if (url.endsWith('/availability')) return raw(AVAILABILITY);
    if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
    throw new Error(`unexpected request ${url}`);
  });
  open();
  await waitForPrice();
  fireEvent.click(screen.getByRole('button', { name: /Hủy và quay lại chọn vé/ }));
  fireEvent.click(await screen.findByRole('button', { name: 'Hủy lượt giữ vé' }));

  await waitFor(() => {
    const deleted = fetchMock.mock.calls.find(
      ([url, init]) => String(url).endsWith('/api/booking/holds/hold-1') && (init as RequestInit)?.method === 'DELETE',
    );
    expect(deleted).toBeDefined();
  });
  expect(checkoutStorage.hold()).toBeNull();
});

describe('khôi phục đơn đã tạo khi mở lại checkout', () => {
  it('shows the existing order and payment choices instead of the buyer form', async () => {
    fetchMock.mockImplementation(withOrderLookup());
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
    open();

    expect(await screen.findByText(/Mã đơn/)).toBeInTheDocument();
    expect(await paymentButton('VNPay')).toBeInTheDocument();
    // Không bắt buyer tạo đơn thứ hai — server sẽ trả ORDER_ALREADY_CREATED.
    expect(screen.queryByRole('button', { name: /Tiếp tục thanh toán/ })).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/Họ và tên/)).not.toBeInTheDocument();
    expect(screen.getByRole('timer')).toBeInTheDocument();
    // `orderCalls()` chỉ khớp POST /orders — GET order-1 có hậu tố khác.
    expect(orderCalls()).toHaveLength(0);
  });

  it('restores a Paid order after settlement converted the hold, instead of refusing', async () => {
    fetchMock.mockImplementation(withOrderLookup(
      { ...HOLD, status: 'Converted', effectiveStatus: 'Converted' },
      { ...ORDER, status: 'Paid' },
    ));
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
    open();

    expect(await screen.findByText('Đã thanh toán')).toBeInTheDocument();
    expect(screen.queryByText(/không thể tiếp tục|Không thể tiếp tục thanh toán/)).not.toBeInTheDocument();
    // Đã trả tiền thì không còn cho chọn cổng thanh toán.
    expect(screen.queryByRole('button', { name: /Thanh toán .* qua VNPay/ })).not.toBeInTheDocument();
  });

  it('ignores a stored order that belongs to a different hold', async () => {
    fetchMock.mockImplementation(withOrderLookup());
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-KHAC' });
    open();

    await waitForPrice();
    expect(screen.getByRole('button', { name: /Tiếp tục thanh toán/ })).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => String(url).endsWith('/api/booking/orders/order-1'))).toBe(false);
  });

  it('drops a stale order pointer and falls back to the normal hold flow', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/api/booking/orders/order-1')) return raw({ detail: 'not found' }, 404);
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
      throw new Error(`unexpected request ${url}`);
    });
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
    open();

    await waitForPrice();
    expect(screen.getByRole('button', { name: /Tiếp tục thanh toán/ })).toBeInTheDocument();
    expect(checkoutStorage.order()).toBeNull();
  });

  it('keeps the order pointer when the network fails and never offers a second checkout', async () => {
    // `apiFetch` bọc lỗi transport thành ApiError(0) — không phải 404 nên không được xoá.
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/api/booking/orders/order-1')) throw new TypeError('Failed to fetch');
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
      throw new Error(`unexpected request ${url}`);
    });
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
    open();

    expect(await screen.findByText('Tạm thời chưa tải được đơn hàng')).toBeInTheDocument();
    expect(screen.getByText(/mã đơn vẫn được giữ/i)).toBeInTheDocument();
    // Hold vẫn Active nhưng KHÔNG được đẩy về form tạo đơn lần hai.
    expect(screen.queryByRole('button', { name: /Tiếp tục thanh toán/ })).not.toBeInTheDocument();
    expect(checkoutStorage.order()).toEqual({ orderId: 'order-1', holdId: 'hold-1' });
  });

  it('retries the restore on demand and recovers the order', async () => {
    let failing = true;
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/api/booking/orders/order-1')) {
        if (failing) return raw({ detail: 'service unavailable' }, 503);
        return raw(ORDER);
      }
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
      throw new Error(`unexpected request ${url}`);
    });
    checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
    open();

    await screen.findByText('Tạm thời chưa tải được đơn hàng');
    failing = false;
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));

    expect(await paymentButton('VNPay')).toBeInTheDocument();
    expect(screen.queryByLabelText('Họ và tên')).not.toBeInTheDocument();
  });

  it('does not offer a retry when the hold itself is genuinely unusable', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw({ ...HOLD, effectiveStatus: 'Expired' });
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: EVENT });
      throw new Error(`unexpected request ${url}`);
    });
    open();

    expect(await screen.findByText('Phiên đặt vé không khả dụng')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thử lại' })).not.toBeInTheDocument();
  });

  // ==================================================================================
  // Tiền tệ — luôn lấy từ response của server, không hardcode VND
  // ==================================================================================

  it('renders and confirms a USD event in USD, not VND', async () => {
    vi.spyOn(bookingApi, 'getFeeQuote').mockResolvedValue({
      ...FEE_QUOTE,
      ticketSubtotalMinor: 50000,
      buyerTotalMinor: 50000,
      currency: 'USD',
    });
    const usdEvent = {
      ...EVENT,
      currency: 'USD',
      shows: [{
        ...EVENT.shows[0],
        ticketTypes: [{ ...EVENT.shows[0].ticketTypes[0], price: 500 }],
      }],
    };
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: usdEvent });
      if (url.endsWith('/api/booking/orders')) {
        return raw({ ...ORDER, amountMinor: 50000, currency: 'USD' }, 201);
      }
      throw new Error(`unexpected request ${url}`);
    });
    open();
    await screen.findByRole('heading', { name: 'Concert' });

    // 500 USD = 500,00 US$ — không phải 500 ₫ và không phải 500,00 ₫.
    expect(await screen.findAllByText(/500,00\s*US\$/)).not.toHaveLength(0);
    expect(screen.queryByText(/₫/)).not.toBeInTheDocument();

    fillBuyer();
    fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));

    await screen.findByText(/Mã đơn/);
    // Client xác nhận bằng chính currency catalog trả về, không phải currency hardcode.
    expect(bodyOf(orderCalls()[0]).acceptedCurrency).toBe('USD');
    expect(bodyOf(orderCalls()[0]).acceptedTotal).toBe(50000);
  });

  it('falls back to VND when a legacy event has no currency', async () => {
    const legacyEvent = {
      ...EVENT,
      // Không có trường `currency` — sự kiện tạo trước khi có cột này.
      shows: [EVENT.shows[0]],
    };
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: legacyEvent });
      if (url.endsWith('/api/booking/orders')) return raw(ORDER, 201);
      throw new Error(`unexpected request ${url}`);
    });
    open();

    expect(await screen.findAllByText(/500\.000\s*₫/)).not.toHaveLength(0);

    fillBuyer();
    fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));

    await screen.findByText(/Mã đơn/);
    expect(bodyOf(orderCalls()[0]).acceptedCurrency).toBe('VND');
  });

  it('names the unusable provider when its currency is refused', async () => {
    const usdEvent = {
      ...EVENT,
      currency: 'USD',
      shows: [{ ...EVENT.shows[0], ticketTypes: [{ ...EVENT.shows[0].ticketTypes[0], price: 500 }] }],
    };
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/api/booking/holds/hold-1')) return raw(HOLD);
      if (url.endsWith('/availability')) return raw(AVAILABILITY);
      if (url.includes('/api/catalog/events/')) return raw({ success: true, data: usdEvent });
      if (url.endsWith('/api/booking/orders')) return raw({ ...ORDER, amountMinor: 50000, currency: 'USD' }, 201);
      throw new Error(`unexpected request ${url}`);
    });
    vi.spyOn(bookingApi, 'getFeeQuote').mockResolvedValue({ ...FEE_QUOTE, ticketSubtotalMinor: 50000, buyerTotalMinor: 50000, currency: 'USD' });
    open();
    await screen.findAllByText(/500,00\s*US\$/);

    fillBuyer();
    fireEvent.click(screen.getByRole('button', { name: /Tiếp tục thanh toán/ }));
    await screen.findByText(/Mã đơn/);
    fetchMock.mockImplementation(async () =>
      raw({ error: 'currency_not_supported', provider: 'VNPay', currency: 'USD' }, 409),
    );

    fireEvent.click(await paymentButton('VNPay'));

    // Thông báo phải nói rõ CỔNG nào không dùng được và vì sao, không phải lỗi chung.
    expect(await screen.findByRole('alert')).toHaveTextContent(/VNPay/);
    expect(screen.getAllByText(/USD/).length).toBeGreaterThan(0);
  });
});


it('maps each issued ticket to its own order line in a mixed-category order', async () => {
  const paid = { ...ORDER, status: 'Paid', items: [
    { orderItemId: 'item-vip', ticketTypeId: 'tt-vip', ticketTypeName: 'VIP category', quantity: 1, unitPriceMinor: 300000 },
    { orderItemId: 'item-ga', ticketTypeId: 'tt-ga', ticketTypeName: 'GA category', quantity: 1, unitPriceMinor: 200000 },
  ] };
  fetchMock.mockImplementation(withOrderLookup({ ...HOLD, status: 'Converted', effectiveStatus: 'Converted' }, paid));
  vi.spyOn(ticketApi, 'list').mockResolvedValue({ items: [
    { ticketId: 'ticket-ga', orderId: 'order-1', orderItemId: 'item-ga', ordinal: 1, showId: 'show-1', status: 'Issued', tokenVersion: 1, createdAt: ORDER.createdAt },
  ], hasMore: false });
  vi.spyOn(ticketApi, 'qr').mockResolvedValue({ ticketId: 'ticket-ga', showId: 'show-1', token: 'demo', kid: 'demo', expiresAt: new Date(Date.now() + 120000).toISOString() });
  vi.spyOn(bookingApi, 'getOrderReceipt').mockResolvedValue({ buyerFullName: null, buyerEmail: null, buyerPhone: null });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  await screen.findByRole('heading', { name: 'Vé của bạn đã sẵn sàng!' });
  expect(screen.getByText('GA category')).toBeInTheDocument();
  expect(screen.queryByText('Thông tin hạng vé chưa khả dụng')).not.toBeInTheDocument();
});


it('restores reserved seat labels from the order snapshot without catalog pricing', async () => {
  const restored = { ...ORDER, items: [{ ...ORDER.items[0], seats: [
    { ticketOrdinal: 1, inventoryUnitId: 'unit-1', seatLabel: 'Snapshot-A12', sectionId: 'section-1' },
  ] }] };
  fetchMock.mockImplementation(withOrderLookup(undefined, restored));
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  expect(await screen.findByText(/Snapshot-A12/)).toBeInTheDocument();
});


it('restores recipient contact for a pending checkout without persisting PII', async () => {
  fetchMock.mockImplementation(withOrderLookup());
  vi.mocked(bookingApi.getOrderCheckout).mockResolvedValue({ buyerFullName: 'Restored Buyer', buyerEmail: 'restore@example.test', buyerPhone: '0901234567' });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  open();
  expect(await screen.findByText('Restored Buyer')).toBeInTheDocument();
  expect(screen.getByText(/restore@example.test/)).toBeInTheDocument();
  expect(JSON.stringify(sessionStorage)).not.toContain('restore@example.test');
});


it('restores event links and schedule from the order without a stored hold pointer', async () => {
  const restored = { ...ORDER, eventId: 'event-from-order', showId: 'show-from-order', eventName: 'Snapshot title', showStartAt: '2030-10-01T10:00:00Z', showEndAt: '2030-10-01T12:00:00Z' };
  fetchMock.mockImplementation(withOrderLookup(undefined, restored));
  checkoutStorage.forgetHold();
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  renderCheckout();
  expect(await screen.findByText('Snapshot title')).toBeInTheDocument();
  expect(screen.getByRole('link', { name: /Quay lại chọn vé/ })).toHaveAttribute('href', '/event/event-from-order');
});


it('uses the confirmed payment provider on a paid receipt even when the return URL names another gateway', async () => {
  fetchMock.mockImplementation(withOrderLookup({ ...HOLD, status: 'Converted', effectiveStatus: 'Converted' }, { ...ORDER, status: 'Paid' }));
  vi.mocked(paymentApi.getOrderConfirmation).mockResolvedValue({ paymentProvider: 'VNPay' });
  vi.spyOn(ticketApi, 'list').mockResolvedValue({ items: [], hasMore: false });
  vi.spyOn(bookingApi, 'getOrderReceipt').mockResolvedValue({ buyerFullName: null, buyerEmail: null, buyerPhone: null });
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  render(<ConfirmProvider><MemoryRouter initialEntries={['/checkout/hold-1?step=4&provider=paypal']}><Routes><Route path="/checkout/:holdId" element={<CheckoutPage />} /></Routes></MemoryRouter></ConfirmProvider>);
  expect(await screen.findByText('VNPay')).toBeInTheDocument();
  expect(screen.queryByText('Cổng vừa sử dụng')).not.toBeInTheDocument();
  expect(screen.queryByText('PayPal')).not.toBeInTheDocument();
});
