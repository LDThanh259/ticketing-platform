import { useCallback, useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { organizerApi, type OrganizerRevenueReport } from '../shared/organizerApi';
import { formatMinor } from '../shared/money';
import { orderStatusLabel, orderWasPaid } from '../shared/orderStatus';
import { operationError } from '../shared/operationErrors';

const payoutLabels: Record<string, string> = {
  Calculated: 'Đã tính',
  Reconciled: 'Đã đối soát',
  PayoutScheduled: 'Đã lên lịch',
  PayoutConfirmed: 'Đã thực nhận',
  Mixed: 'Nhiều trạng thái',
};
const button =
  'inline-flex min-h-11 items-center justify-center rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent disabled:opacity-50';
export default function EventFinancePage() {
  const { eventId = '', orgId = '' } = useParams();
  const [data, setData] = useState<OrganizerRevenueReport | null>(null);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      setData(null);
      try {
        const next = await organizerApi.getEventRevenueReport(eventId, {
          page,
          pageSize: 25,
          signal,
        });
        if (!signal?.aborted) setData(next);
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [eventId, page]
  );
  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
  const s = data?.summary;
  return (
    <EventWorkspace eventId={eventId} title={data?.event.title ?? 'Tài chính'} activeTab="finance">
      <WorkspaceState
        loading={loading}
        error={error}
        isEmpty={!data}
        emptyTitle="Chưa có dữ liệu tài chính"
        onRetry={() => void load()}
      >
        {data && s && (
          <section className="space-y-5 text-ink">
            <header className="flex flex-wrap items-start justify-between gap-3">
              <div>
                {/* Tiêu đề trang đã do EventWorkspace hiển thị ("Tài chính & đối soát"); không lặp lại. */}
                <p className="text-sm text-muted">
                  Doanh thu, phí và khoản phải trả từ các đơn hàng thực tế. Khoản phải trả chỉ là
                  thực nhận khi đã xác nhận chi trả.
                </p>
              </div>
              <button className={button} onClick={() => void load()} disabled={loading}>
                Tải lại
              </button>
            </header>
            <dl className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              {[
                ['Doanh thu gộp', s.grossRevenueMinor],
                ['Đã hoàn tiền', s.refundedRevenueMinor],
                ['Phí nền tảng', s.platformFeeMinor],
                ['Phí nền tảng đã hoàn', s.platformFeeRefundedMinor],
                ['Doanh thu sau hoàn', s.netRevenueMinor],
                ['Phí cổng thanh toán', s.providerFeeMinor],
                ['Khoản phải trả BTC', s.organizerPayableMinor],
              ].map(([label, value]) => (
                <div className="rounded-xl border border-border bg-surface p-4" key={String(label)}>
                  <dt className="text-sm text-muted">{label}</dt>
                  <dd className="mt-2 text-xl font-bold">
                    {value == null ? 'Chưa xác định' : formatMinor(Number(value), data.currency)}
                  </dd>
                </div>
              ))}
            </dl>
            <p className="text-sm text-muted">
              Phí cổng:{' '}
              {s.providerFeeStatus === 'Unknown'
                ? 'Chưa xác định'
                : s.providerFeeStatus === 'Reported'
                  ? 'Đã ghi nhận'
                  : 'Đã đối soát'}{' '}
              · Chi trả:{' '}
              {s.payoutStatus ? (payoutLabels[s.payoutStatus] ?? 'Chưa xác định') : 'Chưa xác định'}
            </p>
            <Link
              className={button}
              to={`/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}/orders`}
            >
              Mở đơn hàng & thanh toán
            </Link>
            <div className="space-y-3">
              <h2 className="text-lg font-bold">Chi tiết theo đơn</h2>
              {data.orders.items.length === 0 ? (
                <p className="text-sm text-muted">Chưa có đơn trong báo cáo.</p>
              ) : (
                data.orders.items.map((row) => (
                  <article
                    className="rounded-xl border border-border bg-surface p-4"
                    key={row.orderId}
                  >
                    {/* Cùng dạng mã ngắn "#5ca3f59e" với trang Đơn hàng; mã đầy đủ để ở title. */}
                    <p className="flex flex-wrap items-center gap-2 text-sm">
                      <span className="oc-mono font-semibold" title={row.orderId}>#{row.orderId.slice(0, 8)}</span>
                      <span className="text-muted">· {orderStatusLabel(row.status)}</span>
                    </p>
                    <dl className="mt-3 grid gap-3 text-sm sm:grid-cols-3">
                      <div>
                        <dt className="text-muted">Khách thanh toán</dt>
                        <dd>{formatMinor(row.buyerTotalMinor, row.currency)}</dd>
                      </div>
                      <div>
                        <dt className="text-muted">Khoản phải trả BTC</dt>
                        <dd>
                          {!orderWasPaid(row.status)
                            ? '—'
                            : row.organizerPayableMinor === null
                              ? 'Chưa xác định'
                              : formatMinor(row.organizerPayableMinor, row.currency)}
                        </dd>
                      </div>
                      <div>
                        <dt className="text-muted">Chi trả</dt>
                        <dd>
                          {!orderWasPaid(row.status)
                            ? 'Không áp dụng'
                            : row.payoutStatus ? (payoutLabels[row.payoutStatus] ?? 'Chưa xác định') : 'Chưa xác định'}
                        </dd>
                      </div>
                    </dl>
                  </article>
                ))
              )}
            </div>
            {data.orders.totalCount > 25 && <nav className="flex gap-3" aria-label="Phân trang tài chính">
              <button
                className={button}
                disabled={page <= 1 || loading}
                onClick={() => setPage(page - 1)}
              >
                Trang trước
              </button>
              <button
                className={button}
                disabled={page * 25 >= data.orders.totalCount || loading}
                onClick={() => setPage(page + 1)}
              >
                Trang sau
              </button>
            </nav>}
          </section>
        )}
      </WorkspaceState>
    </EventWorkspace>
  );
}
