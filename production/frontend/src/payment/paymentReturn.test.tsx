import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PaymentReturnPage } from './PaymentReturnPage';
import { PayPalReturnPage } from './PayPalReturnPage';
import { checkoutStorage } from '../checkout/checkoutStorage';
import { CheckoutPage } from '../checkout/CheckoutPage';
import { ConfirmProvider } from '../components/ui/ConfirmDialog';

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

const order = (status: string) => ({
  orderId: 'order-1', holdId: 'hold-1', status,
  amountMinor: 500000, currency: 'VND',
  buyerTotalMinor: 500000, ticketSubtotalMinor: 500000, platformFeeMinor: 0, vatOnFeeMinor: 0,
  expiresAt: '2026-10-01T10:15:00Z', createdAt: '2026-10-01T10:01:00Z',
  items: [{ ticketTypeId: 'tt-vip', quantity: 1, unitPriceMinor: 500000 }],
});

const fetchMock = vi.fn();
beforeEach(() => {
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  checkoutStorage.rememberOrder({ orderId: 'order-1', holdId: 'hold-1' });
  checkoutStorage.forgetPayPalReturn();
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

const paths = (url: string) => String(url);
const orderCalls = () => fetchMock.mock.calls.filter(([url]) => paths(url).endsWith('/api/booking/orders/order-1'));
const bodyOf = (call: unknown[]) => JSON.parse(String((call[1] as RequestInit).body));
const methodOf = (call: unknown[]) => (call[1] as RequestInit).method;

function renderAt(path: string, element: JSX.Element) {
  return render(
    <ConfirmProvider><MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path={path.split('?')[0]} element={element} />
        <Route path="/checkout/:holdId" element={element.type === PaymentReturnPage ? <CheckoutPage /> : <RouteProbe />} />
        <Route path="*" element={<RouteProbe />} />
      </Routes>
    </MemoryRouter></ConfirmProvider>,
  );
}

function RouteProbe() {
  const location = useLocation();
  return <output data-testid="route-probe" data-state={JSON.stringify(location.state)}>{location.pathname}{location.search}</output>;
}

describe('VNPay browser return', () => {
  it('never calls capture and shows the backend order status, not the query params', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('Paid'));
      throw new Error(`unexpected request ${url}`);
    });
    // vnp_ResponseCode=00 nói "thành công" nhưng nguồn sự thật vẫn là order status.
    renderAt('/payment/return?vnp_ResponseCode=00&vnp_TxnRef=TP123&vnp_TransactionNo=9', <PaymentReturnPage />);

    expect(await screen.findByText('Đã thanh toán')).toBeInTheDocument();
    expect(orderCalls()).toHaveLength(1);
    expect(fetchMock.mock.calls.some(([, init]) => (init as RequestInit)?.method === 'POST')).toBe(false);
    expect(fetchMock.mock.calls.some(([url]) => paths(url).includes('/capture'))).toBe(false);
  });

  it('shows "đang xác minh" while the backend still reports PendingPayment', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/return?vnp_ResponseCode=00', <PaymentReturnPage />);

    expect(await screen.findByRole('heading', { name: 'Đang xác nhận thanh toán' })).toBeInTheDocument();
    expect(screen.getByText(/Hệ thống đang chờ kết quả từ cổng thanh toán/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Kiểm tra lại trạng thái' })).toBeInTheDocument();
    // Không tuyên bố Paid dù provider báo mã 00.
    expect(screen.queryByText('Đã thanh toán')).not.toBeInTheDocument();
  });

  it('re-reads the order on demand instead of trusting the previous render', async () => {
    let calls = 0;
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/booking/orders/order-1')) {
        calls += 1;
        return raw(order(calls === 1 ? 'PendingPayment' : 'Paid'));
      }
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/return', <PaymentReturnPage />);
    await screen.findByRole('heading', { name: 'Đang xác nhận thanh toán' });

    (await screen.findByRole('button', { name: 'Kiểm tra lại trạng thái' })).click();
    expect(await screen.findByText('Đã thanh toán')).toBeInTheDocument();
    expect(orderCalls()).toHaveLength(2);
  });

  it('reports a network failure instead of showing a payment state', async () => {
    fetchMock.mockImplementation(async () => { throw new TypeError('offline'); });
    renderAt('/payment/return', <PaymentReturnPage />);

    expect(await screen.findByText('Tạm thời chưa tải được đơn hàng')).toBeInTheDocument();
    expect(screen.queryByText('Đã thanh toán')).not.toBeInTheDocument();
  });

  it('tells the buyer to check their orders when the redirect carries no session pointer', async () => {
    fetchMock.mockImplementation(async () => { throw new Error('should not call the API'); });
    checkoutStorage.forgetOrder();
    renderAt('/payment/return', <PaymentReturnPage />);

    expect(await screen.findByText('Chưa tìm thấy đơn hàng')).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe('PayPal browser return', () => {
  it('navigates to checkout step 4 immediately without waiting for capture, still sends it in the background', async () => {
    let resolveCapture!: (value: Response) => void;
    fetchMock.mockImplementation((url: string) => {
      if (paths(url).endsWith('/api/payments/paypal/capture')) {
        return new Promise<Response>((resolve) => { resolveCapture = resolve; });
      }
      if (paths(url).endsWith('/api/booking/orders/order-1')) return Promise.resolve(raw(order('Paid')));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return?token=PAYPAL-ORDER-1&PayerID=PAYER1', <PayPalReturnPage />);

    // Capture còn đang treo nhưng bước 4 đã hiện: điều hướng không bị chặn bởi capture.
    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1?step=4&provider=paypal');
    const capture = fetchMock.mock.calls.find(([url]) => paths(url).endsWith('/capture'))!;
    // `orderToken` là ProviderReference (token của PayPal), KHÔNG phải orderId hệ thống.
    expect(bodyOf(capture)).toEqual({ orderToken: 'PAYPAL-ORDER-1' });
    expect(methodOf(capture)).toBe('POST');
    expect(orderCalls()).toHaveLength(0);

    // Khi capture về thì kết quả vẫn được persist cho checkout.
    resolveCapture(raw({ status: 'Pending', transactionReference: null }));
    await vi.waitFor(() => expect(checkoutStorage.paypalReturn('hold-1')).toMatchObject({ captureStatus: 'Pending' }));
  });

  it('persists the capture result without treating it as the server payment status', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/payments/paypal/capture')) {
        return raw({ status: 'Succeeded', transactionReference: 'CAP-1' });
      }
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1?step=4&provider=paypal');
    await vi.waitFor(() => expect(checkoutStorage.paypalReturn('hold-1')).toMatchObject({ captureStatus: 'Succeeded' }));
    expect(orderCalls()).toHaveLength(0);
  });

  it('treats an unknown capture outcome as still-pending, not as a failure', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/payments/paypal/capture')) {
        return raw({ status: 'UnknownPendingReconciliation' }, 202);
      }
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1?step=4&provider=paypal');
    await vi.waitFor(() => expect(checkoutStorage.paypalReturn('hold-1')).toMatchObject({ captureStatus: 'UnknownPendingReconciliation' }));
  });

  it('returns to the checkout payment choice on cancel without capturing', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/cancel?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1');
    expect(screen.getByTestId('route-probe')).not.toHaveTextContent('step=4');
    expect(orderCalls()).toHaveLength(0);
    expect(fetchMock.mock.calls.some(([url]) => paths(url).includes('/capture'))).toBe(false);
  });

  it('skips capture when PayPal returned no token', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return', <PayPalReturnPage />);

    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1?step=4&provider=paypal');
    expect(checkoutStorage.paypalReturn('hold-1')).toMatchObject({ captureError: expect.stringContaining('không trả về mã giao dịch') });
    expect(fetchMock.mock.calls.some(([url]) => paths(url).includes('/capture'))).toBe(false);
  });

  it('asks the user to re-check when capture itself fails, without inventing a status', async () => {
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/payments/paypal/capture')) return raw({ error: 'order_token_required' }, 400);
      if (paths(url).endsWith('/api/booking/orders/order-1')) return raw(order('PendingPayment'));
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    expect(await screen.findByTestId('route-probe')).toHaveTextContent('/checkout/hold-1?step=4&provider=paypal');
    await vi.waitFor(() => expect(checkoutStorage.paypalReturn('hold-1')).toMatchObject({ captureError: expect.stringContaining('Chưa gửi được yêu cầu capture') }));
  });

  it('still captures when the session lost the order id — capture only needs the token', async () => {
    checkoutStorage.forgetOrder();
    fetchMock.mockImplementation(async (url: string) => {
      if (paths(url).endsWith('/api/payments/paypal/capture')) return raw({ status: 'Succeeded', transactionReference: 'TX-9' });
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/return?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    expect(await screen.findByText('Chưa tìm thấy đơn hàng')).toBeInTheDocument();
    await vi.waitFor(() => {
      const capture = fetchMock.mock.calls.find(([url]) => paths(url).endsWith('/capture'))!;
      expect(bodyOf(capture)).toEqual({ orderToken: 'PAYPAL-ORDER-1' });
    });
    // Chỉ bước đọc trạng thái đơn mới thiếu được, và phải nói rõ là thiếu mã đơn.
    expect(orderCalls()).toHaveLength(0);
    expect(screen.getByText(/chưa đủ thông tin để tìm đơn hàng/)).toBeInTheDocument();
  });

  it('does not capture on cancel even when the order id is missing', async () => {
    checkoutStorage.forgetOrder();
    fetchMock.mockImplementation(async (url: string) => {
      throw new Error(`unexpected request ${url}`);
    });
    renderAt('/payment/paypal/cancel?token=PAYPAL-ORDER-1', <PayPalReturnPage />);

    await screen.findByText('Bạn đã rời bước thanh toán');
    expect(fetchMock.mock.calls.some(([url]) => paths(url).includes('/capture'))).toBe(false);
  });
});
