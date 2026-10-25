import { useEffect, useState } from 'react';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { checkoutStorage } from '../checkout/checkoutStorage';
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
  const [returnResult, setReturnResult] = useState<{ cancelled: boolean; captureStatus?: string; captureError?: string } | null>(null);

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
            captureError = 'Chưa gửi được yêu cầu capture. Hãy kiểm tra trạng thái đơn trước khi thanh toán lại.';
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
    return () => { active = false; };
  }, [cancelled, holdId, navigate, orderId, token]);

  if (!returnResult) {
    return <main className="min-h-screen bg-[#090b0d] px-4 py-8 text-ink"><p className="mx-auto max-w-xl text-center text-sm text-muted">Đang quay lại bước thanh toán…</p></main>;
  }

  return (
    <main className="min-h-screen bg-[#090b0d] px-4 py-8 text-ink sm:py-14">
      <section className="mx-auto max-w-xl rounded-2xl border border-border bg-surface p-6 text-center sm:p-8">
        <h1 className="text-xl font-extrabold">Không tìm thấy đơn hàng trong phiên này</h1>
        <p className="mt-3 text-sm leading-6 text-muted">
          {returnResult.cancelled
            ? 'PayPal đã quay lại nhưng trình duyệt không còn mã đơn để mở lại checkout.'
            : 'PayPal đã quay lại, nhưng trình duyệt không còn mã đơn để hiển thị trạng thái xác minh. Đừng thanh toán lần nữa; hãy kiểm tra ví vé hoặc liên hệ ban tổ chức để đối soát.'}
        </p>
        {returnResult.captureError && <p role="alert" className="mt-4 rounded-xl border border-amber-400/30 bg-amber-400/10 px-4 py-3 text-left text-sm text-amber-200">{returnResult.captureError}</p>}
        {returnResult.captureStatus && <p className="mt-4 text-sm text-muted">Kết quả PayPal: {returnResult.captureStatus}.</p>}
        <div className="mt-6 flex flex-col gap-3 sm:flex-row sm:justify-center">
          <Link to="/account/tickets" className="inline-flex min-h-11 items-center justify-center rounded-xl bg-accent px-5 font-bold text-black">Kiểm tra ví vé</Link>
          <Link to="/catalog" className="inline-flex min-h-11 items-center justify-center rounded-xl border border-border px-5 font-bold text-ink">Danh sách sự kiện</Link>
        </div>
      </section>
    </main>
  );
}
