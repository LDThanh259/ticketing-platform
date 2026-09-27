import { useSearchParams } from 'react-router-dom';
import { checkoutStorage } from '../checkout/checkoutStorage';
import { OrderStatusCard } from './OrderStatusCard';
import './payment.css';

/**
 * VNPay browser return — CHỈ hiển thị, KHÔNG capture.
 *
 * Cấu hình `VNPay__ReturnUrl` trỏ về `/payment/return`; provider gửi kèm
 * `vnp_TxnRef` (= `ProviderReference` của attempt), `vnp_ResponseCode`… Giá trị
 * trong query KHÔNG phải bằng chứng thanh toán: nguồn xác nhận là IPN mà server
 * nhận và xử lý. Trang này chỉ đọc trạng thái đơn từ `GET /api/booking/orders/{id}`.
 */
export function PaymentReturnPage() {
  const [params] = useSearchParams();
  const orderId = checkoutStorage.order()?.orderId ?? '';

  return (
    <main className="payment-page">
      <section className="payment-panel">
        <p className="payment-eyebrow">VNPay</p>
        <h1>Đã quay lại từ VNPay</h1>
        <p className="payment-muted">
          Kết quả trên trình duyệt chỉ mang tính thông báo. Máy chủ xác nhận thanh toán qua IPN của VNPay nên trạng
          thái dưới đây được đọc lại từ máy chủ, không suy ra từ tham số URL.
        </p>

        {orderId ? (
          <OrderStatusCard orderId={orderId} />
        ) : (
          <p role="alert" className="payment-error">
            Không có thông tin đơn hàng trong phiên trình duyệt này. Vui lòng mở danh sách đơn để kiểm tra trạng
            thái thanh toán.
          </p>
        )}

        <dl className="payment-fields">
          <div><dt>Mã giao dịch VNPay</dt><dd>{params.get('vnp_TxnRef') ?? '-'}</dd></div>
          <div><dt>Mã giao dịch</dt><dd>{params.get('vnp_TransactionNo') ?? '-'}</dd></div>
        </dl>
      </section>
    </main>
  );
}
