import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { bookingApi, type OrderView } from '../shared/bookingApi';
import { ORDER_STATUS_LABEL, isAwaitingVerification } from '../checkout/checkoutFlow';
import { formatMinor } from '../shared/money';
import { LoadingState } from '../components/ui/LoadingState';

type Phase = 'loading' | 'ready' | 'error';

/**
 * Bảng trạng thái đơn sau khi quay lại từ nhà cung cấp thanh toán.
 *
 * NGUYÊN TẮC: trạng thái hiển thị LUÔN đọc từ `GET /api/booking/orders/{id}`.
 * Query params của browser (`vnp_ResponseCode`, `token`, `PayerID`…) KHÔNG phải
 * bằng chứng thanh toán và không bao giờ được dùng để tự đánh `Paid`. Với VNPay,
 * nguồn xác nhận là IPN của server; với PayPal là webhook đã verify.
 */
export function OrderStatusCard({ orderId }: { orderId: string }) {
  const [phase, setPhase] = useState<Phase>('loading');
  const [order, setOrder] = useState<OrderView | null>(null);
  const [error, setError] = useState('');

  const refresh = useCallback((signal?: AbortSignal) => {
    setPhase('loading');
    bookingApi
      .getOrder(orderId, signal)
      .then((value) => {
        if (signal?.aborted) return;
        setOrder(value);
        setPhase('ready');
      })
      .catch((reason: unknown) => {
        if (signal?.aborted) return;
        setError(readError(reason));
        setPhase('error');
      });
  }, [orderId]);

  useEffect(() => {
    const abort = new AbortController();
    refresh(abort.signal);
    return () => abort.abort();
  }, [refresh]);

  if (phase === 'loading' && !order) return <LoadingState label="Đang kiểm tra trạng thái thanh toán..." />;

  return (
    <div className="space-y-4">
      {phase === 'error' && (
        <p role="alert" className="rounded-lg border border-red-500/30 bg-red-500/10 px-3 py-2 text-sm text-red-300">
          {error}
        </p>
      )}

      {order && (
        <div className="rounded-lg border border-border bg-base p-4 text-sm">
          <p className="flex justify-between gap-3">
            <span className="text-muted">Mã đơn</span>
            <code className="text-ink">{order.orderId}</code>
          </p>
          <p className="mt-2 flex justify-between gap-3">
            <span className="text-muted">Trạng thái</span>
            <strong className="text-ink">{ORDER_STATUS_LABEL[order.status] ?? order.status}</strong>
          </p>
          <p className="mt-2 flex justify-between gap-3">
            <span className="text-muted">Số tiền</span>
            <strong className="tabular-nums text-ink">{formatMinor(order.amountMinor, order.currency)}</strong>
          </p>
        </div>
      )}

      {order && isAwaitingVerification(order.status) && (
        <p role="status" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
          Đang chờ xác nhận thanh toán. Bạn có thể kiểm tra lại trạng thái; vui lòng chưa thanh toán thêm lần nữa.
        </p>
      )}

      {order?.status === 'Paid' && (
        <p role="status" className="rounded-lg border border-emerald-500/30 bg-emerald-500/10 px-3 py-2 text-sm text-emerald-200">
          Thanh toán đã được xác nhận. Vé sẽ xuất hiện trong ví vé sau khi phát hành.
        </p>
      )}

      {order && (
        <button type="button" disabled={phase === 'loading'} onClick={() => refresh()} className="min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-60">
          {phase === 'loading' ? 'Đang tải...' : 'Tải lại trạng thái'}
        </button>
      )}

      <Link to="/account/tickets" className="block text-sm text-accent">Mở ví vé của tôi</Link>
      <Link to="/catalog" className="block text-sm text-accent">Về danh sách sự kiện</Link>
    </div>
  );
}

function readError(reason: unknown): string {
  const status = (reason as { status?: number } | null)?.status;
  if (status === 401) return 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại để xem trạng thái đơn.';
  if (status === 404) return 'Không tìm thấy đơn hàng này trong phiên hiện tại.';
  return 'Không tải được trạng thái đơn. Vui lòng tải lại.';
}
