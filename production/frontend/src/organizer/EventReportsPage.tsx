import { useCallback, useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { Search } from 'lucide-react';
import EventWorkspace, { WorkspacePagination, WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import type { OrganizerCheckInOperations, OrganizerRevenueReport } from '../shared/organizerApi';
import { formatMinor } from '../shared/money';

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

function formatDateTime(iso?: string | null): string {
  if (!iso) return '—';
  const value = new Date(iso);
  if (Number.isNaN(value.getTime())) return '—';
  return value.toLocaleString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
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

function todayUtcIso(): string {
  return new Date().toISOString().slice(0, 10);
}

function isoYearAgo(): string {
  const value = new Date();
  value.setUTCFullYear(value.getUTCFullYear() - 1);
  return value.toISOString().slice(0, 10);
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
  const [to, setTo] = useState(todayUtcIso());
  const [query, setQuery] = useState('');
  const [debouncedQuery, setDebouncedQuery] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<OrganizerRevenueReport | null>(null);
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
      subtitle={tab === 'checkin' ? 'Check-in theo cổng, nhân viên, giờ và kết quả quét.' : 'Doanh thu và hiệu quả bán vé của sự kiện — khoảng ngày theo UTC.'}
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      {/* Khoảng ngày — chỉ giá trị, nguồn số liệu do server chốt */}
      {tab !== 'checkin' && <div className="flex flex-wrap items-end gap-3">
        <div>
          <label htmlFor="report-from" className="mb-1 block text-xs font-semibold text-[#9ca3af]">
            Từ ngày (UTC)
          </label>
          <input
            id="report-from"
            type="date"
            value={from}
            onChange={(event) => changeFilter(() => setFrom(event.target.value))}
            className="h-9 rounded-lg border border-[#1f2937] bg-[#1c212b] px-2 text-xs text-white"
          />
        </div>
        <div>
          <label htmlFor="report-to" className="mb-1 block text-xs font-semibold text-[#9ca3af]">
            Đến ngày (UTC)
          </label>
          <input
            id="report-to"
            type="date"
            value={to}
            onChange={(event) => changeFilter(() => setTo(event.target.value))}
            className="h-9 rounded-lg border border-[#1f2937] bg-[#1c212b] px-2 text-xs text-white"
          />
        </div>
      </div>}

      {!ordersRoute && <div className="mt-5 flex flex-wrap gap-1.5 border-b border-[#1f2937] pb-3">
        {(['revenue', 'orders', 'checkin'] as const).map((key) => (
          <button
            key={key}
            type="button"
            aria-pressed={tab === key}
            onClick={() => switchTab(key)}
            className={`rounded-lg px-3.5 py-2 text-xs font-bold transition ${
              tab === key
                ? 'bg-[#22c55e] text-black'
                : 'bg-[#1c212b] text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
            }`}
          >
            {key === 'revenue' ? 'Doanh thu' : key === 'orders' ? 'Đơn hàng' : 'Check-in'}
          </button>
        ))}
      </div>}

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
                {checkInError && <p role="alert" className="text-xs text-amber-300">{checkInError}</p>}
                {checkInLoading && <p role="status" className="text-xs text-[#9ca3af]">Đang cập nhật thống kê…</p>}
                <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4"><dt className="text-xs text-[#cbd5e1]">Cổng đang hoạt động</dt><dd className="mt-1 text-xl font-black text-white">{checkInData.activeGateCount} / {checkInData.configuredGateCount}</dd></div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4"><dt className="text-xs text-[#cbd5e1]">Nhân viên được phân công</dt><dd className="mt-1 text-xl font-black text-white">{checkInData.assignedStaffCount.toLocaleString('vi-VN')}</dd></div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4"><dt className="text-xs text-[#cbd5e1]">Quét lỗi · 7 ngày</dt><dd className="mt-1 text-xl font-black text-white">{checkInData.failedScansLast7Days.toLocaleString('vi-VN')}</dd></div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4"><dt className="text-xs text-[#cbd5e1]">Quét trùng · 7 ngày</dt><dd className="mt-1 text-xl font-black text-white">{checkInData.duplicateScansLast7Days.toLocaleString('vi-VN')}</dd></div>
                </dl>
                <div className="grid gap-4 xl:grid-cols-2">
                  <CheckInBreakdown title="Check-in theo cổng · toàn thời gian" empty="Chưa có cổng hoặc lượt check-in." rows={checkInData.byGate.map((gate) => ({ key: gate.gateId, label: `${gate.name || gate.code}${gate.active ? '' : ' · ngừng hoạt động'}`, count: gate.checkedInCount }))} />
                  <CheckInBreakdown title="Check-in theo nhân viên · toàn thời gian" empty="Chưa có lượt check-in theo nhân viên." rows={(checkInData.byStaff ?? []).map((staff) => ({ key: staff.staffLabel, label: staff.staffLabel, count: staff.checkedInCount }))} />
                  <CheckInBreakdown title={`Kết quả quét · ${checkInData.scanAttemptRetentionDays} ngày gần nhất`} empty="Không có lần quét trong thời gian lưu audit." rows={(checkInData.byOutcomeLast7Days ?? []).map((outcome) => ({ key: outcome.outcome, label: checkInOutcomeLabel(outcome.outcome), count: outcome.scanCount }))} />
                  <CheckInBreakdown title="Check-in theo giờ · 24 giờ gần nhất" empty="Chưa có lượt check-in trong 24 giờ qua." rows={checkInData.byHourLast24Hours.map((hour) => ({ key: hour.hourUtc, label: formatDateTime(hour.hourUtc), count: hour.checkedInCount }))} />
                </div>
                <p className="text-xs leading-relaxed text-[#9ca3af]">Check-in theo cổng và nhân viên là tổng lượt được chấp nhận. Kết quả quét chỉ lưu trong {checkInData.scanAttemptRetentionDays} ngày theo chính sách audit của hệ thống.</p>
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
              <section aria-label="Tổng hợp doanh thu">
                <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Doanh thu sau hoàn · chưa trừ phí</p>
                    <p className="mt-2 text-xl font-black text-white">
                      {formatMinor(summary.netRevenueMinor, currency)}
                    </p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Tổng thu</p>
                    <p className="mt-2 text-xl font-black text-white">
                      {formatMinor(summary.grossRevenueMinor, currency)}
                    </p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Đã hoàn</p>
                    <p className="mt-2 text-xl font-black text-white">
                      {formatMinor(summary.refundedRevenueMinor, currency)}
                    </p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Vé bán / Check-in</p>
                    <p className="mt-2 text-xl font-black text-white">
                      {summary.ticketsIssued.toLocaleString('vi-VN')}
                      <span className="text-sm font-semibold text-[#9ca3af]">
                        {' '}/ {summary.checkedIn.toLocaleString('vi-VN')}
                      </span>
                    </p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Phí nền tảng</p>
                    <p className="mt-2 text-xl font-black text-white">{formatMinor(summary.platformFeeMinor, currency)}</p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Đã hoàn phí nền tảng</p>
                    <p className="mt-2 text-xl font-black text-white">{formatMinor(summary.platformFeeRefundedMinor, currency)}</p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">Phí cổng thanh toán</p>
                    <p className="mt-2 text-xl font-black text-white">
                      {summary.providerFeeMinor === null ? 'Chưa có dữ liệu' : formatMinor(summary.providerFeeMinor, currency)}
                    </p>
                    <p className="mt-1 text-xs text-[#9ca3af]">{providerFeeStatusLabel(summary.providerFeeStatus)}</p>
                  </div>
                  <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                    <p className="text-xs font-semibold text-[#9ca3af]">
                      {payoutLabel(summary.payoutStatus)}
                    </p>
                    <p className="mt-2 text-xl font-black text-white">
                      {summary.organizerPayableMinor === null ? 'Chưa có dữ liệu' : formatMinor(summary.organizerPayableMinor, currency)}
                    </p>
                  </div>
                </div>
              </section>

              <section className="mt-8" hidden={tab !== 'revenue'}>
                  <h2 className="text-sm font-black text-white">Theo suất diễn</h2>
                  {data.byShow.length === 0 ? (
                    <p className="mt-3 text-xs text-[#9ca3af]">Sự kiện chưa có suất diễn nào.</p>
                  ) : (
                    <div className="mt-3 overflow-x-auto rounded-xl border border-[#1f2937]">
                      <table className="w-full min-w-[640px] border-collapse text-left text-xs">
                        <caption className="sr-only">Doanh thu theo suất diễn</caption>
                        <thead>
                          <tr className="bg-[#1c212b] text-[#9ca3af]">
                            <th scope="col" className="px-3 py-2.5 font-semibold">Suất diễn</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đơn</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Tổng thu</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đã hoàn</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Sau hoàn</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.byShow.map((show) => (
                            <tr key={show.showId} className="border-t border-[#1f2937]">
                              <th scope="row" className="px-3 py-2.5 font-medium text-white">
                                {formatDateTime(show.startAt)}
                              </th>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">{show.paidOrders}</td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {formatMinor(show.grossRevenueMinor, currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {formatMinor(show.refundedRevenueMinor, currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-white">
                                {formatMinor(show.netRevenueMinor, currency)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
              </section>
              <section className="mt-8" hidden={tab !== 'orders'}>
                  <h2 className="text-sm font-black text-white">Đơn hàng</h2>
                  {/* Ô tìm email là quyền riêng: không có `catalog.events.attendees.read` thì không hiện,
                      đừng để người dùng gõ rồi ăn 403. */}
                  {canSearchByEmail && (
                    <div className="relative mt-3">
                      <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-[#9ca3af]" />
                      <label htmlFor="order-search" className="sr-only">Tìm theo email người mua</label>
                      <input
                        id="order-search"
                        type="search"
                        value={query}
                        onChange={(event) => changeFilter(() => setQuery(event.target.value))}
                        placeholder="Tìm theo email người mua"
                        className="h-10 w-full rounded-lg border border-[#1f2937] bg-[#1c212b] pl-9 pr-3 text-sm text-white placeholder-[#9ca3af] outline-none focus:border-[#22c55e]"
                      />
                    </div>
                  )}

                  {/* Lỗi của BỘ LỌC: cảnh báo tại chỗ, báo cáo bên trên vẫn còn nguyên. */}
                  {filterError && (
                    <p role="alert" className="mt-3 text-xs font-semibold text-amber-400">
                      {filterError}
                    </p>
                  )}

                  {data.orders.totalCount === 0 ? (
                    <p className="mt-4 text-xs text-[#9ca3af]">Không có đơn hàng khớp bộ lọc.</p>
                  ) : data.orders.items.length === 0 ? (
                    // Trang rỗng nhưng còn đơn = đang ở trang vượt quá trang cuối. "Không có đơn
                    // hàng khớp bộ lọc" ở đây là bịa, và bảng cũng không còn nút quay lại.
                    <div className="mt-4 rounded-xl border border-[#1f2937] bg-[#1c212b] px-4 py-8 text-center">
                      <p className="text-xs text-[#9ca3af]">
                        Trang {data.orders.pageNumber} không có dòng nào, nhưng còn{' '}
                        <strong className="text-white">{data.orders.totalCount.toLocaleString('vi-VN')}</strong>{' '}
                        đơn khớp bộ lọc.
                      </p>
                      <button
                        type="button"
                        onClick={() => changeFilter(() => setPage(1))}
                        className="mt-3 rounded-lg bg-[#22c55e] px-3.5 py-2 text-xs font-bold text-black transition hover:bg-[#16a34a]"
                      >
                        Về trang đầu
                      </button>
                    </div>
                  ) : (
                    <div className="mt-3 overflow-x-auto rounded-xl border border-[#1f2937]">
                      <table className="w-full min-w-[1320px] border-collapse text-left text-xs">
                        <caption className="sr-only">Danh sách đơn hàng của sự kiện</caption>
                        <thead>
                          <tr className="bg-[#1c212b] text-[#9ca3af]">
                            <th scope="col" className="px-3 py-2.5 font-semibold">Thời điểm</th>
                            <th scope="col" className="px-3 py-2.5 font-semibold">Trạng thái</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Số vé</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Tiền vé</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Tổng người mua trả</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Phí nền tảng</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Phí cổng thanh toán</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đã hoàn</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đã hoàn phí nền tảng</th>
                            <th scope="col" className="px-3 py-2.5 text-right font-semibold">Organizer phải trả</th>
                            <th scope="col" className="px-3 py-2.5 font-semibold">Trạng thái payout</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.orders.items.map((order) => (
                            <tr key={order.orderId} className="border-t border-[#1f2937]">
                              <th scope="row" className="px-3 py-2.5 font-medium text-white">
                                {formatDateTime(order.paidAt ?? order.createdAt)}
                              </th>
                              <td className="px-3 py-2.5 text-[#d1d5db]">{order.status}</td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">{order.ticketQuantity}</td>
                              <td className="px-3 py-2.5 text-right text-white">
                                {formatMinor(order.ticketSubtotalMinor, order.currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-white">
                                {formatMinor(order.buyerTotalMinor, order.currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {formatMinor(order.platformFeeMinor, order.currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {order.providerFeeMinor === null ? 'Chưa có dữ liệu' : formatMinor(order.providerFeeMinor, order.currency)}
                                <span className="mt-1 block text-[10px] text-[#9ca3af]">{providerFeeStatusLabel(order.providerFeeStatus)}</span>
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {order.refundedAmountMinor > 0
                                  ? formatMinor(order.refundedAmountMinor, order.currency)
                                  : '—'}
                              </td>
                              <td className="px-3 py-2.5 text-right text-[#d1d5db]">
                                {formatMinor(order.platformFeeRefundedMinor, order.currency)}
                              </td>
                              <td className="px-3 py-2.5 text-right text-white">
                                {order.organizerPayableMinor === null ? 'Chưa có dữ liệu' : formatMinor(order.organizerPayableMinor, order.currency)}
                              </td>
                              <td className="px-3 py-2.5 text-[#d1d5db]">
                                {payoutLabel(order.payoutStatus)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}

                  {data.orders.totalCount > 0 && (
                    <WorkspacePagination
                      page={data.orders.pageNumber}
                      totalPages={data.orders.totalPages}
                      totalCount={data.orders.totalCount}
                      unit="đơn hàng"
                      onChange={setPage}
                    />
                  )}
              </section>

              <p className="mt-6 text-xs leading-relaxed text-[#9ca3af]">
                Khoảng ngày tính trên thời điểm thanh toán (UTC). Doanh thu sau hoàn = tổng đơn đã
                thanh toán trừ phần đã hoàn mà hệ thống đã xác nhận; chỉ số này chưa trừ phí. Giữ chỗ và đơn chờ trả tiền
                không được tính vào doanh thu.
              </p>
            </>
          )}
        </WorkspaceState>
        {data && loading && <p className="mt-3 text-xs text-[#9ca3af]" role="status">Đang cập nhật dữ liệu…</p>}
        {data && error && (
          <p className="mt-3 text-xs text-amber-400" role="alert">
            {error}{' '}
            <button type="button" onClick={() => void load()} className="font-bold underline">Thử lại</button>
          </p>
        )}
        </div>
      </div>
    </EventWorkspace>
  );
}

function CheckInBreakdown({ title, empty, rows }: { title: string; empty: string; rows: { key: string; label: string; count: number }[] }) {
  return (
    <section className="min-w-0 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
      <h2 className="text-sm font-bold text-white">{title}</h2>
      {rows.length === 0 ? <p className="mt-3 text-xs text-[#cbd5e1]">{empty}</p> : (
        <ul className="mt-3 divide-y divide-[#303846]">
          {rows.map((row) => <li key={row.key} className="flex min-h-10 items-center justify-between gap-4 py-2 text-xs"><span className="min-w-0 break-words text-[#cbd5e1]">{row.label}</span><span className="shrink-0 font-semibold tabular-nums text-white">{row.count.toLocaleString('vi-VN')}</span></li>)}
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
