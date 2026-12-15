import { type FormEvent, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { apiFetch } from '../../shared/apiClient.v2';
import { formatMinor } from '../../shared/money';
import { useAuth } from '../../shared/auth';
import { operationError } from '../../shared/operationErrors';
import { formatDateTime } from '../catalogLabels';
import { PageHeader } from '../ui';
import { AdminButton, AdminCheckbox, AdminTextField } from '../ui/arc';
import { EventPayoutsPanel } from './EventPayoutsPanel';
import './payouts.css';
import './finance-workspace.css';

/** Ngày theo giờ máy người dùng, không phải UTC — xem `localDateInputValue`. */
function localDateInputValue(date = new Date()): string {
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 10);
}
type Payout = {
  orderId: string;
  amountMinor: number | null;
  currency: string;
  status: string | null;
  payoutReference: string | null;
  confirmedAt: string | null;
};
const labels: Record<string, string> = {
  Calculated: 'Đã tính',
  Reconciled: 'Đã đối soát',
  PayoutScheduled: 'Đã lên lịch chi',
  PayoutConfirmed: 'Đã xác nhận chi trả',
};

export function PayoutsPage() {
  const { hasPermission, session } = useAuth();
  const [params, setParams] = useSearchParams();
  const eventMode =
    params.get('scope') === 'event' || (!params.get('orderId') && params.get('scope') !== 'order');
  const [eventBusy, setEventBusy] = useState(false);
  const [orderId, setOrderId] = useState(params.get('orderId') ?? '');
  const [data, setData] = useState<Payout | null>(null);
  const [busy, setBusy] = useState(false);
  const locked = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [reference, setReference] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const currentId = params.get('orderId') ?? '';
  useEffect(() => {
    setBusy(false);
    setData(null);
    setReference('');
    setConfirmed(false);
    setError('');
    setNotice('');
    if (eventMode || !currentId) return;
    const controller = new AbortController();
    setBusy(true);
    apiFetch<Payout>(`/api/admin/financial/orders/${encodeURIComponent(currentId)}/payout`, {
      signal: controller.signal,
    })
      .then((value) => {
        if (!controller.signal.aborted) setData(value);
      })
      .catch((e) => {
        if (!controller.signal.aborted) setError(operationError(e));
      })
      .finally(() => {
        if (!controller.signal.aborted) setBusy(false);
      });
    return () => controller.abort();
  }, [currentId, eventMode]);
  const transition =
    data?.status === 'Calculated'
      ? 'reconcile'
      : data?.status === 'Reconciled'
        ? 'schedule'
        : data?.status === 'PayoutScheduled'
          ? 'confirm'
          : null;
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!data || !transition || !confirmed || locked.current) return;
    locked.current = true;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      const next = await apiFetch<Payout>(
        `/api/admin/financial/orders/${encodeURIComponent(data.orderId)}/payout/${transition}`,
        {
          method: 'POST',
          body: JSON.stringify(transition === 'confirm' ? { referenceId: reference.trim() } : {}),
        }
      );
      setData(next);
      setConfirmed(false);
      setNotice('Đã cập nhật trạng thái chi trả.');
    } catch (e) {
      setError(operationError(e, session));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  };
  return (
    <section className="payout-page">
      <PageHeader
        eyebrow="Tài chính / Chi trả ban tổ chức"
        title="Chi trả ban tổ chức"
        description="Chọn sự kiện để đối soát và quản lý khoản chi trả."
        actions={
          <nav className="payout-scope" aria-label="Phạm vi chi trả">
            <AdminButton
              variant={eventMode ? 'primary' : 'secondary'}
              aria-pressed={eventMode}
              disabled={busy || eventBusy}
              onClick={() => setParams({ scope: 'event' })}
            >
              Theo sự kiện
            </AdminButton>
            <AdminButton
              variant={!eventMode ? 'primary' : 'secondary'}
              aria-pressed={!eventMode}
              disabled={busy || eventBusy}
              onClick={() => setParams({ scope: 'order' })}
            >
              Theo đơn hàng
            </AdminButton>
          </nav>
        }
      />
      {eventMode ? (
        <EventPayoutsPanel onBusyChange={setEventBusy} />
      ) : (
        <>
          <form
            className="payout-order-lookup flex flex-wrap items-end gap-3"
            onSubmit={(e) => {
              e.preventDefault();
              setParams({ scope: 'order', orderId: orderId.trim() });
            }}
          >
            <div className="min-w-0 flex-1">
              <AdminTextField
                id="payout-order-id"
                label="Mã đơn hàng"
                required
                value={orderId}
                onChange={(e) => setOrderId(e.target.value)}
                disabled={busy}
              />
            </div>
            <AdminButton variant="secondary" type="submit" disabled={busy}>
              Tra cứu
            </AdminButton>
          </form>
          {busy && <p role="status">Đang xử lý…</p>}
          {error && (
            <p className="ui-error-banner" role="alert">
              {error}
            </p>
          )}
          {notice && (
            <p className="ui-success-banner" role="status">
              {notice}
            </p>
          )}
          {data && (
            <form onSubmit={(e) => void submit(e)} className="t-panel t-panel-bd space-y-4">
              <dl className="grid gap-4 sm:grid-cols-3">
                <div>
                  <dt className="text-sm text-muted">Khoản phải trả</dt>
                  <dd className="mt-2 text-xl font-bold">
                    {data.amountMinor === null
                      ? 'Chưa xác định'
                      : formatMinor(data.amountMinor, data.currency)}
                  </dd>
                </div>
                <div>
                  <dt className="text-sm text-muted">Trạng thái</dt>
                  <dd className="mt-2">
                    {data.status ? (labels[data.status] ?? data.status) : 'Chưa có dữ liệu'}
                  </dd>
                </div>
                <div>
                  <dt className="text-sm text-muted">Mã chi trả</dt>
                  <dd className="mt-2 break-all">{data.payoutReference ?? 'Chưa ghi nhận'}</dd>
                </div>
              </dl>
              {data.confirmedAt && (
                <p className="text-sm text-muted">
                  Xác nhận lúc {formatDateTime(data.confirmedAt)}
                </p>
              )}
              {transition && (
                <>
                  {transition === 'confirm' && (
                    <AdminTextField
                      id="payout-reference"
                      label="Mã giao dịch chi trả"
                      required
                      maxLength={200}
                      value={reference}
                      disabled={busy}
                      onChange={(e) => setReference(e.target.value)}
                    />
                  )}
                  <AdminCheckbox
                    id="payout-order-confirm"
                    label="Tôi đã kiểm tra chứng từ và xác nhận chuyển sang bước tiếp theo."
                    required
                    checked={confirmed}
                    disabled={busy}
                    onCheckedChange={(checked) => setConfirmed(checked === true)}
                  />
                  <AdminButton
                    variant="primary"
                    type="submit"
                    loading={busy}
                    disabled={!confirmed || data.amountMinor === null}
                  >
                    {transition === 'reconcile'
                      ? 'Xác nhận đã đối soát'
                      : transition === 'schedule'
                        ? 'Lên lịch chi trả'
                        : 'Xác nhận đã chi trả'}
                  </AdminButton>
                </>
              )}
            </form>
          )}
        </>
      )}
      {hasPermission('financial.payments.review.global') && (
        <details className="payout-refunds">
          <summary>
            Báo cáo hoàn tiền theo ngày <span>Tra cứu bổ sung</span>
          </summary>
          <DailyRefunds />
        </details>
      )}
    </section>
  );
}

function DailyRefunds() {
  const [date, setDate] = useState(() => localDateInputValue());
  const [data, setData] = useState<{
    date: string;
    totals: { currency: string; refundCount: number; grossRefundedMinor: number }[];
  } | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const load = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError('');
    setData(null);
    try {
      setData(await apiFetch(`/api/admin/payments/refunds/daily?date=${encodeURIComponent(date)}`));
    } catch (e) {
      setError(operationError(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <section className="t-panel t-panel-bd space-y-4">
      <h2 className="text-lg font-bold">Hoàn tiền theo ngày (UTC)</h2>
      <form className="flex flex-wrap items-end gap-3" onSubmit={(e) => void load(e)}>
        <AdminTextField
          id="payout-refund-date"
          label="Ngày UTC"
          required
          type="date"
          value={date}
          disabled={busy}
          onChange={(e) => setDate(e.target.value)}
        />
        <AdminButton variant="secondary" type="submit" loading={busy}>
          {busy ? 'Đang tải…' : 'Xem báo cáo'}
        </AdminButton>
      </form>
      {error && <p role="alert">{error}</p>}
      {data && (
        <div role="status">
          <p className="mb-2 text-sm text-muted">
            Ngày {data.date} · Chưa bao gồm phí cổng thanh toán
          </p>
          {data.totals.length === 0 ? (
            <p>Không có khoản hoàn tiền.</p>
          ) : (
            data.totals.map((t) => (
              <p key={t.currency}>
                {t.refundCount} giao dịch · {formatMinor(t.grossRefundedMinor, t.currency)}
              </p>
            ))
          )}
        </div>
      )}
    </section>
  );
}
