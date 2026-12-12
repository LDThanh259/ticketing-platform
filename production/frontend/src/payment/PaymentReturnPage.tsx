import { Navigate } from 'react-router-dom';
import { checkoutStorage } from '../checkout/checkoutStorage';
import { CheckoutResult } from '../checkout/CheckoutResult';
import '../checkout/checkout.css';

/**
 * VNPay browser return — CHỈ hiển thị, KHÔNG capture.
 *
 * Cấu hình `VNPay__ReturnUrl` trỏ về `/payment/return`; provider gửi kèm
 * `vnp_TxnRef` (= `ProviderReference` của attempt), `vnp_ResponseCode`… Giá trị
 * trong query KHÔNG phải bằng chứng thanh toán: nguồn xác nhận là IPN mà server
 * nhận và xử lý. Trang này chỉ đọc trạng thái đơn từ `GET /api/booking/orders/{id}`.
 */
export function PaymentReturnPage() {
  const pointer = checkoutStorage.order();
  if (pointer?.holdId)
    return (
      <Navigate
        to={`/checkout/${encodeURIComponent(pointer.holdId)}?step=4&provider=vnpay`}
        replace
      />
    );
  return (
    <CheckoutResult
      title="Chưa tìm thấy đơn hàng"
      description="Liên kết thanh toán chưa đủ thông tin để tìm đơn hàng. Hãy mở ví vé bằng tài khoản đã đặt."
      notice="Nếu đã bị trừ tiền, liên hệ ban tổ chức kèm thông tin giao dịch."
    />
  );
}
