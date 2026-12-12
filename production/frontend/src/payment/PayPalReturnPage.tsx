import { useEffect, useState } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { checkoutStorage } from '../checkout/checkoutStorage';
import { CheckoutResult } from '../checkout/CheckoutResult';
import '../checkout/checkout.css';
import { paymentApi } from '../shared/bookingApi';

/** PayPal callback gửi capture rồi quay về bước thanh toán của đơn hiện tại. */
export function PayPalReturnPage() {
  const [params] = useSearchParams();
  const location = useLocation();
  const navigate = useNavigate();
  const cancelled = location.pathname.endsWith('/cancel');
  const token = params.get('token') ?? '';
  const orderPointer = checkoutStorage.order();
  const orderId = orderPointer?.orderId ?? '';
  const holdId = orderPointer?.holdId ?? '';
  const [returnResult, setReturnResult] = useState<{
    cancelled: boolean;
    captureStatus?: string;
    captureError?: string;
  } | null>(null);

  useEffect(() => {
    let active = true;
    const returnToCheckout = async () => {
      let captureStatus: string | undefined;
      let captureError: string | undefined;
      if (!cancelled) {
        if (!token) captureError = 'PayPal không trả về mã giao dịch để gửi yêu cầu capture.';
        else {
          try {
            captureStatus = (await paymentApi.capturePaypal(token)).status;
          } catch {
            captureError =
              'Chưa gửi được yêu cầu capture. Hãy kiểm tra trạng thái đơn trước khi thanh toán lại.';
          }
        }
      }

      if (!active) return;
      if (!orderId || !holdId) {
        setReturnResult({ cancelled, captureStatus, captureError });
        return;
      }
      const result = { cancelled, captureStatus, captureError };
      if (!cancelled) checkoutStorage.rememberPayPalReturn({ holdId, ...result });
      navigate(`/checkout/${holdId}${cancelled ? '' : '?step=4&provider=paypal'}`, {
        replace: true,
        state: { paypalReturn: result },
      });
    };

    void returnToCheckout();
    return () => {
      active = false;
    };
  }, [cancelled, holdId, navigate, orderId, token]);

  if (!returnResult) {
    return (
      <main className="checkout-page mx-auto max-w-page px-4 py-12 text-ink">
        <p className="mx-auto max-w-xl text-center text-sm text-muted">
          Đang quay lại bước thanh toán…
        </p>
      </main>
    );
  }

  return (
    <CheckoutResult
      title={returnResult.cancelled ? 'Bạn đã rời bước thanh toán' : 'Chưa tìm thấy đơn hàng'}
      description="Liên kết thanh toán chưa đủ thông tin để tìm đơn hàng. Hãy mở ví vé bằng tài khoản đã đặt."
      notice="Nếu đã bị trừ tiền, liên hệ ban tổ chức kèm thông tin giao dịch. Bạn không cần thanh toán lại khi kết quả chưa rõ."
    />
  );
}
