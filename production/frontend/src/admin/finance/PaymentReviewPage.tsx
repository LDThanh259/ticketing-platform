import { type FormEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  Bell,
  BellOff,
  CheckCircle2,
  Clock3,
  Copy,
  RefreshCw,
  Wallet,
} from 'lucide-react';
import { ApiError } from '../../shared/apiTypes';
import { apiFetch } from '../../shared/apiClient.v2';
import { formatMinor } from '../../shared/money';
import { useAuth } from '../../shared/auth';
import { DataState, PageHeader, Pagination, StatusBadge } from '../ui';
import { AdminButton, AdminCheckbox, AdminSelect, AdminTextArea } from '../ui/arc';
import { operationError } from '../../shared/operationErrors';

const API = '/api/admin/payment-exceptions';
const PAGE_SIZE = 25;
const PAYMENT_REVIEW = 'PaymentRequiresManualReview';
const AMOUNT_MISMATCH = 'AmountMismatch';
const REFUND_PENDING = 'RefundPendingProviderConfirmation';
const PAYMENT_REFUND_PERMISSION = 'financial.payments.refund.global';


/** Nhãn tiếng Việt cho `paymentStatus` của payment attempt. Mã lạ → giữ nguyên. */
const PAYMENT_STATUS_LABELS: Record<string, string> = {
  Paid: 'Đã thanh toán',
  Pending: 'Đang chờ',
  Failed: 'Thất bại',
  Refunded: 'Đã hoàn tiền',
  Refunding: 'Đang hoàn tiền',
  Cancelled: 'Đã hủy',
  Authorized: 'Đã ủy quyền',
  UnknownPendingReconciliation: 'Chưa xác định, chờ đối soát',
};

type PaymentException = {
  exceptionId: string;
  paymentAttemptId: string;
  orderId: string;
  type: string;
  status: 'Pending' | 'Resolved' | 'Refunded';
  reason: string | null;
  amountMinor: number;
  actualAmountMinor: number | null;
  actualCurrency: string | null;
  provider: string;
  providerEventKey: string | null;
  currency: string;
  providerReference: string;
  providerRefundReference: string | null;
  requiresManualReview: boolean;
  paymentAttemptRequiresManualReview: boolean;
  paymentStatus: string;
  reconciliationAttempts: number;
  reconciliationNote: string | null;
  manualReviewAcknowledgedAt: string | null;
  manualReviewAcknowledgedBy: string | null;
  createdAt: string;
};

type ExceptionList = { items: PaymentException[]; total: number; page: number; pageSize: number };
type ReviewResult = { providerStatus: string; outcome: string; detail?: string | null };

export function PaymentReviewPage() {
  const { hasPermission, session } = useAuth();
  const locked = useRef(false);
  const requestVersion = useRef(0);
  const hasReviewPermission = hasPermission('financial.payments.review.global');
  const mfaReady = session?.privilegedMfaRequired === false || session?.isMfa === true;
  const [items, setItems] = useState<PaymentException[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('Pending');
  const [type, setType] = useState('');
  const [manualOnly, setManualOnly] = useState(true);
  const [excludeAcknowledged, setExcludeAcknowledged] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [working, setWorking] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [refundOpen, setRefundOpen] = useState(false);
  const [refundReason, setRefundReason] = useState('SystemError');
  const [refundNote, setRefundNote] = useState('');
  const [overrideCheckedIn, setOverrideCheckedIn] = useState(false);
  const [overrideReason, setOverrideReason] = useState('');

  const selected = useMemo(
    () => items.find((item) => item.exceptionId === selectedId) ?? null,
    [items, selectedId]
  );

  const load = useCallback(
    async (signal?: AbortSignal) => {
      const version = ++requestVersion.current;
      setLoading(true);
      setError('');
      try {
        const query = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) });
        if (status) query.set('status', status);
        if (type) query.set('type', type);
        if (manualOnly) query.set('requiresManualReview', 'true');
        if (excludeAcknowledged) query.set('excludeAcknowledged', 'true');
        const result = await apiFetch<ExceptionList>(`${API}?${query}`, { signal });
        if (signal?.aborted || version !== requestVersion.current) return;
        setItems(result.items);
        setTotal(result.total);
        setSelectedId((current) =>
          result.items.some((item) => item.exceptionId === current)
            ? current
            : (result.items[0]?.exceptionId ?? null)
        );
      } catch (cause) {
        if (signal?.aborted || version !== requestVersion.current) return;
        setError(messageOf(cause, 'Không tải được hàng chờ thanh toán.'));
      } finally {
        if (!signal?.aborted && version === requestVersion.current) setLoading(false);
      }
    },
    [excludeAcknowledged, manualOnly, page, status, type]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const refresh = () => {
    void load();
  };

  const closeRefundForm = () => {
    setRefundOpen(false);
    setRefundNote('');
    setOverrideCheckedIn(false);
    setOverrideReason('');
  };

  const reconcile = async () => {
    if (!selected || !canReconcile || locked.current) return;
    locked.current = true;
    setWorking(true);
    setError('');
    setNotice('');
    try {
      const result = await apiFetch<ReviewResult>(`${API}/${selected.exceptionId}/reconcile`, {
        method: 'POST',
      });
      setNotice(reviewMessage(result));
      await load();
    } catch (cause) {
      setError(operationError(cause, session));
    } finally {
      locked.current = false;
      setWorking(false);
    }
  };

  const setAcknowledged = async (acknowledged: boolean) => {
    if (!selected || !canAcknowledge || locked.current) return;
    locked.current = true;
    setWorking(true);
    setError('');
    setNotice('');
    try {
      await apiFetch(`${API}/${selected.exceptionId}/acknowledgement`, {
        method: 'POST',
        body: JSON.stringify({ acknowledged }),
      });
      setNotice(
        acknowledged
          ? 'Đã tiếp nhận mục này. Payment vẫn chờ đối soát; Telegram tiếp tục báo nếu còn mục chưa được tiếp nhận.'
          : 'Đã bật lại cảnh báo cho mục này.'
      );
      await load();
    } catch (cause) {
      setError(operationError(cause, session));
    } finally {
      locked.current = false;
      setWorking(false);
    }
  };

  const requestRefund = async (event: FormEvent) => {
    event.preventDefault();
    if (
      !selected ||
      !canRefund ||
      locked.current ||
      !refundNote.trim() ||
      (overrideCheckedIn && !overrideReason.trim())
    )
      return;
    locked.current = true;
    setWorking(true);
    setError('');
    setNotice('');
    try {
      const result = await apiFetch<{ requiresManualReview: boolean }>(
        `/api/admin/payments/${selected.paymentAttemptId}/refunds`,
        {
          method: 'POST',
          headers: { 'Idempotency-Key': crypto.randomUUID() },
          body: JSON.stringify({
            reason: refundNote.trim(),
            refundReason,
            overrideCheckedIn,
            overrideReason: overrideCheckedIn ? overrideReason.trim() : null,
          }),
        }
      );
      closeRefundForm();
      setNotice(
        result.requiresManualReview
          ? 'Yêu cầu hoàn tiền đã được ghi nhận và vẫn cần rà soát thủ công.'
          : 'Yêu cầu hoàn tiền đã được gửi; trạng thái sẽ cập nhật sau khi cổng xác nhận.'
      );
      await load();
    } catch (cause) {
      setError(operationError(cause, session));
    } finally {
      locked.current = false;
      setWorking(false);
    }
  };

  const canReconcile = Boolean(
    hasReviewPermission &&
    mfaReady &&
    selected &&
    selected.status === 'Pending' &&
    (selected.type === PAYMENT_REVIEW || selected.type === AMOUNT_MISMATCH) &&
    (selected.requiresManualReview ||
      selected.paymentAttemptRequiresManualReview ||
      selected.type === PAYMENT_REVIEW)
  );
  const canAcknowledge = Boolean(
    hasReviewPermission &&
    mfaReady &&
    selected &&
    selected.status === 'Pending' &&
    (selected.requiresManualReview ||
      selected.paymentAttemptRequiresManualReview ||
      selected.type === PAYMENT_REVIEW)
  );
  const canRefund = Boolean(
    hasPermission(PAYMENT_REFUND_PERMISSION) &&
    mfaReady &&
    selected &&
    selected.status === 'Pending' &&
    selected.type === PAYMENT_REVIEW &&
    ['Paid', 'UnknownPendingReconciliation'].includes(selected.paymentStatus)
  );
  const filtersChanged = status !== 'Pending' || type !== '' || !manualOnly || !excludeAcknowledged;
  const resetFilters = () => {
    setPage(1);
    setStatus('Pending');
    setType('');
    setManualOnly(true);
    setExcludeAcknowledged(true);
    closeRefundForm();
  };
  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE));

  return (
    <section className="space-y-5" aria-label="Rà soát thanh toán">
      <PageHeader
        eyebrow="Tài chính / Rà soát thanh toán"
        title="Rà soát thanh toán"
        description="Kiểm tra các giao dịch cần xử lý và đối soát kết quả đã xác minh với cổng thanh toán."
        actions={
          <AdminButton
            variant="secondary"
            type="button"
            onClick={refresh}
            disabled={loading || working}
          >
            <RefreshCw size={16} aria-hidden="true" /> Tải lại
          </AdminButton>
        }
      />

      {error && items.length > 0 && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}
      {notice && (
        <div
          className="rounded-lg border border-accent/40 bg-accent/10 p-3 text-sm text-ink"
          role="status"
        >
          {notice}
        </div>
      )}

      {!mfaReady && (
        <p role="status" className="ui-warning-banner">
          Cần xác thực MFA trước khi đối soát, tiếp nhận hoặc hoàn tiền.
        </p>
      )}
      <section
        className="grid gap-3 rounded-xl border border-border bg-surface p-4 sm:grid-cols-2 xl:grid-cols-4"
        aria-label="Bộ lọc hàng chờ"
      >
        <AdminSelect
          id="payment-status-filter"
          label="Trạng thái"
          disabled={working}
          value={status || '__all'}
          onValueChange={(value) => {
            setPage(1);
            setStatus(value === '__all' ? '' : value);
          }}
          options={[
            { value: 'Pending', label: 'Đang chờ' },
            { value: 'Resolved', label: 'Đã xử lý' },
            { value: 'Refunded', label: 'Đã hoàn tiền' },
            { value: '__all', label: 'Tất cả' },
          ]}
        />
        <AdminSelect
          id="payment-type-filter"
          label="Loại ngoại lệ"
          disabled={working}
          value={type || '__all'}
          onValueChange={(value) => {
            setPage(1);
            setType(value === '__all' ? '' : value);
          }}
          options={[
            { value: '__all', label: 'Tất cả loại' },
            { value: PAYMENT_REVIEW, label: 'Cần kiểm tra thanh toán' },
            { value: AMOUNT_MISMATCH, label: 'Sai lệch số tiền' },
            { value: REFUND_PENDING, label: 'Đang chờ xác nhận hoàn tiền' },
          ]}
        />
        <div className="self-end">
          <AdminCheckbox
            id="payment-manual-only"
            label="Chỉ việc cần rà soát"
            disabled={working}
            checked={manualOnly}
            onCheckedChange={(checked) => {
              setPage(1);
              setManualOnly(checked === true);
            }}
          />
        </div>
        <div className="self-end">
          <AdminCheckbox
            id="payment-exclude-acknowledged"
            label="Ẩn mục đã tiếp nhận"
            disabled={working}
            checked={excludeAcknowledged}
            onCheckedChange={(checked) => {
              setPage(1);
              setExcludeAcknowledged(checked === true);
            }}
          />
        </div>
        {filtersChanged && (
          <AdminButton
            variant="secondary"
            className="justify-self-start"
            type="button"
            onClick={resetFilters}
            disabled={working}
          >
            Xóa bộ lọc
          </AdminButton>
        )}
      </section>

      <div
        className={`grid items-start gap-4 ${selected ? 'lg:grid-cols-1 xl:grid-cols-[minmax(0,1.1fr)_minmax(20rem,0.9fr)]' : ''}`}
      >
        <section
          className="rounded-xl border border-border bg-surface p-4"
          aria-labelledby="payment-queue-heading"
        >
          <div className="flex flex-wrap items-center justify-between gap-2">
            <h2 id="payment-queue-heading" className="t-panel-t">
              Hàng chờ xử lý
            </h2>
          </div>
          {loading ? (
            <DataState tone="loading" title="Đang tải giao dịch…" />
          ) : error && items.length === 0 ? (
            <DataState
              tone="error"
              description={error}
              action={
                <AdminButton variant="secondary" type="button" onClick={refresh}>
                  Thử lại
                </AdminButton>
              }
            />
          ) : items.length === 0 ? (
            <DataState
              tone="empty"
              icon={<CheckCircle2 size={42} />}
              title={
                filtersChanged
                  ? 'Không có kết quả phù hợp'
                  : 'Không có khoản thanh toán cần rà soát'
              }
              description={
                filtersChanged
                  ? 'Không có giao dịch khớp bộ lọc đang chọn. Thử nới điều kiện hoặc trở về hàng chờ mặc định.'
                  : 'Hàng chờ chưa xử lý hiện đang trống. Các khoản thanh toán cần kiểm tra sẽ hiển thị tại đây.'
              }
            />
          ) : (
            <ul className="mt-3 space-y-2">
              {items.map((item) => (
                <li key={item.exceptionId}>
                  <button
                    type="button"
                    onClick={() => {
                      setSelectedId(item.exceptionId);
                      setNotice('');
                      closeRefundForm();
                    }}
                    disabled={working || loading}
                    aria-pressed={item.exceptionId === selectedId}
                    className={`w-full rounded-lg border p-3 text-left transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent ${item.exceptionId === selectedId ? 'border-accent bg-accent/10' : 'border-border bg-base hover:border-accent/60'}`}
                  >
                    <span className="flex flex-wrap items-start justify-between gap-2">
                      <span className="min-w-0">
                        <span className="block break-all text-sm font-bold text-ink">
                          Đơn {shortId(item.orderId)}
                        </span>
                        <span className="mt-1 block text-sm text-muted">
                          {typeLabel(item.type)} · {item.provider}
                        </span>
                      </span>
                      <span className="shrink-0">
                        <StatusBadge tone={statusTone(item.status)}>
                          {statusLabel(item.status)}
                        </StatusBadge>
                      </span>
                    </span>
                    <span className="mt-3 flex flex-wrap items-center justify-between gap-2 text-sm">
                      <span className="font-semibold text-ink">
                        {formatMinor(item.amountMinor, item.currency)}
                      </span>
                      <span className="text-muted">{formatDate(item.createdAt)}</span>
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          {!loading && !(error && items.length === 0) && (
            <div className="mt-4 border-t border-border pt-3">
              <Pagination
                page={page}
                pageCount={pageCount}
                onChange={(next) => {
                  if (!loading) setPage(next);
                }}
                summary={`${total.toLocaleString('vi-VN')} khoản thanh toán · Trang ${page}/${pageCount}`}
              />
            </div>
          )}
        </section>

        {selected && (
          <section
            className="rounded-xl border border-border bg-surface p-4 lg:sticky lg:top-4 lg:self-start"
            aria-labelledby="payment-detail-heading"
          >
            <h2 id="payment-detail-heading" className="t-panel-t">
              Chi tiết và thao tác
            </h2>
            {!selected ? (
              <p className="mt-4 text-sm text-muted">
                Chọn một mục trong hàng chờ để xem chi tiết.
              </p>
            ) : (
              <>
                <div className="mt-4 flex items-start gap-3">
                  <span
                    className="rounded-lg bg-amber-500/10 p-2 text-[color:var(--t-warn)]"
                    aria-hidden="true"
                  >
                    {selected.requiresManualReview ||
                    selected.paymentAttemptRequiresManualReview ? (
                      <AlertTriangle size={20} />
                    ) : (
                      <Clock3 size={20} />
                    )}
                  </span>
                  <div className="min-w-0">
                    <p className="font-bold text-ink">{typeLabel(selected.type)}</p>
                    <p className="mt-1 text-sm text-muted">
                      {statusLabel(selected.status)} · {paymentStatusLabel(selected.paymentStatus)}
                    </p>
                  </div>
                </div>

                <dl className="mt-4 grid gap-3 border-t border-border pt-4 text-sm sm:grid-cols-2">
                  <Detail label="Mã đơn" value={selected.orderId} />
                  <Detail label="Lần thử thanh toán" value={selected.paymentAttemptId} />
                  <Detail
                    label="Số tiền dự kiến"
                    value={formatMinor(selected.amountMinor, selected.currency)}
                  />
                  <Detail
                    label="Số tiền cổng báo"
                    value={
                      selected.actualAmountMinor == null
                        ? '—'
                        : formatMinor(
                            selected.actualAmountMinor,
                            selected.actualCurrency ?? selected.currency
                          )
                    }
                  />
                  <Detail label="Cổng thanh toán" value={selected.provider} />
                  <Detail label="Số lần đối soát" value={String(selected.reconciliationAttempts)} />
                  <Detail label="Tạo lúc" value={formatDate(selected.createdAt)} />
                  <Detail
                    label="Mã tham chiếu thanh toán"
                    value={selected.providerReference}
                    copyable
                  />
                  {selected.providerRefundReference && (
                    <Detail
                      label="Mã tham chiếu hoàn tiền"
                      value={selected.providerRefundReference}
                      copyable
                    />
                  )}
                  {selected.providerEventKey && (
                    <Detail
                      label="Sự kiện từ cổng thanh toán"
                      value={selected.providerEventKey}
                      copyable
                    />
                  )}
                </dl>

                {(selected.reason || selected.reconciliationNote) && (
                  <div className="mt-4 space-y-3 rounded-lg border border-border bg-base p-3 text-sm">
                    {selected.reason && (
                      <div>
                        <p className="font-semibold text-ink">Lý do</p>
                        <p className="mt-1 break-words text-muted">{selected.reason}</p>
                      </div>
                    )}
                    {selected.reconciliationNote && (
                      <div>
                        <p className="font-semibold text-ink">Ghi chú đối soát</p>
                        <p className="mt-1 break-words text-muted">{selected.reconciliationNote}</p>
                      </div>
                    )}
                  </div>
                )}

                {selected.manualReviewAcknowledgedAt && (
                  <p
                    className="mt-4 rounded-lg border border-emerald-500/30 bg-emerald-500/10 p-3 text-sm text-ink"
                    role="status"
                  >
                    Đã tiếp nhận lúc {formatDate(selected.manualReviewAcknowledgedAt)}. Trạng thái
                    thanh toán vẫn cần đối soát.
                  </p>
                )}

                <div className="mt-4 space-y-3 border-t border-border pt-4">
                  {canAcknowledge && (
                    <AdminButton
                      variant="secondary"
                      className="w-full"
                      type="button"
                      onClick={() => void setAcknowledged(!selected.manualReviewAcknowledgedAt)}
                      disabled={working || loading}
                    >
                      {selected.manualReviewAcknowledgedAt ? (
                        <>
                          <Bell size={16} aria-hidden="true" /> Bật lại nhắc Telegram
                        </>
                      ) : (
                        <>
                          <BellOff size={16} aria-hidden="true" /> Đã tiếp nhận, ngừng nhắc mục này
                        </>
                      )}
                    </AdminButton>
                  )}
                  {canReconcile && (
                    <AdminButton
                      variant="primary"
                      className="w-full"
                      type="button"
                      onClick={() => void reconcile()}
                      loading={working}
                      disabled={loading}
                    >
                      <RefreshCw size={16} aria-hidden="true" />
                      {working ? 'Đang hỏi cổng thanh toán…' : 'Đối soát lại với cổng thanh toán'}
                    </AdminButton>
                  )}
                  {canRefund && !refundOpen && (
                    <AdminButton
                      variant="secondary"
                      className="w-full"
                      type="button"
                      onClick={() => setRefundOpen(true)}
                      disabled={working || loading}
                    >
                      <Wallet size={16} aria-hidden="true" /> Yêu cầu hoàn toàn bộ
                    </AdminButton>
                  )}
                  {canRefund && refundOpen && (
                    <form
                      className="space-y-3 rounded-lg border border-border bg-base p-3"
                      onSubmit={(event) => void requestRefund(event)}
                    >
                      <p className="text-sm font-semibold text-ink">Gửi yêu cầu hoàn toàn bộ</p>
                      <p className="text-sm text-muted">
                        Yêu cầu này gọi cổng thanh toán. Nếu chưa xác minh được kết quả, giao dịch
                        sẽ tiếp tục nằm trong hàng chờ.
                      </p>
                      <AdminSelect
                        id="payment-refund-reason-group"
                        label="Nhóm lý do"
                        value={refundReason}
                        onValueChange={setRefundReason}
                        required
                        options={[
                          { value: 'SystemError', label: 'Lỗi hệ thống' },
                          { value: 'BuyerRequested', label: 'Khách yêu cầu' },
                          { value: 'OrganizerCancelled', label: 'Ban tổ chức hủy' },
                        ]}
                      />
                      <AdminTextArea
                        id="payment-refund-note"
                        label="Lý do xử lý"
                        value={refundNote}
                        onChange={(event) => setRefundNote(event.target.value)}
                        maxLength={1000}
                        required
                      />
                      <div className="rounded-lg border border-amber-500/40 bg-amber-500/10 p-3">
                        <AdminCheckbox
                          id="payment-refund-override"
                          label="Cho phép hoàn dù vé đã check-in"
                          description="Chỉ bật khi đã xác minh và được phép xử lý ngoại lệ này. Lý do ghi đè sẽ được lưu vào nhật ký."
                          checked={overrideCheckedIn}
                          onCheckedChange={(checked) => {
                            setOverrideCheckedIn(checked === true);
                            if (checked !== true) setOverrideReason('');
                          }}
                        />
                      </div>
                      {overrideCheckedIn && (
                        <AdminTextArea
                          id="payment-refund-override-reason"
                          label="Lý do ghi đè check-in"
                          value={overrideReason}
                          onChange={(event) => setOverrideReason(event.target.value)}
                          maxLength={1000}
                          required
                        />
                      )}
                      <div className="flex flex-wrap justify-end gap-2">
                        <AdminButton
                          variant="secondary"
                          type="button"
                          onClick={closeRefundForm}
                          disabled={working}
                        >
                          Hủy
                        </AdminButton>
                        <AdminButton
                          variant="primary"
                          type="submit"
                          loading={working}
                          disabled={
                            !refundNote.trim() ||
                            (overrideCheckedIn && !overrideReason.trim())
                          }
                        >
                          {working ? 'Đang gửi…' : 'Xác nhận yêu cầu hoàn'}
                        </AdminButton>
                      </div>
                    </form>
                  )}
                  {!canReconcile && !canRefund && (
                    <p className="flex items-start gap-2 rounded-lg border border-border bg-base p-3 text-sm text-muted">
                      <CheckCircle2 className="mt-0.5 shrink-0" size={16} aria-hidden="true" />
                      Mục này không có thao tác tự động an toàn. Kiểm tra provider reference và ghi
                      chú với cổng thanh toán trước khi xử lý ngoài hệ thống.
                    </p>
                  )}
                </div>
              </>
            )}
          </section>
        )}
      </div>
    </section>
  );
}

type CopyState = 'idle' | 'done' | 'error';

function Detail({
  label,
  value,
  copyable = false,
}: {
  label: string;
  value: string;
  copyable?: boolean;
}) {
  const [copyState, setCopyState] = useState<CopyState>('idle');
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value);
      setCopyState('done');
      window.setTimeout(() => setCopyState('idle'), 2000);
    } catch {
      setCopyState('error');
    }
  };
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold text-muted">{label}</dt>
      <dd className="mt-1 flex min-w-0 items-start justify-between gap-2 break-all text-ink">
        <span>{value}</span>
        {copyable && (
          <span className="flex shrink-0 items-center gap-1">
            {copyState === 'done' && <StatusBadge tone="success">Đã chép</StatusBadge>}
            <button
              type="button"
              className="shrink-0 rounded p-1 text-muted hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent"
              aria-label={copyState === 'done' ? `Đã sao chép ${label}` : `Sao chép ${label}`}
              onClick={() => void copy()}
            >
              <span className="flex min-h-11 min-w-11 items-center justify-center">
                <Copy size={14} aria-hidden="true" />
              </span>
            </button>
          </span>
        )}
      </dd>
      {copyState === 'error' && (
        <p className="mt-1 text-xs font-semibold text-[color:var(--t-cancel)]" role="alert">
          Không chép được tự động — hãy chọn nội dung và sao chép thủ công.
        </p>
      )}
    </div>
  );
}

function statusLabel(status: PaymentException['status']) {
  return status === 'Pending' ? 'Đang chờ' : status === 'Resolved' ? 'Đã xử lý' : 'Đã hoàn tiền';
}

/** Tông màu badge theo trạng thái ngoại lệ — chỉ là hình thức. */
function statusTone(status: PaymentException['status']): 'warning' | 'success' | 'info' {
  return status === 'Pending' ? 'warning' : status === 'Resolved' ? 'success' : 'info';
}

function paymentStatusLabel(status: string) {
  return PAYMENT_STATUS_LABELS[status] ?? status;
}

function typeLabel(type: string) {
  const labels: Record<string, string> = {
    [PAYMENT_REVIEW]: 'Cần kiểm tra thanh toán',
    [AMOUNT_MISMATCH]: 'Sai lệch số tiền',
    [REFUND_PENDING]: 'Đang chờ xác nhận hoàn tiền',
    LateSuccessRefundPending: 'Thanh toán đến muộn, chờ hoàn tiền',
    ReversedOrRefundedExternally: 'Provider báo đảo giao dịch',
    ProviderDispute: 'Tranh chấp với provider',
  };
  return labels[type] ?? type;
}

function reviewMessage(result: ReviewResult) {
  if (result.outcome === 'Settled')
    return 'Provider xác nhận thanh toán thành công; hệ thống đã cập nhật qua luồng settlement.';
  if (result.outcome === 'LateSuccessRefundPending')
    return 'Provider xác nhận thanh toán đến muộn; giao dịch đã được chuyển sang hàng chờ hoàn tiền.';
  if (result.outcome === 'PaymentNotCaptured')
    return 'Provider xác nhận chưa thu tiền; payment đã chuyển sang hết hạn và được gỡ khỏi hàng chờ.';
  if (result.outcome === 'StillRequiresReview')
    return `Provider trả trạng thái ${result.providerStatus}; mục này vẫn cần rà soát.`;
  return `Provider trả trạng thái ${result.providerStatus}; kết quả: ${result.outcome}${result.detail ? ` (${result.detail})` : ''}.`;
}

function shortId(value: string) {
  return value.length > 12 ? `${value.slice(0, 8)}…${value.slice(-4)}` : value;
}

function formatDate(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? '—'
    : new Intl.DateTimeFormat('vi-VN', { dateStyle: 'short', timeStyle: 'short' }).format(date);
}

function messageOf(error: unknown, fallback: string) {
  if (error instanceof ApiError) return error.message;
  if (error instanceof Error) return error.message;
  return fallback;
}
