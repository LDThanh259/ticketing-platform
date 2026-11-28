import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { RefreshCw, Ticket, Wallet } from 'lucide-react';
import { apiFetch } from '../shared/apiClient.v2';
import { operationError } from '../shared/operationErrors';
import type { components } from '../shared/api.generated';
import { useAuth } from '../shared/auth';
import { requireOrganizationHeaders } from '../shared/organizationContext';
import { formatMinor, fromMinor, minorUnitDigits, toMinor } from '../shared/money';
import { formatDateTime } from '../admin/catalogLabels';
import { DataState, KpiCard, KpiRow, PageHeader, Pagination, StatusBadge } from '../admin/ui';
import EventWorkspace from '../organizer/EventWorkspace';
import OrganizerLayout, { ORGANIZER_NAV_ROUTES } from '../organizer/OrganizerLayout';
import { ClipboardList } from 'lucide-react';

/** Một trang danh sách đơn. Dùng chung cho request và cho `pageCount`. */
const PAGE_SIZE = 25;

const field =
  'min-h-11 w-full rounded-lg border border-border bg-base px-3 py-2 text-sm text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent';
const button =
  'inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:cursor-not-allowed disabled:opacity-50';
const statuses: Record<string, string> = {
  PendingPayment: 'Chờ thanh toán',
  Paid: 'Đã thanh toán',
  Expired: 'Hết hạn',
  LateSuccessRefundPending: 'Tiền đến muộn, chờ hoàn',
  RefundPending: 'Chờ hoàn tiền',
  Refunded: 'Đã hoàn tiền',
};
type OrderRow = components['schemas']['OperatorOrder'];
type OrderPage = components['schemas']['OperatorOrderPage'];
type Action = 'manual-payment' | 'issue-tickets' | 'reconcile-payment';
const paymentStatuses: Record<string, string> = {
  Pending: 'Đang chờ',
  Paid: 'Đã thu tiền',
  Expired: 'Hết hạn',
  Refunded: 'Đã hoàn tiền',
  UnknownPendingReconciliation: 'Chờ đối soát',
};

function reconciliationNotice(outcome?: string, providerStatus?: string): string {
  if (outcome === 'Settled')
    return 'Cổng đã xác minh thanh toán. Hệ thống đã ghi nhận và xếp lịch phát hành vé.';
  if (outcome === 'LateSuccessRefundPending')
    return 'Tiền đến sau hạn giữ chỗ: đã chuyển sang hàng chờ hoàn tiền, không phát hành vé.';
  if (outcome === 'AlreadyResolved' || outcome === 'Duplicate')
    return 'Giao dịch đã được xử lý trước đó. Danh sách đơn đã được tải lại.';
  if (outcome !== 'StillRequiresReview')
    return 'Chưa đủ điều kiện xác nhận thanh toán. Cần kiểm tra số tiền, mã giao dịch và tồn kho trong hàng chờ rà soát.';
  const status =
    providerStatus === 'Pending'
      ? 'đang chờ'
      : providerStatus === 'Failed'
        ? 'không thành công'
        : 'chưa xác định';
  return `Cổng trả kết quả ${status}. Chưa ghi nhận thanh toán mới cho đơn này.`;
}

export function OrdersPage({
  eventId,
  organizerManagement = false,
}: {
  eventId?: string;
  organizerManagement?: boolean;
}) {
  const { hasPermission } = useAuth();
  const [params, setParams] = useSearchParams();
  const [search, setSearch] = useState(params.get('q') ?? '');
  const q = params.get('q') ?? '';
  const status = params.get('status') ?? '';
  const page = Math.max(1, Number(params.get('page')) || 1);
  const [detailId, setDetailId] = useState<string | null>(null);
  const [eventFilter, setEventFilter] = useState('');
  const [data, setData] = useState<OrderPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const locked = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [selection, setSelection] = useState<{ row: OrderRow; action: Action } | null>(null);
  const [method, setMethod] = useState('BankTransfer');
  const [reference, setReference] = useState('');
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const actionHeading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (selection) actionHeading.current?.focus();
  }, [selection]);
  const base = eventId
    ? `/api/catalog/events/mine/${encodeURIComponent(eventId)}/orders`
    : organizerManagement
      ? '/api/catalog/events/mine/orders'
      : '/api/admin/orders';
  const headers = useCallback(
    () => (eventId || organizerManagement ? requireOrganizationHeaders() : {}),
    [eventId, organizerManagement]
  );
  const can = (global: string, org: string) =>
    hasPermission(eventId || organizerManagement ? org : global);
  const canManual = can(
    'financial.payments.confirm.manual.global',
    'financial.payments.confirm.manual.org'
  );
  const canIssue = can('ticketing.tickets.issue.global', 'ticketing.tickets.issue.org');
  const canReconcile = can('financial.payments.review.global', 'financial.payments.review.org');

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError('');
      // Không xoá `data` trước mỗi lần tải: đổi bộ lọc / sang trang chỉ cần
      // tải lại tại chỗ, danh sách cũ vẫn ở nguyên vị trí và không mất scroll.
      try {
        const query = new URLSearchParams({
          q,
          status,
          page: String(page),
          pageSize: String(PAGE_SIZE),
        });
        const next = await apiFetch<OrderPage>(`${base}?${query}`, { signal, headers: headers() });
        if (!signal?.aborted) setData(next);
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [base, headers, page, q, status]
  );
  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
  useEffect(() => {
    setDetailId(null);
    setEventFilter('');
  }, [base, page, q, status]);
  useEffect(() => {
    if (!organizerManagement) return;
    const refreshForOrganization = () => {
      setSelection(null);
      void load();
    };
    window.addEventListener('ticketing:organization-changed', refreshForOrganization);
    return () =>
      window.removeEventListener('ticketing:organization-changed', refreshForOrganization);
  }, [load, organizerManagement]);
  const filter = (values: Record<string, string>) => {
    setSelection(null);
    setNotice('');
    const next = new URLSearchParams(params);
    for (const [key, value] of Object.entries(values)) {
      if (value) next.set(key, value);
      else next.delete(key);
    }
    if (!('page' in values)) next.set('page', '1');
    setParams(next);
  };
  const select = (row: OrderRow, action: Action) => {
    setSelection({ row, action });
    setReference('');
    setReason('');
    setConfirmed(false);
    setNotice('');
    setError('');
    setAmount(String(fromMinor(row.amountMinor, row.currency)));
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!selection || !confirmed || locked.current) return;
    const { row, action } = selection;
    if (
      (action !== 'reconcile-payment' && !reason.trim()) ||
      (action === 'manual-payment' && !reference.trim())
    ) {
      setError('Vui lòng nhập đầy đủ mã biên nhận và lý do cho thao tác đã chọn.');
      return;
    }
    const amountMinor = toMinor(Number(amount), row.currency);
    if (
      action === 'manual-payment' &&
      (!Number.isSafeInteger(amountMinor) || amountMinor !== row.amountMinor)
    ) {
      setError('Số tiền thực nhận phải khớp tổng đơn.');
      return;
    }
    locked.current = true;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      const result = await apiFetch<{
        created?: number;
        alreadyIssued?: number;
        outcome?: string;
        providerStatus?: string;
      }>(`${base}/${encodeURIComponent(row.orderId)}/${action}`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(
          action === 'manual-payment'
            ? {
                method,
                reference: reference.trim(),
                amountMinor,
                currency: row.currency,
                reason: reason.trim(),
              }
            : action === 'issue-tickets'
              ? { reason: reason.trim() }
              : {}
        ),
      });
      setSelection(null);
      setNotice(
        action === 'issue-tickets'
          ? `Đã phát hành ${result.created ?? 0} vé mới; ${result.alreadyIssued ?? 0} vé đã có trước đó.`
          : action === 'manual-payment'
            ? 'Đã xác nhận biên nhận. Vé được phát hành tự động; tải lại để xem tiến độ hoặc dùng Phát hành vé khi cần.'
            : reconciliationNotice(result.outcome, result.providerStatus)
      );
      await load();
    } catch (e) {
      setError(operationError(e));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  };
  const selected = selection?.row;
  const pageCount = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  return (
    <section className="t-stack text-ink" aria-label="Đơn hàng & phát hành vé">
      <PageHeader
        eyebrow="Tài chính"
        title="Đơn hàng và vé"
        description="Theo dõi thanh toán, phát hành vé và xử lý từng đơn."
        actions={
          <button
            className="btn btn-secondary"
            disabled={loading || busy}
            onClick={() => {
              setSelection(null);
              void load();
            }}
          >
            <RefreshCw size={16} aria-hidden="true" />
            Tải lại
          </button>
        }
      />
      {!eventId && !organizerManagement && (
        <KpiRow>
          <KpiCard label="Tổng kết quả" value={loading ? '…' : (data?.total ?? '—')} />
          <KpiCard label="Đã tải" value={loading ? '…' : (data?.items.length ?? '—')} />
          <KpiCard
            label="Vé còn thiếu · trang này"
            value={
              loading
                ? '…'
                : (data?.items
                    .filter((row) => row.status === 'Paid')
                    .reduce(
                      (sum, row) => sum + Math.max(0, row.ticketQuantity - row.issuedTickets),
                      0
                    ) ?? '—')
            }
          />
          <KpiCard
            label="Tiền tệ · trang này"
            value={[...new Set(data?.items.map((row) => row.currency) ?? [])].join(' · ') || '—'}
          />
        </KpiRow>
      )}
      {error && (
        <p role="alert" className="ui-error-banner">
          {error}
        </p>
      )}
      {notice && (
        <p role="status" className="rounded-xl border border-accent/40 bg-accent/10 p-4 text-sm">
          {notice}
        </p>
      )}
      <form
        className="pen-toolbar"
        onSubmit={(e) => {
          e.preventDefault();
          filter({ q: search.trim() });
        }}
      >
        <label className="grid gap-1 text-sm">
          Tìm mã đơn hoặc tên sự kiện
          <input
            className={field}
            value={search}
            maxLength={100}
            onChange={(e) => setSearch(e.target.value)}
            disabled={busy}
          />
        </label>
        <label className="grid gap-1 text-sm">
          Trạng thái
          <select
            className={field}
            value={status}
            disabled={busy}
            onChange={(e) => filter({ status: e.target.value })}
          >
            <option value="">Tất cả</option>
            {Object.entries(statuses).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </select>
        </label>
        {!eventId && !organizerManagement && (
          <label className="grid gap-1 text-sm">
            Sự kiện trong trang
            <select
              className={field}
              value={eventFilter}
              onChange={(e) => setEventFilter(e.target.value)}
            >
              <option value="">Tất cả sự kiện</option>
              {[...new Set(data?.items.map((row) => row.eventName ?? 'Đơn mua vé') ?? [])].map(
                (name) => (
                  <option key={name}>{name}</option>
                )
              )}
            </select>
          </label>
        )}
        <button className={button + ' self-end'} disabled={busy}>
          Tìm kiếm
        </button>
      </form>
      {!eventId && !organizerManagement && (
        <Link className="pen-detail-link" to="/admin/payment-review">
          Mở hàng chờ ngoại lệ và hoàn tiền →
        </Link>
      )}
      {!eventId && !organizerManagement && data && data.items.length > 0 && !detailId && (
        <>
          <section className="t-panel pen-desktop-table">
            <div className="t-panel-hd">
              <div>
                <h2 className="t-panel-t">Danh sách đơn hàng</h2>
                <p className="t-panel-x">Không gộp tổng tiền khác loại tiền tệ</p>
              </div>
            </div>
            <table className="t-tbl">
              <thead>
                <tr>
                  <th>Đơn hàng · sự kiện</th>
                  <th>Giá trị</th>
                  <th>Trạng thái</th>
                  <th>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {data.items
                  .filter((row) => !eventFilter || (row.eventName ?? 'Đơn mua vé') === eventFilter)
                  .map((row) => (
                    <tr key={row.orderId}>
                      <td>
                        <strong>{row.eventName ?? 'Đơn mua vé'}</strong>
                        <div className="t-cell-sub">
                          {row.orderId.slice(0, 8)} · {row.issuedTickets}/{row.ticketQuantity} vé
                        </div>
                      </td>
                      <td>{formatMinor(row.amountMinor, row.currency)}</td>
                      <td>
                        <StatusBadge
                          tone={
                            row.status === 'Paid'
                              ? 'success'
                              : row.status === 'PendingPayment'
                                ? 'warning'
                                : 'neutral'
                          }
                        >
                          {statuses[row.status] ?? row.status}
                        </StatusBadge>
                      </td>
                      <td>
                        <button
                          className="pen-detail-link"
                          onClick={() => setDetailId(row.orderId)}
                        >
                          Chi tiết →
                        </button>
                      </td>
                    </tr>
                  ))}
              </tbody>
            </table>
          </section>
          <div className="pen-mobile-list">
            {data.items
              .filter((row) => !eventFilter || (row.eventName ?? 'Đơn mua vé') === eventFilter)
              .map((row) => (
                <article className="pen-mobile-card" key={row.orderId}>
                  <h2>{row.eventName ?? 'Đơn mua vé'}</h2>
                  <span className="pen-muted">
                    {row.orderId.slice(0, 8)} · {row.issuedTickets}/{row.ticketQuantity} vé
                  </span>
                  <strong>{formatMinor(row.amountMinor, row.currency)}</strong>
                  <StatusBadge tone={row.status === 'Paid' ? 'success' : 'neutral'}>
                    {statuses[row.status] ?? row.status}
                  </StatusBadge>
                  <button className="pen-detail-link" onClick={() => setDetailId(row.orderId)}>
                    Chi tiết →
                  </button>
                </article>
              ))}
          </div>
          {eventFilter && !data.items.some((row) => row.eventName === eventFilter) && (
            <DataState tone="empty" title="Không có đơn trong sự kiện này ở trang hiện tại" />
          )}
        </>
      )}
      {detailId && (
        <div className="pen-actions">
          <button
            className="btn btn-secondary"
            onClick={() => {
              setDetailId(null);
              setSelection(null);
            }}
          >
            ← Về danh sách đơn hàng
          </button>
        </div>
      )}
      {selection && selected && (
        <form
          onSubmit={(e) => void submit(e)}
          className="space-y-4 rounded-xl border border-accent/50 bg-surface p-5"
          aria-label="Xác nhận thao tác đơn hàng"
        >
          <h2 ref={actionHeading} tabIndex={-1} className="scroll-mt-24 text-lg font-bold">
            {selection.action === 'manual-payment'
              ? 'Xác nhận biên nhận thanh toán'
              : selection.action === 'issue-tickets'
                ? 'Phát hành vé cho đơn đã thanh toán'
                : 'Đối soát với cổng thanh toán'}
          </h2>
          <p className="break-all text-sm text-muted">
            Đơn {selected.orderId} · {formatMinor(selected.amountMinor, selected.currency)} ·{' '}
            {selected.eventName}
          </p>
          {selection.action === 'manual-payment' && (
            <>
              <p className="text-sm text-muted">
                Chỉ xác nhận sau khi đã kiểm tra tiền thực nhận. Đơn phải còn hạn giữ chỗ và chưa có
                phiên thanh toán online.
              </p>
              <div className="grid gap-3 sm:grid-cols-3">
                <label className="grid gap-1 text-sm">
                  Hình thức
                  <select
                    className={field}
                    disabled={busy}
                    value={method}
                    onChange={(e) => setMethod(e.target.value)}
                  >
                    <option value="BankTransfer">Chuyển khoản</option>
                    <option value="Cash">Tiền mặt</option>
                  </select>
                </label>
                <label className="grid gap-1 text-sm">
                  Mã giao dịch / phiếu thu
                  <input
                    className={field}
                    disabled={busy}
                    required
                    maxLength={100}
                    value={reference}
                    onChange={(e) => setReference(e.target.value)}
                  />
                </label>
                <label className="grid gap-1 text-sm">
                  Thực nhận ({selected.currency})
                  <input
                    className={field}
                    type="number"
                    min="0"
                    step={10 ** -minorUnitDigits(selected.currency)}
                    disabled={busy}
                    required
                    value={amount}
                    onChange={(e) => setAmount(e.target.value)}
                  />
                </label>
              </div>
            </>
          )}
          {selection.action !== 'reconcile-payment' && (
            <label className="grid gap-1 text-sm">
              Lý do / bằng chứng đã kiểm tra
              <textarea
                className={field}
                required
                maxLength={500}
                disabled={busy}
                value={reason}
                onChange={(e) => setReason(e.target.value)}
              />
            </label>
          )}
          <label className="flex min-h-11 items-center gap-3 text-sm">
            <input
              type="checkbox"
              required
              checked={confirmed}
              disabled={busy}
              onChange={(e) => setConfirmed(e.target.checked)}
            />
            Tôi đã kiểm tra đúng đơn hàng và đồng ý thực hiện thao tác này.
          </label>
          <div className="flex flex-wrap gap-3">
            <button className="btn btn-primary min-h-11" disabled={busy || !confirmed}>
              {busy ? 'Đang xử lý…' : 'Xác nhận thực hiện'}
            </button>
            <button
              className={button}
              type="button"
              disabled={busy}
              onClick={() => setSelection(null)}
            >
              Hủy
            </button>
          </div>
        </form>
      )}
      {!data && loading && <DataState tone="loading" title="Đang tải đơn hàng…" />}
      {data && (
        <>
          {data.items.length === 0 ? (
            <DataState
              tone="empty"
              title="Không có đơn phù hợp"
              description="Khách cần tạo đơn và giữ chỗ trước khi xác nhận thanh toán."
            />
          ) : (
            <div className="space-y-3">
              {data.items
                .filter((row) => eventId || organizerManagement || row.orderId === detailId)
                .map((row) => (
                  <article
                    className="rounded-xl border border-border bg-surface p-4 sm:p-5"
                    key={row.orderId}
                  >
                    <div className="flex flex-wrap justify-between gap-3">
                      <div>
                        <h2 className="font-semibold">{row.eventName ?? 'Đơn mua vé'}</h2>
                        <p className="mt-1 break-all text-[13px] text-muted" title={row.orderId}>
                          {row.orderId}
                        </p>
                      </div>
                      <strong>{formatMinor(row.amountMinor, row.currency)}</strong>
                    </div>
                    <dl className="my-4 grid gap-3 text-sm sm:grid-cols-2 xl:grid-cols-4">
                      <div>
                        <dt className="text-muted">Trạng thái đơn</dt>
                        <dd className="mt-1 font-semibold">{statuses[row.status] ?? row.status}</dd>
                      </div>
                      <div>
                        <dt className="text-muted">Thanh toán</dt>
                        <dd className="mt-1">
                          {row.paymentProvider === 'Cash'
                            ? 'Tiền mặt'
                            : row.paymentProvider === 'BankTransfer'
                              ? 'Chuyển khoản'
                              : (row.paymentProvider ?? 'Chưa tạo phiên')}
                          {row.paymentStatus &&
                            ` · ${paymentStatuses[row.paymentStatus] ?? 'Cần kiểm tra'}`}
                        </dd>
                      </div>
                      <div>
                        <dt className="text-muted">Vé đã phát hành</dt>
                        <dd className="mt-1">
                          {row.issuedTickets} / {row.ticketQuantity}
                        </dd>
                      </div>
                      <div>
                        <dt className="text-muted">Hạn thanh toán</dt>
                        <dd className="mt-1">{formatDateTime(row.expiresAt)}</dd>
                      </div>
                    </dl>
                    <div className="flex flex-wrap gap-2">
                      {(!organizerManagement || !!eventId) &&
                        canManual &&
                        row.status === 'PendingPayment' &&
                        !row.hasPaymentAttempt && (
                          <button
                            className="btn btn-primary"
                            disabled={busy}
                            onClick={() => select(row, 'manual-payment')}
                          >
                            <Wallet size={16} aria-hidden="true" />
                            Xác nhận tiền đã nhận
                          </button>
                        )}
                      {(!organizerManagement || !!eventId) && canIssue && row.status === 'Paid' && (
                        <button
                          className={button}
                          disabled={busy}
                          onClick={() => select(row, 'issue-tickets')}
                        >
                          <Ticket size={16} aria-hidden="true" />
                          {row.issuedTickets < row.ticketQuantity
                            ? 'Phát hành vé còn thiếu'
                            : 'Kiểm tra / phát hành lại'}
                        </button>
                      )}
                      {(!organizerManagement || !!eventId) &&
                        canReconcile &&
                        row.paymentProvider === 'PayPal' &&
                        !['Refunded', 'RefundPending'].includes(row.status) && (
                          <button
                            className={button}
                            disabled={busy}
                            onClick={() => select(row, 'reconcile-payment')}
                          >
                            <RefreshCw size={16} aria-hidden="true" />
                            Đối soát cổng thanh toán
                          </button>
                        )}
                      {!eventId &&
                        !organizerManagement &&
                        hasPermission('financial.payouts.manage.global') && (
                          <Link
                            className={button}
                            to={`/admin/payouts?orderId=${encodeURIComponent(row.orderId)}`}
                          >
                            Chi trả ban tổ chức
                          </Link>
                        )}
                    </div>
                  </article>
                ))}
            </div>
          )}
          {data.items.length > 0 && (
            <Pagination
              page={page}
              pageCount={pageCount}
              onChange={(next) => filter({ page: String(next) })}
              summary={`${data.total.toLocaleString('vi-VN')} đơn · Trang ${page}/${pageCount}`}
            />
          )}
        </>
      )}
    </section>
  );
}

export default function OrganizerOrdersPage() {
  const { eventId = '', orgId = '' } = useParams();
  return (
    <EventWorkspace eventId={eventId} title="Đơn hàng" activeTab="orders">
      <OrdersPage eventId={eventId} key={`${orgId}:${eventId}`} />
    </EventWorkspace>
  );
}

export function OrganizerOrderPortfolioPage() {
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const eventId = params.get('eventId') || undefined;
  return (
    <OrganizerLayout
      activeItem="orders"
      title={
        <div className="flex items-center gap-3">
          <ClipboardList className="h-5 w-5 text-[#22c55e]" aria-hidden="true" />
          <span className="text-lg font-black text-white">Đơn hàng</span>
        </div>
      }
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="w-full px-5 py-6 sm:px-7">
        <OrdersPage organizerManagement eventId={eventId} key={eventId ?? 'all-events'} />
      </div>
    </OrganizerLayout>
  );
}
