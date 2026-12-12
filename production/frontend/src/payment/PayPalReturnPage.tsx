import { useEffect, useRef } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { checkoutStorage } from '../checkout/checkoutStorage';
import '../checkout/checkout.css';
import { paymentApi } from '../shared/bookingApi';

/** PayPal callback: gửi capture (provider-side) rồi quay ngay về bước 4 của đơn hiện tại.
 *
 *  Capture chạy nền, KHÔNG chặn điều hướng: capture gọi tới PayPal ở phía server
 *  nên có thể mất vài giây, trong khi `Paid` không bao giờ được ghi từ capture —
 *  webhook PayPal đã verify mới là nguồn xác nhận và checkout bước 4 tự poll
 *  `GET /api/booking/orders/{id}`. Chờ capture xong mới navigate chỉ thêm độ trễ
 *  cảm nhận ở đoạn chuyển bước 3 -> 4. Kết quả capture (status/lỗi) vẫn được ghi
 *  vào storage khi nó về để checkout hiển thị/khôi phục đúng ngữ cảnh. */
export function PayPalReturnPage() {
  const [params] = useSearchParams();
  const location = useLocation();
  const navigate = useNavigate();
  const cancelled = location.pathname.endsWith('/cancel');
  const token = params.get('token') ?? '';
  const orderPointer = checkoutStorage.order();
  const orderId = orderPointer?.orderId ?? '';
  const holdId = orderPointer?.holdId ?? '';
  const startedRef = useRef(false);

  useEffect(() => {
    if (startedRef.current) return;
    startedRef.current = true;

    // Capture là bước provider-side bắt buộc (kích hoạt capture thật ở PayPal),
    // nhưng kết quả của nó không phải bằng chứng thanh toán. Gửi nền rồi navigate
    // ngay về bước 4; checkout poll trạng thái đơn từ server để kết luận.
    if (!cancelled && token) {
      void paymentApi
        .capturePaypal(token)
        .then((result) => {
          if (holdId)
            checkoutStorage.rememberPayPalReturn({
              holdId,
              cancelled,
              captureStatus: result.status,
            });
        })
        .catch(() => {
          if (holdId)
            checkoutStorage.rememberPayPalReturn({
              holdId,
              cancelled,
              captureError:
                'Chưa gửi được yêu cầu capture. Hãy kiểm tra trạng thái đơn trước khi thanh toán lại.',
            });
        });
    } else if (!cancelled && !token && holdId) {
      checkoutStorage.rememberPayPalReturn({
        holdId,
        cancelled,
        captureError: 'PayPal không trả về mã giao dịch để gửi yêu cầu capture.',
      });
    }

    if (orderId && holdId) {
      navigate(`/checkout/${holdId}${cancelled ? '' : '?step=4&provider=paypal'}`, {
        replace: true,
      });
    }
  }, [cancelled, holdId, navigate, orderId, token]);

  // Chỉ ở lại trang này khi không còn mã đơn/hold trong phiên để quay về checkout:
  // lúc đó không có bước 4 nào để hiện, giữ nguyên màn hình hướng dẫn cũ.
  if (!orderId || !holdId) {
    return (
      <main className="checkout-page mx-auto max-w-page px-4 py-12 text-ink">
        <section className="space-y-5 rounded-xl border border-[var(--checkout-line)] bg-[var(--checkout-panel)] p-5 sm:p-8" role="alert">
          <h1 className="text-[25px] font-bold sm:text-3xl">
            {cancelled ? 'Bạn đã rời bước thanh toán' : 'Chưa tìm thấy đơn hàng'}
          </h1>
          <p className="text-[15px] leading-relaxed text-muted">
            Liên kết thanh toán chưa đủ thông tin để tìm đơn hàng. Hãy mở ví vé bằng tài khoản đã đặt.
          </p>
          <p className="rounded-lg bg-amber-400/10 p-3.5 text-sm leading-6 text-amber-200">
            Nếu đã bị trừ tiền, liên hệ ban tổ chức kèm thông tin giao dịch. Bạn không cần thanh toán lại khi kết quả chưa rõ.
          </p>
        </section>
      </main>
    );
  }

  return null;
}
