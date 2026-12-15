import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import {
  ArrowRight,
  CalendarDays,
  ChevronLeft,
  ChevronRight,
  RefreshCw,
  Search,
  Wallet,
} from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import { apiFetch } from '../../shared/apiClient.v2';
import { formatMinor } from '../../shared/money';
import { operationError } from '../../shared/operationErrors';
import { useAuth } from '../../shared/auth';
import { Modal } from '../ui';
import { AdminButton, AdminCheckbox, AdminTextField } from '../ui/arc';
import type { components, operations } from '../../shared/api.generated';

const labels: Record<string, string> = {
  Calculated: 'Chờ đối soát',
  Reconciled: 'Đã đối soát',
  PayoutScheduled: 'Đã lên lịch chi',
  PayoutConfirmed: 'Đã xác nhận chi trả',
};
const actions: Record<string, { path: string; label: string }> = {
  Calculated: { path: 'reconcile', label: 'Đối soát sự kiện' },
  Reconciled: { path: 'schedule', label: 'Lên lịch chi trả' },
  PayoutScheduled: { path: 'confirm', label: 'Xác nhận đã chi trả' },
};
const orderLabels: Record<string, string> = {
  Paid: 'Đã thanh toán',
  Refunded: 'Đã hoàn tiền',
  RefundPending: 'Đang hoàn tiền',
  LateSuccessRefundPending: 'Thanh toán muộn, chờ hoàn tiền',
};
type EventList = operations['listPayoutEvents']['responses'][200]['content']['application/json'];
type Group = components['schemas']['EventPayoutGroup'];
type EventPayout = components['schemas']['EventPayoutSummary'];

export function EventPayoutsPanel({ onBusyChange }: { onBusyChange: (value: boolean) => void }) {
  const { session } = useAuth();
  const [params, setParams] = useSearchParams();
  const eventId = params.get('eventId') ?? '';
  const detailPage = Math.max(1, Number(params.get('page')) || 1);
  const activeView = useRef('');
  activeView.current = `${eventId}:${detailPage}`;
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [listPage, setListPage] = useState(1);
  const [listRefresh, setListRefresh] = useState(0);
  const [events, setEvents] = useState<EventList | null>(null);
  const [listLoading, setListLoading] = useState(true);
  const [listError, setListError] = useState('');
  const [data, setData] = useState<EventPayout | null>(null);
  const [loading, setLoading] = useState(false);
  const [working, setWorking] = useState(false);
  const lock = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [selection, setSelection] = useState<{ group: Group; version: string } | null>(null);
  const [reference, setReference] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const picker = useRef<HTMLDetailsElement>(null);
  useEffect(() => {
    onBusyChange(working);
    return () => onBusyChange(false);
  }, [working, onBusyChange]);
  useEffect(() => {
    const controller = new AbortController();
    setListLoading(true);
    setListError('');
    setEvents(null);
    const queryParams = new URLSearchParams({ q: query, page: String(listPage), pageSize: '10' });
    apiFetch<EventList>(`/api/admin/financial/events?${queryParams}`, {
      signal: controller.signal,
    })
      .then((value) => {
        if (!controller.signal.aborted) setEvents(value);
      })
      .catch((e) => {
        if (!controller.signal.aborted) setListError(operationError(e));
      })
      .finally(() => {
        if (!controller.signal.aborted) setListLoading(false);
      });
    return () => controller.abort();
  }, [query, listPage, listRefresh]);
  const load = useCallback(
    async (signal?: AbortSignal) => {
      const view = `${eventId}:${detailPage}`;
      if (activeView.current !== view) return;
      setData(null);
      setError('');
      setSelection(null);
      if (!eventId) {
        setLoading(false);
        return;
      }
      setLoading(true);
      try {
        const result = await apiFetch<EventPayout>(
          `/api/admin/financial/events/${encodeURIComponent(eventId)}/payout?page=${detailPage}&pageSize=25`,
          { signal }
        );
        if (!signal?.aborted && activeView.current === view) setData(result);
      } catch (e) {
        if (!signal?.aborted && activeView.current === view) setError(operationError(e));
      } finally {
        if (!signal?.aborted && activeView.current === view) setLoading(false);
      }
    },
    [eventId, detailPage]
  );
  useEffect(() => {
    const controller = new AbortController();
    setNotice('');
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!data || !selection || !confirmed || lock.current) return;
    const action = actions[selection.group.status];
    if (!action || (action.path === 'confirm' && !reference.trim())) return;
    const submittedView = activeView.current;
    lock.current = true;
    setWorking(true);
    setError('');
    setNotice('');
    try {
      const result = await apiFetch<{ orderCount: number; amountMinor: number; currency: string }>(
        `/api/admin/financial/events/${encodeURIComponent(data.eventId)}/payout/${action.path}`,
        {
          method: 'POST',
          body: JSON.stringify({
            expectedVersion: selection.version,
            expectedOrderCount: selection.group.orderCount,
            expectedAmountMinor: selection.group.amountMinor,
            referenceId: action.path === 'confirm' ? reference.trim() : null,
          }),
        }
      );
      if (activeView.current !== submittedView) return;
      setNotice(
        `Đã cập nhật ${result.orderCount} đơn của ${data.title}, tổng ${formatMinor(result.amountMinor, result.currency)}.`
      );
      setConfirmed(false);
      setReference('');
      await load();
    } catch (e) {
      if (activeView.current === submittedView) setError(operationError(e, session));
    } finally {
      lock.current = false;
      setWorking(false);
    }
  };
  const money = (value: number | null) =>
    value === null ? 'Chưa xác định' : formatMinor(value, data?.currency);
  const nextGroup = data?.groups.find((group) => group.canTransition && actions[group.status]);
  const chooseAction = (group: Group) => {
    if (!data) return;
    setSelection({ group, version: data.version });
    setReference('');
    setConfirmed(false);
    setError('');
    setNotice('');
  };
  const cancelAction = () => {
    setSelection(null);
  };
  return (
    <section
      className={`payout-workspace${!eventId ? ' payout-workspace--picker-only' : ''}`}
      aria-label="Chi trả theo sự kiện"
    >
      <details ref={picker} className="payout-picker" open>
        <summary>
          <span>
            <CalendarDays size={18} aria-hidden="true" /> Chọn sự kiện
          </span>
          <span className="payout-picker-count">{events?.total ?? '…'}</span>
        </summary>
        <form
          className="payout-search"
          onSubmit={(e) => {
            e.preventDefault();
            setListPage(1);
            setQuery(search.trim());
            setListRefresh((value) => value + 1);
          }}
        >
          <AdminTextField
            id="payout-event-search"
            label="Tìm theo tên hoặc mã sự kiện"
            type="search"
            placeholder="Tên hoặc mã sự kiện…"
            maxLength={100}
            value={search}
            disabled={working}
            onChange={(e) => setSearch(e.target.value)}
          />
          <AdminButton
            variant="secondary"
            type="submit"
            aria-label="Tìm sự kiện"
            disabled={working || listLoading}
          >
            <Search size={18} aria-hidden="true" />
          </AdminButton>
        </form>
        {listError && (
          <p role="alert" className="ui-error-banner">
            {listError}
          </p>
        )}
        {listLoading ? (
          <p role="status" className="payout-picker-message">
            Đang tải sự kiện…
          </p>
        ) : (
          events && (
            <>
              <p className="payout-picker-meta">
                {query ? 'Kết quả tìm kiếm' : 'Danh sách sự kiện'} · Không gộp tổng tiền khác loại
                tiền tệ
              </p>
              {events.items.length === 0 ? (
                <p className="payout-picker-message">
                  Không tìm thấy sự kiện. Thử tên hoặc mã khác.
                </p>
              ) : (
                <>
                  <div className="payout-picker-columns" aria-hidden="true">
                    <span>Sự kiện</span>
                    <span className="payout-picker-meta-columns">
                      <span>Ngày diễn ra</span>
                      <span>Tiền tệ</span>
                    </span>
                    <span>Thao tác</span>
                  </div>
                  <ul className="payout-event-list">
                    {events.items.map((item) => (
                      <li key={item.eventId}>
                        <button
                          className="payout-event"
                          aria-pressed={item.eventId === eventId}
                          disabled={working}
                          onClick={() => {
                            if (item.eventId === eventId) void load();
                            else setParams({ scope: 'event', eventId: item.eventId });
                            if (
                              window.matchMedia('(max-width: 1100px)').matches &&
                              picker.current
                            ) {
                              picker.current.open = false;
                              picker.current.querySelector('summary')?.focus();
                            }
                          }}
                        >
                          <span className="payout-event-title">{item.title}</span>
                          <span className="payout-event-meta">
                            <span>{new Date(item.startAt).toLocaleDateString('vi-VN')}</span>
                            <span className="payout-event-currency">{item.currency}</span>
                          </span>
                          <span className="payout-event-detail-link">
                            Chi tiết <ArrowRight size={14} aria-hidden="true" />
                          </span>
                          {item.eventId === eventId && (
                            <span className="payout-event-selected">Đang xem</span>
                          )}
                        </button>
                      </li>
                    ))}
                  </ul>
                </>
              )}
              <nav className="payout-pagination" aria-label="Phân trang sự kiện">
                <AdminButton
                  variant="secondary"
                  type="button"
                  aria-label="Trang sự kiện trước"
                  disabled={listPage <= 1 || working}
                  onClick={() => setListPage(listPage - 1)}
                >
                  <ChevronLeft size={16} aria-hidden="true" />
                </AdminButton>
                <span>
                  {listPage} / {Math.max(1, Math.ceil(events.total / 10))}
                </span>
                <AdminButton
                  variant="secondary"
                  type="button"
                  aria-label="Trang sự kiện sau"
                  disabled={listPage * 10 >= events.total || working}
                  onClick={() => setListPage(listPage + 1)}
                >
                  <ChevronRight size={16} aria-hidden="true" />
                </AdminButton>
              </nav>
            </>
          )
        )}
      </details>
      <div className="payout-detail" aria-busy={loading || working}>
        {notice && (
          <p className="payout-notice" role="status">
            {notice}
          </p>
        )}
        {error && !selection && (
          <div className="ui-error-banner">
            <p role="alert">{error}</p>
            <AdminButton
              variant="secondary"
              className="mt-3"
              type="button"
              disabled={working}
              onClick={() => void load()}
            >
              Tải lại khoản chi trả
            </AdminButton>
          </div>
        )}
        {loading && (
          <div className="payout-empty" role="status">
            <RefreshCw size={28} aria-hidden="true" />
            <h2>Đang tổng hợp khoản chi trả…</h2>
            <p>Đang lấy số tiền và trạng thái của các đơn trong sự kiện.</p>
          </div>
        )}
        {!eventId && !loading && (
          <div className="payout-empty">
            <Wallet size={36} aria-hidden="true" />
            <h2>Chọn sự kiện để quản lý chi trả</h2>
            <p>
              Tìm sự kiện trong danh sách để xem khoản phải trả, đối soát và xác nhận chi tiền cho
              ban tổ chức.
            </p>
          </div>
        )}
        {data && (
          <>
            <header className="payout-event-header">
              <div>
                <p className="payout-eyebrow">Tổng quan chi trả · {data.currency}</p>
                <h2>{data.title}</h2>
                <p className="payout-subtitle">{data.totalOrders} đơn có phát sinh thanh toán</p>
              </div>
              <AdminButton
                variant="secondary"
                type="button"
                disabled={working || loading}
                onClick={() => void load()}
              >
                <RefreshCw size={16} aria-hidden="true" /> Làm mới
              </AdminButton>
            </header>
            {data.blockedReason && (
              <div role="alert" className="ui-error-banner">
                <strong>Chưa thể xử lý chi trả</strong>
                <p className="mt-1">{operationError(data.blockedReason)}</p>
              </div>
            )}
            <dl className="payout-totals">
              <div className="payout-total-primary">
                <dt>Còn phải chi trả</dt>
                <dd>{money(data.outstandingAmountMinor)}</dd>
                <span>Khoản phải trả chưa xác nhận chi</span>
              </div>
              <div>
                <dt>Đã chi trả</dt>
                <dd>{money(data.confirmedAmountMinor)}</dd>
                <span>Đã xác nhận bằng chứng từ</span>
              </div>
            </dl>
            {data.unknownOrderCount > 0 && (
              <p className="payout-warning">
                {data.unknownOrderCount} đơn chưa đủ dữ liệu chi trả. Cần đối chiếu trước khi xử lý
                sự kiện.
              </p>
            )}
            <section className="payout-process" aria-labelledby="payout-process-title">
              <div className="payout-section-heading">
                <div>
                  <h3 id="payout-process-title">Tiến trình chi trả</h3>
                  <p>Mỗi bước áp dụng cho các đơn ở cùng trạng thái.</p>
                </div>
              </div>
              <ol className="payout-stages">
                {data.groups.map((group, index) => (
                  <li key={group.status} className={group === nextGroup ? 'is-next' : ''}>
                    <span className="payout-stage-number" aria-hidden="true">
                      {index + 1}
                    </span>
                    <div className="payout-stage-info">
                      <h4>{labels[group.status] ?? 'Chưa xác định'}</h4>
                      <p>{group.orderCount} đơn</p>
                    </div>
                    <strong className="payout-stage-money">{money(group.amountMinor)}</strong>
                    <div className="payout-stage-action">
                      {group.canTransition && actions[group.status] ? (
                        <AdminButton
                          variant={group === nextGroup ? 'primary' : 'secondary'}
                          type="button"
                          disabled={working || !!selection}
                          onClick={() => chooseAction(group)}
                        >
                          {actions[group.status].label}
                          <ArrowRight size={16} aria-hidden="true" />
                        </AdminButton>
                      ) : (
                        <span className="payout-stage-hint">
                          {group.status === 'PayoutConfirmed' && group.orderCount > 0
                            ? 'Hoàn tất'
                            : group.orderCount > 0
                              ? 'Chưa thể xử lý'
                              : 'Chưa có đơn'}
                        </span>
                      )}
                    </div>
                  </li>
                ))}
              </ol>
              {selection && (
                <Modal
                  open
                  title={actions[selection.group.status].label}
                  description="Kiểm tra số đơn, khoản phải trả và chứng từ trước khi xác nhận."
                  onClose={() => {
                    if (!working) cancelAction();
                  }}
                  initialFocus="[data-cancel-payout]"
                  size="form"
                >
                  <form
                    onSubmit={(e) => void submit(e)}
                    className="payout-confirmation payout-confirmation-dialog"
                  >
                    {error && (
                      <div className="ui-error-banner">
                        <p role="alert">{error}</p>
                        <AdminButton
                          variant="secondary"
                          className="mt-3"
                          type="button"
                          disabled={working}
                          onClick={() => void load()}
                        >
                          Tải lại khoản chi trả
                        </AdminButton>
                      </div>
                    )}
                    <p className="payout-confirm-event">{data.title}</p>
                    <div className="payout-confirm-total">
                      <span>{selection.group.orderCount} đơn được cập nhật</span>
                      <strong>{money(selection.group.amountMinor)}</strong>
                    </div>
                    {selection.group.status === 'PayoutScheduled' ? (
                      <AdminTextField
                        id="payout-reference"
                        label="Mã giao dịch / chứng từ chi trả (bắt buộc)"
                        description="Mã này sẽ được lưu cho toàn bộ đơn trong lần chi trả."
                        required
                        maxLength={200}
                        disabled={working}
                        value={reference}
                        placeholder="Nhập mã giao dịch ngân hàng hoặc chứng từ"
                        onChange={(e) => setReference(e.target.value)}
                      />
                    ) : (
                      <p className="payout-subtitle">
                        Bước này cập nhật trạng thái xử lý; chưa ghi nhận đã chuyển tiền cho ban tổ
                        chức.
                      </p>
                    )}
                    <AdminCheckbox
                      id="payout-confirm-checkbox"
                      label="Tôi đã đối chiếu số đơn, tổng tiền và chứng từ cho đúng sự kiện."
                      required
                      checked={confirmed}
                      disabled={working}
                      onCheckedChange={(checked) => setConfirmed(checked === true)}
                    />
                    <div className="payout-confirm-actions">
                      <AdminButton
                        variant="secondary"
                        type="button"
                        disabled={working}
                        onClick={cancelAction}
                        data-cancel-payout=""
                      >
                        Hủy thao tác
                      </AdminButton>
                      <AdminButton
                        variant="primary"
                        type="submit"
                        loading={working}
                        disabled={
                          !confirmed ||
                          (selection.group.status === 'PayoutScheduled' && !reference.trim())
                        }
                      >
                        {working ? 'Đang xử lý…' : actions[selection.group.status].label}
                      </AdminButton>
                    </div>
                  </form>
                </Modal>
              )}
            </section>
            <section className="payout-orders" aria-labelledby="payout-orders-title">
              <div className="payout-section-heading">
                <div>
                  <h3 id="payout-orders-title">Chi tiết đơn hàng</h3>
                  <p>{data.orders.total} đơn · Số tiền là khoản phải trả cho ban tổ chức</p>
                </div>
              </div>
              <div
                className="payout-table-scroll"
                role="region"
                aria-labelledby="payout-orders-title"
                tabIndex={0}
              >
                <table className="payout-table">
                  <caption className="sr-only">
                    Khoản chi trả của từng đơn trong {data.title}
                  </caption>
                  <thead>
                    <tr>
                      <th scope="col">Đơn hàng</th>
                      <th scope="col">Trạng thái chi trả</th>
                      <th scope="col" className="payout-money-col">
                        Phải trả
                      </th>
                      <th scope="col">Chứng từ / ngày chi</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.orders.items.length === 0 ? (
                      <tr>
                        <td colSpan={4} className="payout-table-empty">
                          Chưa có đơn phát sinh thanh toán.
                        </td>
                      </tr>
                    ) : (
                      data.orders.items.map((row) => (
                        <tr key={row.orderId}>
                          <td data-label="Đơn hàng">
                            <Link
                              className="payout-order-link"
                              title={row.orderId}
                              aria-label={'Xem chi trả đơn ' + row.orderId}
                              aria-disabled={working}
                              onClick={(e) => {
                                if (working) e.preventDefault();
                              }}
                              to={
                                '/admin/payouts?scope=order&orderId=' +
                                encodeURIComponent(row.orderId)
                              }
                            >
                              #{row.orderId.slice(0, 8).toUpperCase()}
                              <ArrowRight size={13} aria-hidden="true" />
                            </Link>
                            <span className="payout-cell-note">
                              {orderLabels[row.orderStatus] ?? 'Cần đối chiếu trạng thái đơn'}
                            </span>
                          </td>
                          <td data-label="Trạng thái chi trả">
                            <span className="payout-status" data-status={row.status ?? 'unknown'}>
                              {row.status
                                ? (labels[row.status] ?? 'Chưa xác định')
                                : 'Chưa xác định'}
                            </span>
                          </td>
                          <td className="payout-money-col" data-label="Phải trả">
                            {row.amountMinor === null
                              ? 'Chưa xác định'
                              : formatMinor(row.amountMinor, row.currency)}
                          </td>
                          <td data-label="Chứng từ / ngày chi">
                            <span className="payout-reference-value">
                              {row.referenceId ?? 'Chưa có chứng từ'}
                            </span>
                            {row.confirmedAt && (
                              <time className="payout-cell-note" dateTime={row.confirmedAt}>
                                {new Date(row.confirmedAt).toLocaleString('vi-VN')}
                              </time>
                            )}
                          </td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>
              <nav
                className="payout-pagination payout-order-pagination"
                aria-label="Phân trang đơn chi trả"
              >
                <span>
                  {data.orders.total === 0
                    ? '0 đơn'
                    : (detailPage - 1) * 25 +
                      1 +
                      '–' +
                      Math.min(detailPage * 25, data.orders.total) +
                      ' / ' +
                      data.orders.total +
                      ' đơn'}
                </span>
                <div>
                  <AdminButton
                    variant="secondary"
                    type="button"
                    aria-label="Trang đơn trước"
                    disabled={detailPage <= 1 || working}
                    onClick={() =>
                      setParams({ scope: 'event', eventId, page: String(detailPage - 1) })
                    }
                  >
                    <ChevronLeft size={16} aria-hidden="true" />
                  </AdminButton>
                  <AdminButton
                    variant="secondary"
                    type="button"
                    aria-label="Trang đơn sau"
                    disabled={detailPage * 25 >= data.orders.total || working}
                    onClick={() =>
                      setParams({ scope: 'event', eventId, page: String(detailPage + 1) })
                    }
                  >
                    <ChevronRight size={16} aria-hidden="true" />
                  </AdminButton>
                </div>
              </nav>
            </section>
          </>
        )}
      </div>
    </section>
  );
}
