import { useEffect, useState } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import { paymentApi } from '../shared/bookingApi';
import { checkoutStorage } from '../checkout/checkoutStorage';
import { OrderStatusCard } from './OrderStatusCard';
import './payment.css';

/**
 * PayPal return/cancel.
 *
 * Return: PayPal gửi `token` = checkout order id của PayPal, cũng chính là
 * `ProviderReference` mà backend lưu — `POST /api/payments/paypal/capture` tra
 * cứu attempt theo đúng giá trị đó (`orderToken`) cộng với session đăng nhập của
 * actor, KHÔNG phải orderId của hệ thống. Nên capture chỉ cần `token`.
 * Sau khi capture, trạng thái vẫn được đọc từ `GET /api/booking/orders/{id}`; đọc
 * bước này mới là chỗ duy nhất cần orderId từ storage.
 *
 * Cancel: không gọi capture. Chỉ đọc trạng thái đơn.
 *
 * Capture KHÔNG bao giờ tự ghi `Paid` — nguồn xác nhận là webhook PayPal đã verify
 * (xem `PaymentEndpoints.CapturePayPalPayment`).
 */
export function PayPalReturnPage() {
  const [params] = useSearchParams();
  // Đọc từ router chứ không từ `window.location` để cùng một route-path là nguồn
  // sự thật cho cả App và test.
  const cancelled = useLocation().pathname.endsWith('/cancel');
  const token = params.get('token') ?? '';
  const orderId = checkoutStorage.order()?.orderId ?? '';
  const [captureNote, setCaptureNote] = useState('');

  useEffect(() => {
    // Capture KHÔNG cần orderId: backend tra attempt bằng `orderToken` + session đăng nhập.
    // Thiếu mã đơn trong storage (tab mới, storage bị chặn…) vẫn phải gửi capture —
    // bỏ qua nó nghĩa là bỏ lỡ bước provider-side hoàn toàn hợp lệ.
    if (cancelled || !token) return;
    let active = true;
    paymentApi
      .capturePaypal(token)
      .then((result) => {
        if (!active) return;
        setCaptureNote(`Đã gửi yêu cầu capture (${result.status}). Việc ghi nhận thanh toán vẫn do webhook đã xác minh quyết định.`);
      })
      .catch(() => {
        if (!active) return;
        // Không kết luận thất bại: timeout/không tìm thấy attempt đều có thể còn chờ webhook.
        setCaptureNote('Không gửi được yêu cầu capture tới máy chủ. Trạng thái thực tế vẫn được đọc lại từ máy chủ bên dưới.');
      });
    return () => {
      active = false;
    };
  }, [cancelled, token]);

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">PayPal</p>
        <h1>{cancelled ? 'Đã hủy thanh toán tại PayPal' : 'Đã quay lại từ PayPal'}</h1>
        <p className="payment-muted">
          {cancelled
            ? 'Bạn đã hủy ở PayPal nên không có giao dịch nào được ghi nhận. Trạng thái đơn vẫn được đọc từ máy chủ.'
            : 'Thanh toán chỉ được ghi nhận khi webhook PayPal đã xác minh. Trình duyệt không tự đánh dấu đã thanh toán.'}
        </p>

        {captureNote && <p role="status" className="payment-muted">{captureNote}</p>}

        {orderId ? (
          <OrderStatusCard orderId={orderId} />
        ) : (
          <p role="alert" className="payment-error">
            {token
              ? 'Đã gửi yêu cầu capture, nhưng phiên trình duyệt này không còn mã đơn nên không đọc được trạng thái thanh toán. Vui lòng mở danh sách đơn để kiểm tra.'
              : 'Không có thông tin đơn hàng trong phiên trình duyệt này. Vui lòng mở danh sách đơn để kiểm tra trạng thái thanh toán.'}
          </p>
        )}

        <dl className="payment-fields">
          <div><dt>PayPal order token</dt><dd>{token || '-'}</dd></div>
          <div><dt>Payer ID</dt><dd>{params.get('PayerID') ?? '-'}</dd></div>
        </dl>
      </section>
    </main>
  );
}
