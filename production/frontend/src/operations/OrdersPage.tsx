import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { Download, RefreshCw, Ticket, Wallet, X } from 'lucide-react';
import * as DialogPrimitive from '@radix-ui/react-dialog';
import { apiDownload, apiFetch } from '../shared/apiClient.v2';
import { operationError } from '../shared/operationErrors';
import type { components } from '../shared/api.generated';
import { useAuth } from '../shared/auth';
import { requireOrganizationHeaders } from '../shared/organizationContext';
import { formatMinor, fromMinor, minorUnitDigits, toMinor } from '../shared/money';
import { formatDateTime } from '../admin/catalogLabels';
import { formatEventStart } from '../shared/eventTime';
import { catalogApi } from '../shared/catalogApi';
import { DataState, Modal, PageHeader, Pagination, StatusBadge as AdminStatusBadge, type Tone } from '../admin/ui';
import { OcButton, PageHeader as OcPageHeader, StatusBadge as OcStatusBadge } from '../organizer/ui';
import './orders.css';
import EventWorkspace from '../organizer/EventWorkspace';
import OrganizerLayout, { ORGANIZER_NAV_ROUTES } from '../organizer/OrganizerLayout';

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
/** `facets` chỉ có khi gửi `include=facets`: số đơn theo trạng thái hiệu lực, khóa camelCase + `all`. */
type OrderPage = components['schemas']['OperatorOrderPage'] & { facets?: Record<string, number> | null };

/** GET /api/catalog/events/mine/orders/{orderId}: chi tiết đơn cho ban tổ chức. */
interface OrganizerOrderDetail {
  orderId: string;
  eventName: string | null;
  showStartAt: string | null;
  status: string;
  currency: string;
  ticketSubtotalMinor: number;
  platformFeeMinor: number;
  amountMinor: number;
  organizerPayableMinor: number | null;
  buyer: { fullName: string | null; email: string | null; emailMasked: boolean };
  items: {
    ticketTypeId: string;
    ticketTypeName: string | null;
    unitPriceMinor: number;
    quantity: number;
    tickets: { ticketId: string; ordinal: number; seatLabel: string | null; status: string; issuedAt: string; revokedAt: string | null }[];
  }[];
  timeline: { type: string; at: string; provider?: string | null; count?: number | null; ordinal?: number | null }[];
}

const timelineLabels: Record<string, string> = {
  created: 'Tạo đơn',
  paymentStarted: 'Mở phiên thanh toán',
  paid: 'Đã thanh toán',
  ticketsIssued: 'Phát hành vé',
  ticketRevoked: 'Thu hồi vé',
  refunded: 'Đã hoàn tiền',
  expired: 'Hết hạn giữ chỗ',
};

function facetKey(status: string) {
  return status.charAt(0).toLowerCase() + status.slice(1);
}

/** yyyy-mm-dd (lịch của máy người dùng) → mốc UTC của nửa đêm hôm đó; `nextDay` cho cận trên nửa mở. */
function localDateToUtc(value: string, nextDay = false): string | undefined {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return undefined;
  const date = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]) + (nextDay ? 1 : 0));
  return Number.isNaN(date.getTime()) ? undefined : date.toISOString();
}
type Action = 'manual-payment' | 'issue-tickets' | 'reconcile-payment';
const paymentStatuses: Record<string, string> = {
  Pending: 'Đang chờ',
  Paid: 'Đã thu tiền',
  Failed: 'Thất bại',
  Cancelled: 'Đã hủy',
  Refunding: 'Đang hoàn tiền',
  Expired: 'Hết hạn',
  Refunded: 'Đã hoàn tiền',
  UnknownPendingReconciliation: 'Chờ đối soát',
};

function orderStatusLabel(value: string) {
  return statuses[value] ?? (value ? `Không nhận diện (${value})` : 'Chưa có dữ liệu');
}

function orderStatusTone(value: string): Tone {
  if (value === 'Paid' || value === 'Refunded') return 'success';
  if (['Expired', 'PendingPayment', 'RefundPending', 'LateSuccessRefundPending'].includes(value))
    return 'warning';
  return 'neutral';
}

function paymentLabel(row: OrderRow) {
  if (row.hasPaymentAttempt === false) return 'Chưa tạo phiên';
  if (!row.paymentStatus) return 'Chưa có dữ liệu';
  return paymentStatuses[row.paymentStatus] ?? `Không nhận diện (${row.paymentStatus})`;
}

function paymentProviderLabel(value: string | null) {
  return value === 'Cash' ? 'Tiền mặt' : value === 'BankTransfer' ? 'Chuyển khoản' : value;
}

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
  eventTimeZone,
}: {
  eventId?: string;
  organizerManagement?: boolean;
  /** Múi giờ của sự kiện (khi đang ở trong một sự kiện) để hiện giờ suất diễn. */
  eventTimeZone?: string;
}) {
  const { hasPermission, session } = useAuth();
  const [params, setParams] = useSearchParams();
  const [search, setSearch] = useState(params.get('q') ?? '');
  const q = params.get('q') ?? '';
  const status = params.get('status') ?? '';
  const from = params.get('from') ?? '';
  const to = params.get('to') ?? '';
  const paymentMethod = params.get('paymentMethod') ?? '';
  const page = Math.max(1, Number(params.get('page')) || 1);
  const [data, setData] = useState<OrderPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const locked = useRef(false);
  const requestVersion = useRef(0);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const isAdmin = !eventId && !organizerManagement;
  // Danh sách gộp của ban tổ chức (`/mine/orders`) hỗ trợ lọc ngày và xuất CSV.
  const isPortfolio = organizerManagement && !eventId;
  // Organizer dùng badge V2 (chấm + nền trung tính); admin giữ badge của không gian quản trị.
  const StatusBadge = isAdmin ? AdminStatusBadge : OcStatusBadge;
  const [detail, setDetail] = useState<OrderRow | null>(null);
  const [selection, setSelection] = useState<{ row: OrderRow; action: Action } | null>(null);
  const [method, setMethod] = useState('BankTransfer');
  const [reference, setReference] = useState('');
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const actionHeading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (selection && !isAdmin) actionHeading.current?.focus();
  }, [selection, isAdmin]);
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
      const version = ++requestVersion.current;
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
        if (!isAdmin) query.set('include', 'facets');
        if (isPortfolio) {
          const fromUtc = localDateToUtc(from);
          const toUtc = localDateToUtc(to, true);
          if (fromUtc) query.set('from', fromUtc);
          if (toUtc) query.set('to', toUtc);
          if (paymentMethod) query.set('paymentMethod', paymentMethod);
        }
        const next = await apiFetch<OrderPage>(`${base}?${query}`, { signal, headers: headers() });
        if (!signal?.aborted && version === requestVersion.current) setData(next);
      } catch (e) {
        if (!signal?.aborted && version === requestVersion.current) setError(operationError(e));
      } finally {
        if (!signal?.aborted && version === requestVersion.current) setLoading(false);
      }
    },
    [base, headers, page, q, status, from, to, paymentMethod, isAdmin, isPortfolio]
  );
  const [exporting, setExporting] = useState(false);
  const exportCsv = async () => {
    setExporting(true);
    setError('');
    try {
      const query = new URLSearchParams();
      if (q) query.set('q', q);
      if (status) query.set('status', status);
      const fromUtc = localDateToUtc(from);
      const toUtc = localDateToUtc(to, true);
      if (fromUtc) query.set('from', fromUtc);
      if (toUtc) query.set('to', toUtc);
      if (paymentMethod) query.set('paymentMethod', paymentMethod);
      const { blob, fileName } = await apiDownload(`/api/catalog/events/mine/orders/export?${query}`, { headers: headers() });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = fileName ?? 'orders.csv';
      link.click();
      URL.revokeObjectURL(url);
    } catch (e) {
      setError(operationError(e, session));
    } finally {
      setExporting(false);
    }
  };
  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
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
    setDetail(null);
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
    // Organizer: thao tác bấm từ ngăn chi tiết mở biểu mẫu ngay trong ngăn đó. Đóng ngăn ở đây
    // làm Radix trả focus về dòng đơn, trang cuộn khỏi biểu mẫu ở đầu danh sách và người dùng
    // tưởng nút không làm gì.
    if (isAdmin || detail?.orderId !== row.orderId) setDetail(null);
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
      if (!isAdmin) setDetail(null);
      setNotice(
        action === 'issue-tickets'
          ? `Đã phát hành ${result.created ?? 0} vé mới; ${result.alreadyIssued ?? 0} vé đã có trước đó.`
          : action === 'manual-payment'
            ? 'Đã xác nhận biên nhận. Vé được phát hành tự động; tải lại để xem tiến độ hoặc dùng Phát hành vé khi cần.'
            : reconciliationNotice(result.outcome, result.providerStatus)
      );
      await load();
    } catch (e) {
      setError(operationError(e, session));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  };
  const renderActions = (row: OrderRow) => (
    <>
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
        <button className={button} disabled={busy} onClick={() => select(row, 'issue-tickets')}>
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
      {!eventId && !organizerManagement && hasPermission('financial.payouts.manage.global') && (
        <Link className={button} to={`/admin/payouts?orderId=${encodeURIComponent(row.orderId)}`}>
          Chi trả ban tổ chức
        </Link>
      )}
    </>
  );
  const selected = selection?.row;
  const pageCount = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  const actionForm =
    selection && selected ? (
      <form
        onSubmit={(e) => void submit(e)}
        className={
          isAdmin ? 'space-y-4' : 'space-y-4 rounded-xl border border-accent/50 bg-surface p-5'
        }
        aria-label="Xác nhận thao tác đơn hàng"
      >
        {error && (
          <p role="alert" className="ui-error-banner">
            {error}
          </p>
        )}
        {!isAdmin && (
          <h2 ref={actionHeading} tabIndex={-1} className="scroll-mt-24 text-lg font-bold">
            {selection.action === 'manual-payment'
              ? 'Xác nhận biên nhận thanh toán'
              : selection.action === 'issue-tickets'
                ? 'Phát hành vé cho đơn đã thanh toán'
                : 'Đối soát với cổng thanh toán'}
          </h2>
        )}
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
            data-cancel-order-action
          >
            Hủy
          </button>
        </div>
      </form>
    ) : null;
  return (
    <section
      className={`operator-orders space-y-5 text-ink${isAdmin ? ' operator-orders--admin' : ''}`}
      aria-label="Đơn hàng & phát hành vé"
    >
      {isAdmin ? (
        <PageHeader
          eyebrow={isAdmin ? 'Tài chính / Đơn hàng và vé' : 'Vận hành'}
          title="Đơn hàng & phát hành vé"
          description="Theo dõi thanh toán, xác nhận tiền mặt/chuyển khoản và xử lý đơn đã thanh toán nhưng thiếu vé."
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
      ) : eventId ? (
        // Trong workspace của sự kiện đã có tiêu đề và mô tả của mục; chỉ giữ nút tải lại.
        <div className="flex flex-wrap items-center justify-end gap-3">
          <OcButton size="sm" disabled={loading || busy} onClick={() => { setSelection(null); void load(); }}>
            <RefreshCw size={14} aria-hidden="true" />
            Tải lại
          </OcButton>
        </div>
      ) : (
        <OcPageHeader
          title="Đơn hàng"
          description="Theo dõi thanh toán, xác nhận tiền mặt/chuyển khoản và xử lý đơn đã thanh toán nhưng thiếu vé."
          actions={(
            <>
              {isPortfolio && (
                <OcButton size="sm" variant="secondary" loading={exporting} disabled={loading || busy || exporting || !data?.total} onClick={() => void exportCsv()}>
                  <Download size={14} aria-hidden="true" />
                  Xuất CSV
                </OcButton>
              )}
              <OcButton size="sm" disabled={loading || busy} onClick={() => { setSelection(null); void load(); }}>
                <RefreshCw size={14} aria-hidden="true" />
                Tải lại
              </OcButton>
            </>
          )}
        />
      )}
      {!eventId && !organizerManagement && (
        <Link
          className="inline-flex min-h-11 items-center text-sm font-semibold text-accent underline"
          to="/admin/payment-review"
        >
          Mở hàng chờ ngoại lệ & hoàn tiền
        </Link>
      )}
      {error && data && !selection && (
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
        className={`grid gap-3 rounded-xl border border-border bg-surface p-4 ${isPortfolio ? 'sm:grid-cols-2 lg:grid-cols-[1fr_13rem_10rem_10rem_10rem_auto]' : 'sm:grid-cols-[1fr_15rem_auto]'}`}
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
            <option value="">{data?.facets ? `Tất cả (${data.facets.all ?? 0})` : 'Tất cả'}</option>
            {Object.entries(statuses).map(([value, label]) => (
              <option key={value} value={value}>
                {data?.facets ? `${label} (${data.facets[facetKey(value)] ?? 0})` : label}
              </option>
            ))}
          </select>
        </label>
        {isPortfolio && (
          <>
            <label className="grid gap-1 text-sm">
              Phương thức
              <select className={field} value={paymentMethod} disabled={busy} onChange={(e) => filter({ paymentMethod: e.target.value })}>
                <option value="">Tất cả</option>
                <option value="PayPal">PayPal</option>
                <option value="BankTransfer">Chuyển khoản</option>
                <option value="Cash">Tiền mặt</option>
                <option value="none">Chưa thanh toán</option>
              </select>
            </label>
            <label className="grid gap-1 text-sm">
              Tạo từ ngày
              <input className={field} type="date" value={from} max={to || undefined} disabled={busy} onChange={(e) => filter({ from: e.target.value })} />
            </label>
            <label className="grid gap-1 text-sm">
              Đến ngày
              <input className={field} type="date" value={to} min={from || undefined} disabled={busy} onChange={(e) => filter({ to: e.target.value })} />
            </label>
          </>
        )}
        <button className={button + ' self-end'} disabled={busy}>
          Tìm kiếm
        </button>
      </form>
      {selection &&
        selected &&
        (isAdmin ? (
          <Modal
            open
            size="form"
            title={
              selection.action === 'manual-payment'
                ? 'Xác nhận biên nhận thanh toán'
                : selection.action === 'issue-tickets'
                  ? 'Phát hành vé cho đơn đã thanh toán'
                  : 'Đối soát với cổng thanh toán'
            }
            onClose={() => {
              if (!busy) setSelection(null);
            }}
            initialFocus="[data-cancel-order-action]"
          >
            {actionForm}
          </Modal>
        ) : detail?.orderId === selected.orderId ? null : (
          actionForm
        ))}
      {!data && loading && <DataState tone="loading" title="Đang tải đơn hàng…" />}
      {!data && !loading && error && (
        <DataState
          tone="error"
          description={error}
          action={
            <button type="button" className="btn btn-secondary" onClick={() => void load()}>
              Thử lại
            </button>
          }
        />
      )}
      {isAdmin && detail && (
        <Modal
          open
          title={`Chi tiết đơn #${detail.orderId.slice(0, 8)}`}
          description={detail.eventName ?? 'Đơn mua vé'}
          onClose={() => setDetail(null)}
          size="lg"
          footer={
            <button type="button" className="btn btn-secondary" onClick={() => setDetail(null)}>
              Về danh sách
            </button>
          }
        >
          <dl className="orders-detail-list">
            <div>
              <dt>Mã đơn</dt>
              <dd>{detail.orderId}</dd>
            </div>
            <div>
              <dt>Tổng thanh toán</dt>
              <dd>{formatMinor(detail.amountMinor, detail.currency)}</dd>
            </div>
            <div>
              <dt>Trạng thái đơn</dt>
              <dd>
                <StatusBadge tone={orderStatusTone(detail.status)}>
                  {orderStatusLabel(detail.status)}
                </StatusBadge>
              </dd>
            </div>
            <div>
              <dt>Thanh toán</dt>
              <dd>{paymentLabel(detail)}</dd>
            </div>
            <div>
              <dt>Hình thức thanh toán</dt>
              <dd>{paymentProviderLabel(detail.paymentProvider) ?? 'Chưa có dữ liệu'}</dd>
            </div>
            <div>
              <dt>Vé đã phát hành</dt>
              <dd>
                {detail.issuedTickets} / {detail.ticketQuantity}
              </dd>
            </div>
            <div>
              <dt>Tạo lúc</dt>
              <dd>{formatDateTime(detail.createdAt)}</dd>
            </div>
            <div>
              <dt>Hạn thanh toán</dt>
              <dd>{formatDateTime(detail.expiresAt)}</dd>
            </div>
            <div>
              <dt>Thanh toán lúc</dt>
              <dd>{detail.paidAt ? formatDateTime(detail.paidAt) : 'Chưa có dữ liệu'}</dd>
            </div>
          </dl>
          {detail.status === 'Expired' && (
            <p className="orders-detail-note">
              Đơn đã hết hạn. Kiểm tra giao dịch đến muộn tại hàng chờ rà soát thanh toán.
            </p>
          )}
          <div className="orders-detail-actions">{renderActions(detail)}</div>
        </Modal>
      )}
      {!isAdmin && (
        // Organizer: chi tiết mở thành ngăn bên phải, danh sách vẫn nhìn thấy phía sau.
        <DialogPrimitive.Root
          open={detail !== null}
          onOpenChange={(open) => {
            if (open || busy) return;
            if (selection && selection.row.orderId === detail?.orderId) setSelection(null);
            setDetail(null);
          }}
        >
          <DialogPrimitive.Portal>
            <DialogPrimitive.Overlay className="fixed inset-0 z-40 bg-black/50" />
            <DialogPrimitive.Content className="oc fixed inset-y-0 right-0 z-50 flex w-full max-w-[440px] flex-col border-l border-[var(--tbx-border)] bg-[var(--tbx-surface)] text-[var(--tbx-ink)] shadow-[0_8px_32px_rgba(0,0,0,0.5)] focus:outline-none">
              {detail && (
                <>
                  <div className="flex items-start justify-between gap-3 border-b border-[var(--tbx-border)] p-5">
                    <div className="min-w-0">
                      <p className="text-xs text-[var(--tbx-muted)]">Đơn hàng</p>
                      <DialogPrimitive.Title className="oc-mono mt-1 text-lg font-medium">#{detail.orderId.slice(0, 8)}</DialogPrimitive.Title>
                      <DialogPrimitive.Description className="mt-1 truncate text-xs text-[var(--tbx-muted)]">
                        {detail.eventName ?? 'Đơn mua vé'}
                      </DialogPrimitive.Description>
                    </div>
                    <DialogPrimitive.Close aria-label="Đóng chi tiết đơn" className="grid h-8 w-8 shrink-0 place-items-center rounded-lg border border-[var(--tbx-border)] text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface-elevated)]">
                      <X className="h-4 w-4" aria-hidden="true" />
                    </DialogPrimitive.Close>
                  </div>
                  <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-5">
                    <div className="flex items-baseline justify-between gap-3">
                      <StatusBadge tone={orderStatusTone(detail.status)}>{orderStatusLabel(detail.status)}</StatusBadge>
                      <span className="oc-mono text-xl font-bold">{formatMinor(detail.amountMinor, detail.currency)}</span>
                    </div>
                    <dl className="grid grid-cols-[120px_minmax(0,1fr)] gap-x-4 gap-y-3 text-sm">
                      <dt className="text-[var(--tbx-muted)]">Mã đơn</dt>
                      <dd className="oc-mono break-all text-xs">{detail.orderId}</dd>
                      <dt className="text-[var(--tbx-muted)]">Thanh toán</dt>
                      <dd>{paymentLabel(detail)}</dd>
                      <dt className="text-[var(--tbx-muted)]">Hình thức</dt>
                      <dd>{paymentProviderLabel(detail.paymentProvider) ?? 'Chưa có dữ liệu'}</dd>
                      <dt className="text-[var(--tbx-muted)]">Vé đã phát hành</dt>
                      <dd className="oc-mono">{detail.issuedTickets} / {detail.ticketQuantity}</dd>
                      <dt className="text-[var(--tbx-muted)]">Tạo lúc</dt>
                      <dd className="oc-mono text-xs">{formatDateTime(detail.createdAt)}</dd>
                      <dt className="text-[var(--tbx-muted)]">Hạn thanh toán</dt>
                      <dd className="oc-mono text-xs">{formatDateTime(detail.expiresAt)}</dd>
                      <dt className="text-[var(--tbx-muted)]">Thanh toán lúc</dt>
                      <dd className="oc-mono text-xs">{detail.paidAt ? formatDateTime(detail.paidAt) : 'Chưa có dữ liệu'}</dd>
                    </dl>
                    <OrganizerOrderExtra orderId={detail.orderId} headers={headers} />
                    {detail.status === 'Expired' && (
                      <p className="rounded-[10px] border border-[var(--tbx-border)] p-3 text-xs text-[var(--tbx-text-secondary)]">
                        Đơn đã hết hạn. Nếu khách báo đã chuyển tiền, liên hệ quản trị viên để rà soát giao dịch đến muộn.
                      </p>
                    )}
                  </div>
                  {eventId && selection && selection.row.orderId === detail.orderId ? (
                    <div className="max-h-[70vh] overflow-y-auto border-t border-[var(--tbx-border)] p-5">
                      {actionForm}
                    </div>
                  ) : eventId ? (
                    <div className="flex flex-wrap gap-2 border-t border-[var(--tbx-border)] p-5">
                      {renderActions(detail)}
                    </div>
                  ) : (
                    // Danh sách gộp mọi sự kiện chỉ để xem; thao tác nằm trong workspace của từng sự kiện.
                    <p className="border-t border-[var(--tbx-border)] px-5 py-4 text-xs text-[var(--tbx-muted)]">
                      Mở đơn trong trang của sự kiện để xác nhận thanh toán hoặc phát hành vé.
                    </p>
                  )}
                </>
              )}
            </DialogPrimitive.Content>
          </DialogPrimitive.Portal>
        </DialogPrimitive.Root>
      )}
      {data && (
        <>
          {data.items.length === 0 ? (
            <DataState
              tone="empty"
              title="Không có đơn phù hợp"
              description="Khách cần tạo đơn và giữ chỗ trước khi xác nhận thanh toán."
            />
          ) : (
            <>
              {isAdmin && (
                <div
                  className="orders-desktop-table"
                  role="region"
                  aria-label="Danh sách đơn hàng"
                  tabIndex={0}
                >
                  <div className="orders-list-heading">
                    <h2>Danh sách đơn hàng</h2>
                    <p>
                      {data.total.toLocaleString('vi-VN')} đơn khớp bộ lọc · Theo dõi riêng trạng
                      thái đơn, thanh toán và phát hành vé
                    </p>
                  </div>
                  <table>
                    <caption className="t-sr">Danh sách đơn hàng</caption>
                    <thead>
                      <tr>
                        <th scope="col">Đơn hàng · sự kiện</th>
                        <th scope="col">Giá trị</th>
                        <th scope="col">Đơn · Thanh toán · Vé</th>
                        <th scope="col">Thao tác</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.items.map((row) => (
                        <tr key={row.orderId}>
                          <th scope="row">
                            <span className="orders-event-name">
                              {row.eventName ?? 'Đơn mua vé'}
                            </span>
                            <span className="orders-reference">#{row.orderId.slice(0, 8)}</span>
                          </th>
                          <td className="orders-amount">
                            {formatMinor(row.amountMinor, row.currency)}
                          </td>
                          <td>
                            <dl className="orders-status-list">
                              <div>
                                <dt>Đơn</dt>
                                <dd>
                                  <StatusBadge tone={orderStatusTone(row.status)}>
                                    {orderStatusLabel(row.status)}
                                  </StatusBadge>
                                </dd>
                              </div>
                              <div>
                                <dt>Thanh toán</dt>
                                <dd>{paymentLabel(row)}</dd>
                              </div>
                              <div>
                                <dt>Vé</dt>
                                <dd>
                                  Đã phát hành {row.issuedTickets}/{row.ticketQuantity}
                                </dd>
                              </div>
                            </dl>
                          </td>
                          <td>
                            <button
                              type="button"
                              className="btn btn-secondary"
                              disabled={busy}
                              aria-label={`Chi tiết đơn ${row.orderId}`}
                              onClick={() => setDetail(row)}
                            >
                              Chi tiết
                            </button>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              {!isAdmin && (
                <div className="oc-panel hidden overflow-x-auto md:block" role="region" aria-label="Danh sách đơn hàng" tabIndex={0}>
                  <table className="oc-table">
                    <caption className="sr-only">Danh sách đơn hàng</caption>
                    <thead>
                      <tr>
                        <th scope="col">Mã đơn</th>
                        {/* Trong một sự kiện, cột tên sự kiện lặp lại vô ích: hiện suất diễn. */}
                        <th scope="col">{eventId ? 'Suất' : 'Sự kiện'}</th>
                        <th scope="col">Trạng thái</th>
                        <th scope="col">Thanh toán</th>
                        <th scope="col" className="num">Vé</th>
                        <th scope="col" className="num">Giá trị</th>
                        <th scope="col">Tạo lúc</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.items.map((row) => (
                        <tr key={row.orderId} aria-selected={detail?.orderId === row.orderId || undefined}>
                          <td>
                            <button type="button" className="oc-mono text-[var(--tbx-ink)] underline-offset-4 hover:underline" aria-label={`Chi tiết đơn ${row.orderId}`} onClick={() => setDetail(row)}>
                              #{row.orderId.slice(0, 8)}
                            </button>
                          </td>
                          {eventId
                            ? <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-text-secondary)]">{row.showStartAt ? formatEventStart(row.showStartAt, eventTimeZone) : '—'}</td>
                            : <td className="max-w-[240px] truncate" title={row.eventName ?? undefined}>{row.eventName ?? 'Đơn mua vé'}</td>}
                          <td><StatusBadge tone={orderStatusTone(row.status)}>{orderStatusLabel(row.status)}</StatusBadge></td>
                          <td className="text-[var(--tbx-text-secondary)]">{paymentLabel(row)}</td>
                          <td className="num">{row.issuedTickets}/{row.ticketQuantity}</td>
                          <td className="num">{formatMinor(row.amountMinor, row.currency)}</td>
                          <td className="oc-mono text-xs text-[var(--tbx-muted)]">{formatDateTime(row.createdAt)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <div className={`orders-records space-y-3${isAdmin ? '' : ' md:hidden'}`}>
                {data.items.map((row) => (
                  <article
                    className="rounded-xl border border-border bg-surface p-4 sm:p-5"
                    key={row.orderId}
                  >
                    <div className="flex flex-wrap justify-between gap-3">
                      <div>
                        <h2 className="font-semibold">{eventId ? (row.showStartAt ? `Suất ${formatEventStart(row.showStartAt, eventTimeZone)}` : `Đơn #${row.orderId.slice(0, 8)}`) : (row.eventName ?? 'Đơn mua vé')}</h2>
                        <p className="mt-1 break-all text-[13px] text-muted" title={row.orderId}>
                          {row.orderId}
                        </p>
                      </div>
                      <strong>{formatMinor(row.amountMinor, row.currency)}</strong>
                    </div>
                    <dl className="my-4 grid gap-3 text-sm sm:grid-cols-2 xl:grid-cols-4">
                      <div>
                        <dt className="text-muted">Trạng thái đơn</dt>
                        <dd className="mt-1 font-semibold">
                          <StatusBadge tone={orderStatusTone(row.status)}>
                            {orderStatusLabel(row.status)}
                          </StatusBadge>
                        </dd>
                      </div>
                      <div>
                        <dt className="text-muted">Thanh toán</dt>
                        <dd className="mt-1">
                          {paymentLabel(row)}
                          {row.hasPaymentAttempt && row.paymentProvider && (
                            <span className="orders-provider">
                              {paymentProviderLabel(row.paymentProvider)}
                            </span>
                          )}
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
                      {(
                        <button
                          type="button"
                          className="btn btn-secondary"
                          disabled={busy}
                          aria-label={`Chi tiết đơn ${row.orderId}`}
                          onClick={() => setDetail(row)}
                        >
                          Chi tiết
                        </button>
                      )}
                      <div className={isAdmin ? 'orders-card-operations' : 'contents'}>
                        {renderActions(row)}
                      </div>
                    </div>
                  </article>
                ))}
              </div>
            </>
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

/**
 * Phần chi tiết chỉ server có: người mua (email bị che nếu thiếu quyền), từng vé đã phát hành và
 * lịch sử đơn. Tải riêng khi mở ngăn để danh sách không phải trả dữ liệu này cho mọi dòng.
 */
function OrganizerOrderExtra({ orderId, headers }: { orderId: string; headers: () => HeadersInit }) {
  const [detail, setDetail] = useState<OrganizerOrderDetail | null>(null);
  const [error, setError] = useState('');
  useEffect(() => {
    const controller = new AbortController();
    setDetail(null);
    setError('');
    apiFetch<OrganizerOrderDetail>(`/api/catalog/events/mine/orders/${encodeURIComponent(orderId)}`, { signal: controller.signal, headers: headers() })
      .then(setDetail)
      .catch((e: unknown) => { if (!controller.signal.aborted) setError(operationError(e)); });
    return () => controller.abort();
  }, [orderId, headers]);

  if (error) return <p role="alert" className="text-xs text-[var(--tbx-danger)]">{error}</p>;
  if (!detail) return <p className="text-xs text-[var(--tbx-muted)]">Đang tải vé và lịch sử đơn…</p>;
  const tickets = detail.items.flatMap((item) => item.tickets.map((ticket) => ({ ...ticket, typeName: item.ticketTypeName })));
  return (
    <>
      <section aria-label="Người mua" className="space-y-1 text-sm">
        <h3 className="text-xs text-[var(--tbx-muted)]">Người mua</h3>
        <p>{detail.buyer.fullName ?? 'Chưa có tên'}</p>
        <p className="oc-mono text-xs text-[var(--tbx-text-secondary)]">
          {detail.buyer.email ?? '—'}{detail.buyer.emailMasked && <span className="ml-2 text-[var(--tbx-muted)]">(đã che)</span>}
        </p>
      </section>
      <section aria-label="Vé của đơn" className="space-y-2">
        <h3 className="text-xs text-[var(--tbx-muted)]">Vé ({tickets.length})</h3>
        {tickets.length === 0 ? (
          <p className="text-xs text-[var(--tbx-text-secondary)]">Chưa phát hành vé nào.</p>
        ) : (
          <ul className="divide-y divide-[var(--tbx-border)] rounded-[10px] border border-[var(--tbx-border)] text-sm">
            {tickets.map((ticket) => (
              <li key={ticket.ticketId} className="flex items-center justify-between gap-3 px-3 py-2">
                <span className="min-w-0 truncate">{ticket.typeName ?? 'Vé'}{ticket.seatLabel ? ` · ${ticket.seatLabel}` : ''}</span>
                <OcStatusBadge tone={ticket.status === 'Issued' ? 'success' : 'neutral'}>{ticket.status === 'Issued' ? 'Còn hiệu lực' : 'Đã thu hồi'}</OcStatusBadge>
              </li>
            ))}
          </ul>
        )}
      </section>
      <section aria-label="Lịch sử đơn" className="space-y-2">
        <h3 className="text-xs text-[var(--tbx-muted)]">Lịch sử</h3>
        <ol className="space-y-2 border-l border-[var(--tbx-border)] pl-4 text-sm">
          {detail.timeline.map((entry, index) => (
            <li key={`${entry.type}-${index}`}>
              <p>{timelineLabels[entry.type] ?? entry.type}{entry.provider ? ` · ${paymentProviderLabel(entry.provider)}` : ''}{entry.count ? ` · ${entry.count} vé` : ''}</p>
              <p className="oc-mono text-xs text-[var(--tbx-muted)]">{formatDateTime(entry.at)}</p>
            </li>
          ))}
        </ol>
      </section>
    </>
  );
}

export default function OrganizerOrdersPage() {
  const { eventId = '', orgId = '' } = useParams();
  // Tên sự kiện cho breadcrumb và thẻ sự kiện; bảng đơn không đủ (sự kiện chưa có đơn nào).
  const [event, setEvent] = useState<{ id: string; title: string; timeZone?: string } | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    catalogApi.getMyEvent(eventId, controller.signal)
      .then((value) => setEvent({ id: value.id, title: value.title, timeZone: value.timeZone }))
      .catch(() => undefined);
    return () => controller.abort();
  }, [eventId]);
  const current = event?.id === eventId ? event : null;
  return (
    <EventWorkspace
      eventId={eventId}
      title={current?.title ?? 'Đang tải sự kiện…'}
      subtitle={'Đơn của sự kiện này: xác nhận tiền, phát hành vé còn thiếu và hoàn tiền.'}
      activeTab="orders"
    >
      <OrdersPage eventId={eventId} eventTimeZone={current?.timeZone} key={`${orgId}:${eventId}`} />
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
      title={<span className="font-medium text-[var(--tbx-ink)]">Đơn hàng</span>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="mx-auto w-full max-w-[1200px] px-4 py-6 sm:px-8 sm:py-8">
        <OrdersPage organizerManagement eventId={eventId} key={eventId ?? 'all-events'} />
      </div>
    </OrganizerLayout>
  );
}
