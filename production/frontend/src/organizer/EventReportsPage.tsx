import { calendarDateInZone, formatInEventZone, zoneLabel } from '../shared/eventTime';
import { useCallback, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import EventWorkspace, { WorkspacePagination, WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import type { OrganizerCheckInOperations, OrganizerRevenueReport } from '../shared/organizerApi';
import { formatMinor } from '../shared/money';
import { OcButton, SearchField, StateBlock, StatusBadge, UnderlineTabs } from './ui';
import type { BadgeTone } from '../components/arc/badge/badge';

// ============================================================
// Quản lý báo cáo — báo cáo DOANH THU/HIỆU QUẢ của sự kiện.
//
// Không có "báo cáo vi phạm": repo không có domain Violation/Incident/Moderation
// (đã rà toàn bộ backend). Nút này vì vậy báo cáo bán hàng — thứ đã có nguồn số liệu thật.
// Một tab "Đơn hàng" dùng chung endpoint để quick action "Đơn hàng" không bị bấm-chết.
// ============================================================

const PAGE_SIZE = 20;
/** Debounce ô tìm kiếm đơn — đủ để gõ xong một từ khóa. */
const SEARCH_DEBOUNCE_MS = 350;

type ReportTab = 'revenue' | 'orders' | 'checkin';

/** Giờ hiển thị và khoảng ngày lọc đều theo múi giờ sự kiện (server dùng cùng múi giờ). */
function formatDateTime(iso?: string | null, timeZone?: string): string {
  return formatInEventZone(iso, timeZone);
}

function providerFeeStatusLabel(status: OrganizerRevenueReport['summary']['providerFeeStatus']): string {
  return status === 'Reconciled' ? 'Đã đối soát' : status === 'Reported' ? 'Đã ghi nhận' : 'Chưa đối soát';
}

function payoutLabel(status: OrganizerRevenueReport['summary']['payoutStatus'] | OrganizerRevenueReport['orders']['items'][number]['payoutStatus']): string {
  if (status === 'PayoutConfirmed') return 'Đã thực nhận';
  if (status === 'Mixed') return 'Trạng thái payout hỗn hợp';
  if (status === null || status === 'Unknown') return 'Chưa có dữ liệu';
  return `Phải trả theo chính sách · ${status === 'Calculated' ? 'Đã tính' : status === 'Reconciled' ? 'Đã đối soát' : 'Đã lên lịch chi'}`;
}

function providerFeeTone(status: OrganizerRevenueReport['summary']['providerFeeStatus']): BadgeTone {
  return status === 'Reconciled' ? 'success' : status === 'Reported' ? 'info' : 'warning';
}

const dateInputClass = 'h-10 rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-3 text-sm text-[var(--tbx-ink)] outline-none focus:border-[var(--tbx-border-strong)] [color-scheme:dark]';

function MoneyRow({ label, value, strong, muted, divider }: { label: string; value: ReactNode; strong?: boolean; muted?: boolean; divider?: boolean }) {
  return (
    <div className={`flex items-center justify-between gap-4 py-2.5 ${divider ? 'border-t border-[var(--tbx-border)]' : ''}`}>
      <dt className={strong ? 'font-medium text-[var(--tbx-ink)]' : 'text-[var(--tbx-text-secondary)]'}>{label}</dt>
      <dd className={`oc-mono text-right ${strong ? 'font-medium text-[var(--tbx-ink)]' : muted ? 'text-[var(--tbx-muted)]' : 'text-[var(--tbx-ink)]'}`}>{value}</dd>
    </div>
  );
}

/** Mặc định theo lịch Việt Nam; múi giờ khác chỉ lệch ngày mặc định quanh nửa đêm, server vẫn tính đúng theo sự kiện. */
function todayLocalIso(): string {
  return calendarDateInZone(new Date());
}

function isoYearAgo(): string {
  const value = new Date();
  value.setUTCFullYear(value.getUTCFullYear() - 1);
  return calendarDateInZone(value);
}

export default function EventReportsPage() {
  const { eventId = '' } = useParams();
  const location = useLocation();
  const ordersRoute = location.pathname.endsWith('/orders');
  const navigate = useNavigate();
  const { hasPermission } = useAuth();
  /**
   * Ô tìm theo email người mua là quyền RIÊNG (`catalog.events.attendees.read`), không
   * phải quyền xem báo cáo: API trả 403 khi có `q` mà thiếu quyền đó. Hiện ô nhập cho
   * người chỉ có quyền báo cáo nghĩa là họ gõ email, nhận 403 và MẤT TRẮNG cả báo cáo.
   * Vì vậy: không có quyền thì không hiện ô, và không bao giờ gửi `q`.
   */
  const canSearchByEmail = hasPermission('catalog.events.attendees.read');
  const [searchParams, setSearchParams] = useSearchParams();
  const [tab, setTab] = useState<ReportTab>(() =>
    location.pathname.endsWith('/orders') || searchParams.get('tab') === 'orders'
      ? 'orders'
      : searchParams.get('tab') === 'checkin' ? 'checkin' : 'revenue'
  );
  const [from, setFrom] = useState(isoYearAgo());
  const [to, setTo] = useState(todayLocalIso());
  const [query, setQuery] = useState('');
  const [debouncedQuery, setDebouncedQuery] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<OrganizerRevenueReport | null>(null);
  const eventZone = data ? zoneLabel(data.event.timeZone, data.event.startAt) : '';
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  /** Lỗi riêng của bộ lọc — không thay thế trạng thái lỗi của cả trang. */
  const [filterError, setFilterError] = useState<string | null>(null);
  const [checkInData, setCheckInData] = useState<OrganizerCheckInOperations | null>(null);
  const [checkInLoading, setCheckInLoading] = useState(false);
  const [checkInError, setCheckInError] = useState<string | null>(null);
  const [checkInReload, setCheckInReload] = useState(0);
  /** Đã từng tải thành công ít nhất một lần — để biết 403 là lọc hay là mất quyền hẳn. */
  const loadedOnce = useRef(false);
  const latestRequest = useRef(0);

  useEffect(() => {
    const timer = setTimeout(() => setDebouncedQuery(query.trim()), SEARCH_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [query]);

  const load = useCallback(async () => {
    if (!eventId || tab === 'checkin') return;
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    setFilterError(null);
    try {
      const report = await organizerApi.getEventRevenueReport(eventId, {
        from,
        to,
        // Không có quyền thì không gửi q — thay vì gửi rồi ăn 403.
        q: canSearchByEmail && debouncedQuery ? debouncedQuery : undefined,
        page,
        pageSize: PAGE_SIZE,
      });
      if (requestId === latestRequest.current) {
        setData(report);
        loadedOnce.current = true;
      }
    } catch (err) {
      // 403 chỉ liên quan tới BỘ LỌC, không phải tới báo cáo. Giữ lại báo cáo đã tải và
      // báo riêng lỗi lọc, thay vì thay cả trang bằng trạng thái lỗi — người dùng không
      // mất số liệu chỉ vì gõ một ô không được phép.
      // Đọc qua ref chứ không qua state: đưa `data` vào deps sẽ tạo vòng lặp
      // load → setData → load.
      if (requestId !== latestRequest.current) return;
      if (err instanceof ApiError && err.status === 403 && loadedOnce.current) {
        setFilterError('Bộ lọc này cần quyền xem người tham dự nên đã bị chặn.');
        return;
      }
      setError(err instanceof Error ? err.message : 'Không thể tải báo cáo.');
    } finally {
      if (requestId === latestRequest.current) setLoading(false);
    }
  }, [eventId, from, to, debouncedQuery, page, canSearchByEmail, tab]);

  useEffect(() => { if (tab !== 'checkin') void load(); }, [load, tab]);

  useEffect(() => {
    if (tab !== 'checkin' || !eventId) return;
    const controller = new AbortController();
    setCheckInData(null);
    setCheckInLoading(true);
    setCheckInError(null);
    organizerApi.getEventCheckInOperations(eventId, controller.signal)
      .then((summary) => { if (!controller.signal.aborted) setCheckInData(summary); })
      .catch((reason: unknown) => {
        if (!controller.signal.aborted) setCheckInError(reason instanceof Error ? reason.message : 'Không thể tải thống kê check-in.');
      })
      .finally(() => { if (!controller.signal.aborted) setCheckInLoading(false); });
    return () => controller.abort();
  }, [eventId, tab, checkInReload]);

  const switchTab = (next: ReportTab) => {
    setTab(next);
    setPage(1);
    // Tab nằm trên URL để quick action "Đơn hàng" mở thẳng đúng bảng.
    setSearchParams(next === 'revenue' ? {} : { tab: next }, { replace: true });
  };

  // Đổi khoảng ngày/từ khóa thì trang cũ không còn ý nghĩa.
  const changeFilter = (apply: () => void) => { apply(); setPage(1); };

  const currency = data?.currency ?? 'VND';
  const summary = data?.summary;

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab={ordersRoute || tab === 'orders' ? 'orders' : 'reports'}
      title={data?.event.title ?? (tab === 'checkin' ? 'Báo cáo sự kiện' : 'Đang tải sự kiện…')}
      subtitle={tab === 'checkin' ? 'Check-in theo cổng, nhân viên, giờ và kết quả quét.' : `Doanh thu và hiệu quả bán vé của sự kiện — khoảng ngày theo giờ sự kiện${eventZone ? ` (${eventZone})` : ''}.`}
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <div className="flex flex-wrap items-end gap-3">
        {tab !== 'checkin' && (
          <>
            <div>
              <label htmlFor="report-from" className="mb-1 block text-xs text-[var(--tbx-muted)]">Từ ngày</label>
              <input id="report-from" type="date" value={from} onChange={(event) => changeFilter(() => setFrom(event.target.value))} className={dateInputClass} />
            </div>
            <div>
              <label htmlFor="report-to" className="mb-1 block text-xs text-[var(--tbx-muted)]">Đến ngày</label>
              <input id="report-to" type="date" value={to} onChange={(event) => changeFilter(() => setTo(event.target.value))} className={dateInputClass} />
            </div>
          </>
        )}
        <p className="ml-auto text-xs text-[var(--tbx-muted)]">Số tiền tính theo {currency}</p>
      </div>

      {!ordersRoute && (
        <div className="mt-4">
          <UnderlineTabs
            label="Loại báo cáo"
            active={tab}
            items={(['revenue', 'orders', 'checkin'] as const).map((key) => ({ key, label: key === 'revenue' ? 'Doanh thu' : key === 'orders' ? 'Đơn hàng' : 'Check-in', onSelect: () => switchTab(key) }))}
          />
        </div>
      )}

      <div className="mt-5">
        {tab === 'checkin' && (
          <WorkspaceState
            loading={checkInLoading && !checkInData}
            error={checkInData ? null : checkInError}
            isEmpty={!checkInData}
            emptyTitle="Chưa có dữ liệu check-in."
            onRetry={() => setCheckInReload((value) => value + 1)}
          >
            {checkInData && (
              <section aria-label="Thống kê check-in" className="space-y-5">
                {checkInError && <p role="alert" className="text-xs text-[var(--tbx-warning)]">{checkInError}</p>}
                {checkInLoading && <p role="status" className="text-xs text-[var(--tbx-muted)]">Đang cập nhật thống kê…</p>}
                <dl className="grid grid-cols-2 gap-4 lg:grid-cols-4">
                  {([
                    ['Cổng đang hoạt động', `${checkInData.activeGateCount} / ${checkInData.configuredGateCount}`],
                    ['Nhân viên được phân công', checkInData.assignedStaffCount.toLocaleString('vi-VN')],
                    ['Quét lỗi · 7 ngày', checkInData.failedScansLast7Days.toLocaleString('vi-VN')],
                    ['Quét trùng · 7 ngày', checkInData.duplicateScansLast7Days.toLocaleString('vi-VN')],
                  ] as const).map(([label, value]) => (
                    <div key={label} className="oc-panel p-5"><dt className="text-[13px] text-[var(--tbx-muted)]">{label}</dt><dd className="oc-mono mt-1 text-2xl font-medium text-[var(--tbx-ink)]">{value}</dd></div>
                  ))}
                </dl>
                <div className="grid gap-4 xl:grid-cols-2">
                  <CheckInBreakdown title="Check-in theo cổng · toàn thời gian" empty="Chưa có cổng hoặc lượt check-in." rows={checkInData.byGate.map((gate) => ({ key: gate.gateId, label: `${gate.name || gate.code}${gate.active ? '' : ' · ngừng hoạt động'}`, count: gate.checkedInCount }))} />
                  <CheckInBreakdown title="Check-in theo nhân viên · toàn thời gian" empty="Chưa có lượt check-in theo nhân viên." rows={(checkInData.byStaff ?? []).map((staff) => ({ key: staff.staffLabel, label: staff.staffLabel, count: staff.checkedInCount }))} />
                  <CheckInBreakdown title={`Kết quả quét · ${checkInData.scanAttemptRetentionDays} ngày gần nhất`} empty="Không có lần quét trong thời gian lưu audit." rows={(checkInData.byOutcomeLast7Days ?? []).map((outcome) => ({ key: outcome.outcome, label: checkInOutcomeLabel(outcome.outcome), count: outcome.scanCount }))} />
                  <CheckInBreakdown title="Check-in theo giờ · 24 giờ gần nhất" empty="Chưa có lượt check-in trong 24 giờ qua." rows={checkInData.byHourLast24Hours.map((hour) => ({ key: hour.hourUtc, label: formatDateTime(hour.hourUtc, data?.event.timeZone), count: hour.checkedInCount }))} />
                </div>
                <p className="text-xs leading-relaxed text-[var(--tbx-muted)]">Check-in theo cổng và nhân viên là tổng lượt được chấp nhận. Kết quả quét chỉ lưu trong {checkInData.scanAttemptRetentionDays} ngày theo chính sách audit của hệ thống.</p>
              </section>
            )}
          </WorkspaceState>
        )}
        <div hidden={tab === 'checkin'}>
        <WorkspaceState
          loading={loading && !data}
          error={data ? null : error}
          isEmpty={!data}
          emptyTitle="Chưa có dữ liệu báo cáo cho khoảng ngày này."
          onRetry={load}
        >
          {data && summary && (
            <>
              <div className={`${tab === 'revenue' ? 'grid' : 'hidden'} items-start gap-4 xl:grid-cols-[420px_minmax(0,1fr)]`}>
                <section aria-labelledby="report-money-title" className="oc-panel px-5 pb-4 pt-5">
                  <h2 id="report-money-title" className="text-base font-medium text-[var(--tbx-ink)]">Doanh thu</h2>
                  <p className="mt-0.5 text-xs text-[var(--tbx-muted)]">Theo đơn đã thanh toán trong khoảng ngày</p>
                  <dl className="mt-3 text-sm">
                    <MoneyRow label="Tổng thu" value={formatMinor(summary.grossRevenueMinor, currency)} />
                    <MoneyRow label="Đã hoàn" value={summary.refundedRevenueMinor > 0 ? `− ${formatMinor(summary.refundedRevenueMinor, currency)}` : formatMinor(0, currency)} muted />
                    <MoneyRow label="Doanh thu sau hoàn · chưa trừ phí" value={formatMinor(summary.netRevenueMinor, currency)} strong divider />
                    <MoneyRow label="Phí nền tảng" value={formatMinor(summary.platformFeeMinor, currency)} />
                    <MoneyRow label="Đã hoàn phí nền tảng" value={formatMinor(summary.platformFeeRefundedMinor, currency)} muted />
                    <MoneyRow
                      label="Phí cổng thanh toán"
                      value={<span className="inline-flex items-center gap-2"><StatusBadge tone={providerFeeTone(summary.providerFeeStatus)}>{providerFeeStatusLabel(summary.providerFeeStatus)}</StatusBadge>{summary.providerFeeMinor === null ? 'Chưa có dữ liệu' : formatMinor(summary.providerFeeMinor, currency)}</span>}
                    />
                    <div className="flex items-end justify-between gap-4 border-t border-[var(--tbx-border)] pt-3">
                      <dt className="min-w-0 text-[var(--tbx-text-secondary)]">{payoutLabel(summary.payoutStatus)}</dt>
                      <dd className="oc-mono shrink-0 text-xl font-medium text-[var(--tbx-ink)]">{summary.organizerPayableMinor === null ? 'Chưa có dữ liệu' : formatMinor(summary.organizerPayableMinor, currency)}</dd>
                    </div>
                  </dl>
                </section>

                <section aria-labelledby="report-shows-title" className="oc-panel overflow-hidden">
                  <div className="flex items-baseline justify-between gap-3 px-5 pb-3 pt-5">
                    <h2 id="report-shows-title" className="text-base font-medium text-[var(--tbx-ink)]">Theo suất diễn</h2>
                    <span className="oc-mono text-xs text-[var(--tbx-muted)]">{summary.ticketsIssued.toLocaleString('vi-VN')} vé · {summary.checkedIn.toLocaleString('vi-VN')} check-in</span>
                  </div>
                  {data.byShow.length === 0 ? (
                    <StateBlock kind="empty" title="Sự kiện chưa có suất diễn nào." />
                  ) : (
                    <div className="overflow-x-auto">
                      <table className="oc-table min-w-[560px]">
                        <caption className="sr-only">Doanh thu theo suất diễn</caption>
                        <thead><tr>
                          <th scope="col">Suất diễn</th>
                          <th scope="col" className="num">Đơn</th>
                          <th scope="col" className="num">Tổng thu</th>
                          <th scope="col" className="num">Đã hoàn</th>
                          <th scope="col" className="num">Sau hoàn</th>
                        </tr></thead>
                        <tbody>
                          {data.byShow.map((show) => (
                            <tr key={show.showId}>
                              <th scope="row" className="oc-mono text-xs font-normal">{formatDateTime(show.startAt, data?.event.timeZone)}</th>
                              <td className="num">{show.paidOrders}</td>
                              <td className="num">{formatMinor(show.grossRevenueMinor, currency)}</td>
                              <td className="num text-[var(--tbx-muted)]">{formatMinor(show.refundedRevenueMinor, currency)}</td>
                              <td className="num">{formatMinor(show.netRevenueMinor, currency)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </section>
              </div>
              <section className="oc-panel overflow-hidden" hidden={tab !== 'orders'} aria-labelledby="report-orders-title">
                  <div className="flex flex-wrap items-center justify-between gap-3 px-5 pb-3 pt-5">
                    <div>
                      <h2 id="report-orders-title" className="text-base font-medium text-[var(--tbx-ink)]">Đơn hàng</h2>
                      <p className="mt-0.5 text-xs text-[var(--tbx-muted)]">Mỗi dòng tách tiền vé, phí và phần ban tổ chức nhận</p>
                    </div>
                    {/* Ô tìm email là quyền riêng: không có `catalog.events.attendees.read` thì không hiện. */}
                    {canSearchByEmail && (
                      <SearchField
                        id="order-search"
                        label="Tìm theo email người mua"
                        value={query}
                        onChange={(event) => changeFilter(() => setQuery(event.target.value))}
                        placeholder="Tìm theo email người mua"
                        className="w-full sm:w-72"
                      />
                    )}
                  </div>

                  {/* Lỗi của BỘ LỌC: cảnh báo tại chỗ, báo cáo bên trên vẫn còn nguyên. */}
                  {filterError && (
                    <p role="alert" className="px-5 pb-3 text-xs text-[var(--tbx-warning)]">
                      {filterError}
                    </p>
                  )}

                  {data.orders.totalCount === 0 ? (
                    <StateBlock kind="empty" title="Không có đơn hàng khớp bộ lọc." />
                  ) : data.orders.items.length === 0 ? (
                    // Trang rỗng nhưng còn đơn = đang ở trang vượt quá trang cuối.
                    <StateBlock
                      kind="empty"
                      title={`Trang ${data.orders.pageNumber} không có dòng nào, nhưng còn ${data.orders.totalCount.toLocaleString('vi-VN')} đơn khớp bộ lọc.`}
                      action={<OcButton size="sm" onClick={() => changeFilter(() => setPage(1))}>Về trang đầu</OcButton>}
                    />
                  ) : (
                    <div className="overflow-x-auto" role="region" aria-label="Bảng đơn hàng, cuộn ngang để xem thêm" tabIndex={0}>
                      <table className="oc-table min-w-[1320px]" aria-busy={loading}>
                        <caption className="sr-only">Danh sách đơn hàng của sự kiện</caption>
                        <thead><tr>
                          <th scope="col">Thời điểm</th>
                          <th scope="col">Trạng thái</th>
                          <th scope="col" className="num">Vé</th>
                          <th scope="col" className="num">Tiền vé</th>
                          <th scope="col" className="num">Người mua trả</th>
                          <th scope="col" className="num">Phí nền tảng</th>
                          <th scope="col" className="num">Phí cổng</th>
                          <th scope="col" className="num">Đã hoàn</th>
                          <th scope="col" className="num">Hoàn phí nền tảng</th>
                          <th scope="col" className="num">BTC nhận</th>
                          <th scope="col">Thanh toán BTC</th>
                        </tr></thead>
                        <tbody>
                          {data.orders.items.map((order) => (
                            <tr key={order.orderId}>
                              <th scope="row" className="oc-mono whitespace-nowrap text-xs font-normal">{formatDateTime(order.paidAt ?? order.createdAt, data?.event.timeZone)}</th>
                              <td className="text-[var(--tbx-text-secondary)]">{order.status}</td>
                              <td className="num">{order.ticketQuantity}</td>
                              <td className="num">{formatMinor(order.ticketSubtotalMinor, order.currency)}</td>
                              <td className="num">{formatMinor(order.buyerTotalMinor, order.currency)}</td>
                              <td className="num">{formatMinor(order.platformFeeMinor, order.currency)}</td>
                              <td className="num">
                                {order.providerFeeMinor === null ? 'Chưa có dữ liệu' : formatMinor(order.providerFeeMinor, order.currency)}
                                <span className="mt-0.5 block text-[11px] text-[var(--tbx-muted)]">{providerFeeStatusLabel(order.providerFeeStatus)}</span>
                              </td>
                              <td className="num">{order.refundedAmountMinor > 0 ? formatMinor(order.refundedAmountMinor, order.currency) : '—'}</td>
                              <td className="num text-[var(--tbx-muted)]">{formatMinor(order.platformFeeRefundedMinor, order.currency)}</td>
                              <td className="num">{order.organizerPayableMinor === null ? 'Chưa có dữ liệu' : formatMinor(order.organizerPayableMinor, order.currency)}</td>
                              <td className="text-[var(--tbx-text-secondary)]">{payoutLabel(order.payoutStatus)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}

                  {data.orders.totalCount > 0 && (
                    <div className="border-t border-[var(--tbx-border)] px-5 pb-4">
                    <WorkspacePagination
                      pageSize={PAGE_SIZE}
                      page={data.orders.pageNumber}
                      totalPages={data.orders.totalPages}
                      totalCount={data.orders.totalCount}
                      unit="đơn hàng"
                      onChange={setPage}
                    />
                    </div>
                  )}
              </section>

              <p className="mt-5 text-xs leading-relaxed text-[var(--tbx-muted)]">
                Khoảng ngày tính trên thời điểm thanh toán, theo giờ của sự kiện. Doanh thu sau hoàn = tổng đơn đã
                thanh toán trừ phần đã hoàn mà hệ thống đã xác nhận; chỉ số này chưa trừ phí. Giữ chỗ và đơn chờ trả tiền
                không được tính vào doanh thu.
              </p>
            </>
          )}
        </WorkspaceState>
        {data && loading && <p className="mt-3 text-xs text-[var(--tbx-muted)]" role="status">Đang cập nhật dữ liệu…</p>}
        {data && error && (
          <p className="mt-3 text-xs text-[var(--tbx-warning)]" role="alert">
            {error}{' '}
            <button type="button" onClick={() => void load()} className="underline">Thử lại</button>
          </p>
        )}
        </div>
      </div>
    </EventWorkspace>
  );
}

function CheckInBreakdown({ title, empty, rows }: { title: string; empty: string; rows: { key: string; label: string; count: number }[] }) {
  return (
    <section className="oc-panel min-w-0 p-5">
      <h2 className="text-sm font-medium text-[var(--tbx-ink)]">{title}</h2>
      {rows.length === 0 ? <p className="mt-3 text-xs text-[var(--tbx-muted)]">{empty}</p> : (
        <ul className="mt-3 divide-y divide-[var(--tbx-border)]">
          {rows.map((row) => <li key={row.key} className="flex min-h-10 items-center justify-between gap-4 py-2 text-[13px]"><span className="min-w-0 break-words text-[var(--tbx-text-secondary)]">{row.label}</span><span className="oc-mono shrink-0 text-[var(--tbx-ink)]">{row.count.toLocaleString('vi-VN')}</span></li>)}
        </ul>
      )}
    </section>
  );
}

function checkInOutcomeLabel(outcome: string): string {
  const labels: Record<string, string> = {
    Accepted: 'Được chấp nhận', Replayed: 'Lặp lại cùng yêu cầu', AlreadyUsed: 'Vé đã check-in',
    InvalidToken: 'Mã QR không hợp lệ', ExpiredToken: 'Mã QR hết hạn', WrongShow: 'Sai suất diễn',
    Revoked: 'Vé đã thu hồi', ShowCancelled: 'Suất diễn đã hủy', Forbidden: 'Không có quyền quét',
    RateLimited: 'Vượt giới hạn quét', ValidationError: 'Dữ liệu quét không hợp lệ',
    QrKeysUnavailable: 'Không xác minh được khóa QR', IdempotencyKeyReused: 'Khóa yêu cầu đã dùng với dữ liệu khác',
    IdempotencyInProgress: 'Lượt quét đang được xử lý', Unauthenticated: 'Phiên nhân viên không hợp lệ',
  };
  return labels[outcome] ?? outcome;
}
