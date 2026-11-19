import { type FormEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { CalendarDays, CheckCheck, ClipboardList, LayoutDashboard, Search, Ticket } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import { WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerPortfolioAttendeePage, OrganizerPortfolioEvent, OrganizerPortfolioOverview } from '../shared/organizerApi';
import { formatMinor } from '../shared/money';
import { useAuth } from '../shared/auth';

type PortfolioStatus = 'all' | 'upcoming' | 'past' | 'pending' | 'draft' | 'cancelled';
const PAGE_SIZE = 20;

const FILTERS: { key: PortfolioStatus; label: string }[] = [
  { key: 'all', label: 'Tất cả' },
  { key: 'upcoming', label: 'Sắp tới' },
  { key: 'past', label: 'Đã qua' },
  { key: 'pending', label: 'Chờ duyệt' },
  { key: 'draft', label: 'Nháp' },
  { key: 'cancelled', label: 'Đã hủy' },
];

const STATUS_LABELS: Record<Exclude<PortfolioStatus, 'all'>, string> = {
  upcoming: 'Sắp tới',
  past: 'Đã qua',
  pending: 'Chờ duyệt',
  draft: 'Nháp',
  cancelled: 'Đã hủy',
};

function getStatus(event: OrganizerPortfolioEvent): Exclude<PortfolioStatus, 'all'> {
  if (event.status === 0) return 'draft';
  if (event.status === 1) return 'pending';
  if (event.status === 4) return 'cancelled';
  if (event.status === 3 || Date.parse(event.endAt) < Date.now()) return 'past';
  return 'upcoming';
}

function formatDate(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return date.toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'UTC' });
}

function formatDateTime(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? '—' : date.toLocaleString('vi-VN', {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'UTC',
  });
}

function formatMoney(amount: number, currency: string): string {
  return formatMinor(amount, currency, currency === 'VND' ? 'vi-VN' : 'en-US');
}

function Kpi({ icon: Icon, label, value, detail }: { icon: typeof Ticket; label: string; value: string; detail?: string }) {
  return (
    <div className="min-w-0 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      <div className="flex items-center justify-between gap-3 text-[#cbd5e1]">
        <span className="text-xs font-semibold">{label}</span>
        <Icon className="h-4 w-4 shrink-0 text-[#9ca3af]" aria-hidden="true" />
      </div>
      <p className="mt-2 truncate text-2xl font-black tabular-nums text-white">{value}</p>
      {detail && <p className="mt-1 text-xs text-[#cbd5e1]">{detail}</p>}
    </div>
  );
}

function OrganizerPortfolioOverview() {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const selectedEventId = params.get('eventId') ?? '';
  const [data, setData] = useState<OrganizerPortfolioOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [status, setStatus] = useState<PortfolioStatus>('all');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  const latestRequest = useRef(0);

  const load = useCallback(async () => {
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    try {
      const next = await organizerApi.getPortfolioOverview();
      if (requestId === latestRequest.current) setData(next);
    } catch (err) {
      if (requestId === latestRequest.current) setError(err instanceof Error ? err.message : 'Không thể tải tổng quan ban tổ chức.');
    } finally {
      if (requestId === latestRequest.current) setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);
  useEffect(() => { setPage(1); }, [selectedEventId]);
  useEffect(() => {
    const onOrganizationChanged = () => {
      latestRequest.current++;
      setData(null);
      void load();
    };
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    return () => window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
  }, [load]);

  const scopedEvents = useMemo(() => (data?.events ?? []).filter((event) => !selectedEventId || event.eventId === selectedEventId), [data, selectedEventId]);
  const eventStatuses = useMemo(() => scopedEvents.map((event) => [event.eventId, getStatus(event)] as const), [scopedEvents]);
  const counts = useMemo(() => {
    const result: Record<PortfolioStatus, number> = { all: eventStatuses.length, upcoming: 0, past: 0, pending: 0, draft: 0, cancelled: 0 };
    for (const [, value] of eventStatuses) result[value]++;
    return result;
  }, [eventStatuses]);
  const matchingEvents = useMemo(() => {
    const statuses = new Map(eventStatuses);
    const term = query.trim().toLocaleLowerCase('vi-VN');
    return scopedEvents.filter((event) =>
      (status === 'all' || statuses.get(event.eventId) === status) &&
      (!term || event.title.toLocaleLowerCase('vi-VN').includes(term)),
    );
  }, [scopedEvents, eventStatuses, query, status]);
  const visibleEvents = matchingEvents.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE);
  const totalTickets = scopedEvents.reduce((sum, event) => sum + event.ticketsIssued, 0);
  const maxEventTickets = Math.max(0, ...matchingEvents.map((event) => event.ticketsIssued));
  const scopedTickets = scopedEvents.reduce((sum, event) => sum + event.ticketsIssued, 0);
  const scopedCheckIns = scopedEvents.reduce((sum, event) => sum + event.checkedIn, 0);
  const scopedRevoked = scopedEvents.reduce((sum, event) => sum + event.ticketsRevoked, 0);
  const scopedPaidOrders = scopedEvents.reduce((sum, event) => sum + event.paidOrders, 0);
  const scopedCurrencies = [...scopedEvents.reduce((totals, event) => {
    totals.set(event.currency, (totals.get(event.currency) ?? 0) + event.netRevenueMinor);
    return totals;
  }, new Map<string, number>())];

  return (
    <OrganizerLayout
      activeItem="overview"
      title={<div className="flex items-center gap-3"><LayoutDashboard className="h-5 w-5 text-[#22c55e]" aria-hidden="true" /><h1 className="text-lg font-black text-white">Tổng quan ban tổ chức</h1></div>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => { window.location.assign('/'); }}
    >
      <div className="w-full space-y-5 px-5 py-6 sm:px-7">
        <header className="flex flex-wrap items-end justify-between gap-4 border-b border-[#1f2937] pb-4">
          <div>
            <h2 className="text-xl font-black text-white">{selectedEventId ? 'Hiệu quả sự kiện đã chọn' : 'Hiệu quả toàn bộ sự kiện'}</h2>
            <p className="mt-1 text-sm text-[#cbd5e1]">Số liệu toàn thời gian của tổ chức đang chọn. Doanh thu được tách theo tiền tệ.</p>
          </div>
          <label className="grid gap-1 text-xs font-semibold text-[#cbd5e1]">Lọc sự kiện
            <select value={selectedEventId} onChange={(event) => { const next = new URLSearchParams(params); if (event.target.value) next.set('eventId', event.target.value); else next.delete('eventId'); setParams(next); setPage(1); }} className="h-10 min-w-56 rounded-lg border border-[#1f2937] bg-[#111419] px-3 text-sm text-white outline-none focus:border-[#22c55e]">
              <option value="">Tất cả sự kiện</option>
              {(data?.events ?? []).map((event) => <option key={event.eventId} value={event.eventId}>{event.title}</option>)}
            </select>
          </label>
        </header>

        <WorkspaceState
          loading={loading && !data}
          error={data ? null : error}
          isEmpty={!data || scopedEvents.length === 0}
          emptyTitle="Chưa có sự kiện nào trong tổ chức này."
          emptyHint="Tạo sự kiện đầu tiên để theo dõi vé, check-in và doanh thu tại đây."
          onRetry={load}
        >
          {data && (
            <>
              <section aria-label="Chỉ số tổ chức" className="grid grid-cols-2 gap-3 xl:grid-cols-5">
                <Kpi icon={CalendarDays} label="Sự kiện" value={scopedEvents.length.toLocaleString('vi-VN')} detail={`${scopedEvents.filter((event) => event.status === 2).length.toLocaleString('vi-VN')} đã phát hành`} />
                <Kpi icon={Ticket} label="Vé còn hiệu lực" value={scopedTickets.toLocaleString('vi-VN')} detail={`${scopedRevoked.toLocaleString('vi-VN')} đã thu hồi`} />
                <Kpi icon={CheckCheck} label="Đã check-in" value={scopedCheckIns.toLocaleString('vi-VN')} detail={`${scopedTickets > 0 ? Math.round((scopedCheckIns / scopedTickets) * 100) : 0}% trên số vé còn hiệu lực`} />
                <Kpi icon={ClipboardList} label="Đơn đã thanh toán" value={scopedPaidOrders.toLocaleString('vi-VN')} />
                <div className="min-w-0 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
                  <div className="flex items-center justify-between gap-3 text-[#cbd5e1]">
                    <span className="text-xs font-semibold">Doanh thu sau hoàn</span>
                    <span className="text-xs text-[#9ca3af]">theo tiền tệ</span>
                  </div>
                  <div className="mt-2 space-y-1.5">
                    {scopedCurrencies.length === 0 ? <p className="text-lg font-black text-white">—</p> : scopedCurrencies.map(([currency, netRevenueMinor]) => (
                      <p key={currency} className="truncate text-lg font-black tabular-nums text-white" title={`${formatMoney(netRevenueMinor, currency)} ${currency}`}>
                        {formatMoney(netRevenueMinor, currency)}
                      </p>
                    ))}
                  </div>
                </div>
              </section>

              <section className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]" aria-labelledby="portfolio-events-title">
                <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] px-4 py-4 sm:px-5">
                  <div>
                    <h3 id="portfolio-events-title" className="text-sm font-black text-white">Sự kiện</h3>
                    <p className="mt-1 text-xs text-[#cbd5e1]">Vé, check-in, đơn hàng và doanh thu theo từng sự kiện.</p>
                  </div>
                  <label className="relative block w-full sm:w-64">
                    <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-[#9ca3af]" aria-hidden="true" />
                    <span className="sr-only">Tìm sự kiện</span>
                    <input value={query} onChange={(event) => { setQuery(event.target.value); setPage(1); }} type="search" placeholder="Tìm tên sự kiện" className="h-9 w-full rounded-lg border border-[#1f2937] bg-[#111419] pl-9 pr-3 text-sm text-white placeholder-[#9ca3af] outline-none focus:border-[#22c55e]" />
                  </label>
                </div>

                <div className="flex flex-wrap gap-2 border-b border-[#1f2937] px-4 py-3 sm:px-5" role="group" aria-label="Lọc theo trạng thái sự kiện">
                  {FILTERS.map((filter) => (
                    <button key={filter.key} type="button" aria-pressed={status === filter.key} onClick={() => { setStatus(filter.key); setPage(1); }} className={`rounded-lg border px-3 py-1.5 text-xs font-bold transition ${status === filter.key ? 'border-[#22c55e]/40 bg-[#22c55e]/10 text-[#4ade80]' : 'border-[#1f2937] bg-[#111419] text-[#cbd5e1] hover:bg-[#2d323f]'}`}>
                      {filter.label} ({counts[filter.key].toLocaleString('vi-VN')})
                    </button>
                  ))}
                </div>

                {matchingEvents.length === 0 ? (
                  <div className="px-5 py-12 text-center">
                    <p className="text-sm font-semibold text-white">Không có sự kiện khớp với bộ lọc.</p>
                    <p className="mt-1 text-xs text-[#cbd5e1]">Thử trạng thái khác hoặc xóa từ khóa tìm kiếm.</p>
                  </div>
                ) : (
                  <div className="overflow-x-auto" role="region" aria-label="Bảng tổng hợp sự kiện" tabIndex={0}>
                    <table className="w-full min-w-[900px] border-collapse text-left text-xs">
                      <caption className="sr-only">Chỉ số theo từng sự kiện thuộc tổ chức</caption>
                      <thead className="bg-[#111419] text-[#cbd5e1]">
                        <tr>
                          <th scope="col" className="px-4 py-3 font-semibold">Sự kiện</th>
                          <th scope="col" className="px-3 py-3 font-semibold">Trạng thái</th>
                          <th scope="col" className="px-3 py-3 text-right font-semibold">Vé hiệu lực</th>
                          <th scope="col" className="px-3 py-3 text-right font-semibold">Check-in</th>
                          <th scope="col" className="px-3 py-3 text-right font-semibold">Đơn hàng</th>
                          <th scope="col" className="px-4 py-3 text-right font-semibold">Doanh thu sau hoàn</th>
                        </tr>
                      </thead>
                      <tbody>
                        {visibleEvents.map((event) => {
                          const eventStatus = getStatus(event);
                          const share = totalTickets > 0 ? Math.round((event.ticketsIssued / totalTickets) * 100) : 0;
                          const barWidth = maxEventTickets > 0 ? (event.ticketsIssued / maxEventTickets) * 100 : 0;
                          return (
                            <tr key={event.eventId} className="border-t border-[#1f2937] hover:bg-[#202631]">
                              <th scope="row" className="px-4 py-3 font-semibold text-white">
                                <Link to={`/my-events/${event.eventId}`} className="hover:text-[#4ade80] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#22c55e]">{event.title}</Link>
                                <span className="mt-1 block font-normal text-[#cbd5e1]">{formatDate(event.startAt)} UTC · {event.showCount} suất</span>
                              </th>
                              <td className="px-3 py-3"><span className="rounded-full bg-[#2d323f] px-2 py-1 font-semibold text-[#cbd5e1]">{STATUS_LABELS[eventStatus]}</span></td>
                              <td className="px-3 py-3 text-right tabular-nums text-white">
                                <span className="font-semibold">{event.ticketsIssued.toLocaleString('vi-VN')}</span>
                                <div className="mt-1.5 flex items-center justify-end gap-2">
                                  <div className="h-1.5 w-20 overflow-hidden rounded-full bg-[#111419]" role="img" aria-label={`${share}% tổng số vé`}><div aria-hidden="true" className="h-full rounded-full bg-[#6b7280]" style={{ width: `${barWidth}%` }} /></div>
                                  <span className="text-[11px] text-[#cbd5e1]">{share}%</span>
                                </div>
                              </td>
                              <td className="px-3 py-3 text-right tabular-nums text-white">{event.checkedIn.toLocaleString('vi-VN')}</td>
                              <td className="px-3 py-3 text-right tabular-nums text-white">{event.paidOrders.toLocaleString('vi-VN')}</td>
                              <td className="whitespace-nowrap px-4 py-3 text-right font-semibold tabular-nums text-white">{formatMoney(event.netRevenueMinor, event.currency)}</td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
                {matchingEvents.length > 0 && (
                  <div className="flex flex-wrap items-center justify-between gap-3 border-t border-[#1f2937] px-4 py-3 sm:px-5">
                    <p className="text-xs text-[#cbd5e1]">{matchingEvents.length.toLocaleString('vi-VN')} sự kiện khớp</p>
                    {matchingEvents.length > PAGE_SIZE && (
                      <div className="flex items-center gap-2">
                        <button type="button" aria-label="Trang trước" disabled={page <= 1} onClick={() => setPage((current) => current - 1)} className="rounded-md border border-[#1f2937] px-3 py-1.5 text-xs font-semibold text-[#cbd5e1] hover:bg-[#2d323f] disabled:pointer-events-none disabled:opacity-40">Trước</button>
                        <span className="text-xs tabular-nums text-[#cbd5e1]">Trang {page} / {Math.ceil(matchingEvents.length / PAGE_SIZE)}</span>
                        <button type="button" aria-label="Trang sau" disabled={page >= Math.ceil(matchingEvents.length / PAGE_SIZE)} onClick={() => setPage((current) => current + 1)} className="rounded-md border border-[#1f2937] px-3 py-1.5 text-xs font-semibold text-[#cbd5e1] hover:bg-[#2d323f] disabled:pointer-events-none disabled:opacity-40">Sau</button>
                      </div>
                    )}
                  </div>
                )}
              </section>
              <p className="text-xs text-[#9ca3af]">Doanh thu sau hoàn = đơn đã thanh toán trừ các khoản hoàn đã được xác nhận; chưa trừ phí nền tảng hoặc phí provider. Không cộng số tiền khác currency.</p>
            </>
          )}
        </WorkspaceState>
        {data && loading && <p className="text-xs text-[#cbd5e1]" role="status">Đang cập nhật…</p>}
        {data && error && <p className="text-xs text-amber-400" role="alert">{error}{' '}<button type="button" onClick={() => void load()} className="font-bold underline">Thử lại</button></p>}
      </div>
    </OrganizerLayout>
  );
}

export default function OrganizerPortfolioOverviewPage() {
  return <OrganizerPortfolioOverview />;
}

export function OrganizerTicketsManagementPage() {
  return <OrganizerPortfolioTicketsPage />;
}

function OrganizerPortfolioTicketsPage() {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const eventId = params.get('eventId') ?? '';
  const status = params.get('status') ?? '';
  const q = params.get('q') ?? '';
  const page = Math.max(1, Number(params.get('page')) || 1);
  const [search, setSearch] = useState(q);
  const [data, setData] = useState<OrganizerPortfolioAttendeePage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const latestRequest = useRef(0);
  const { hasPermission } = useAuth();

  const load = useCallback(async (signal?: AbortSignal) => {
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    setData(null);
    try {
      const result = await organizerApi.getPortfolioAttendees({
        eventId: eventId || undefined,
        status: (status || undefined) as 'issued' | 'revoked' | undefined,
        q: q || undefined,
        page,
        pageSize: 25,
      }, signal);
      if (requestId === latestRequest.current) setData(result);
    } catch (reason) {
      if (requestId === latestRequest.current && !signal?.aborted) {
        setError(reason instanceof Error ? reason.message : 'Không thể tải danh sách vé.');
      }
    } finally {
      if (requestId === latestRequest.current && !signal?.aborted) setLoading(false);
    }
  }, [eventId, page, q, status]);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
  useEffect(() => { setSearch(q); }, [q]);
  useEffect(() => {
    const refreshForOrganization = () => { latestRequest.current++; void load(); };
    window.addEventListener('ticketing:organization-changed', refreshForOrganization);
    return () => window.removeEventListener('ticketing:organization-changed', refreshForOrganization);
  }, [load]);

  const changeFilters = (values: Record<string, string>) => {
    const next = new URLSearchParams(params);
    for (const [key, value] of Object.entries(values)) {
      if (value) next.set(key, value);
      else next.delete(key);
    }
    if (!('page' in values)) next.set('page', '1');
    setParams(next);
  };
  const tickets = data?.tickets;
  const totalPages = Math.max(1, Math.ceil((tickets?.totalCount ?? 0) / 25));
  const canManageCheckIn = hasPermission('admission.assignment.manage');

  return (
    <OrganizerLayout
      activeItem="tickets"
      title={<div className="flex items-center gap-3"><Ticket className="h-5 w-5 text-[#22c55e]" aria-hidden="true" /><h1 className="text-lg font-black text-white">Vé & check-in</h1></div>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => navigate('/')}
    >
      <div className="w-full space-y-5 px-5 py-6 sm:px-7">
        <header>
          <h2 className="text-xl font-black text-white">Danh sách vé đã phát hành</h2>
          <p className="mt-1 text-sm text-[#cbd5e1]">Mặc định hiển thị vé của tất cả sự kiện. Dữ liệu và phân trang được tải từ máy chủ.</p>
        </header>

        <form className="grid gap-3 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 md:grid-cols-[minmax(12rem,1fr)_minmax(12rem,1fr)_minmax(12rem,1fr)_auto]" onSubmit={(formEvent: FormEvent) => { formEvent.preventDefault(); changeFilters({ q: search.trim() }); }}>
          <label className="grid gap-1.5 text-xs font-semibold text-[#cbd5e1]">Tìm mã vé đầy đủ hoặc ghế
            <input value={search} onChange={(formEvent) => setSearch(formEvent.target.value)} maxLength={100} placeholder="Dán mã vé hoặc nhập số ghế" className="h-10 rounded-lg border border-[#1f2937] bg-[#111419] px-3 text-sm text-white outline-none focus:border-[#22c55e]" />
          </label>
          <label className="grid gap-1.5 text-xs font-semibold text-[#cbd5e1]">Sự kiện
            <select value={eventId} onChange={(formEvent) => changeFilters({ eventId: formEvent.target.value })} className="h-10 rounded-lg border border-[#1f2937] bg-[#111419] px-3 text-sm text-white outline-none focus:border-[#22c55e]">
              <option value="">Tất cả sự kiện</option>
              {(data?.events ?? []).map((event) => <option key={event.eventId} value={event.eventId}>{event.title}</option>)}
            </select>
          </label>
          <label className="grid gap-1.5 text-xs font-semibold text-[#cbd5e1]">Trạng thái vé
            <select value={status} onChange={(formEvent) => changeFilters({ status: formEvent.target.value })} className="h-10 rounded-lg border border-[#1f2937] bg-[#111419] px-3 text-sm text-white outline-none focus:border-[#22c55e]">
              <option value="">Tất cả trạng thái</option>
              <option value="issued">Còn hiệu lực</option>
              <option value="revoked">Đã thu hồi</option>
            </select>
          </label>
          <button type="submit" className="self-end rounded-lg bg-[#22c55e] px-4 py-2.5 text-sm font-bold text-[#07110a] hover:brightness-110">Tìm vé</button>
        </form>

        {error && <p role="alert" className="rounded-lg border border-red-500/30 bg-red-500/10 p-3 text-sm text-red-300">{error} <button type="button" onClick={() => void load()} className="font-bold underline">Thử lại</button></p>}
        {loading && !data ? <div aria-busy="true" className="rounded-xl border border-[#1f2937] bg-[#1c212b] px-6 py-12 text-center text-sm text-[#cbd5e1]">Đang tải danh sách vé…</div> : tickets && (
          <section className="overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]" aria-label="Danh sách vé toàn tổ chức">
            <div className="flex flex-wrap items-center justify-between gap-2 border-b border-[#1f2937] px-4 py-3 text-sm text-[#cbd5e1]">
              <p>{tickets.totalCount.toLocaleString('vi-VN')} vé · Trang {tickets.pageNumber} / {totalPages}</p>
              {loading && <span role="status" className="text-xs">Đang cập nhật…</span>}
            </div>
            {tickets.items.length === 0 ? <p className="px-5 py-12 text-center text-sm text-[#cbd5e1]">{tickets.totalCount ? 'Trang này không có vé; hãy quay lại trang trước.' : 'Không có vé phù hợp với bộ lọc.'}</p> : (
              <div className="overflow-x-auto" role="region" aria-label="Bảng vé, cuộn ngang để xem thêm" tabIndex={0}>
                <table className="w-full min-w-[1000px] border-collapse text-left text-xs">
                  <thead className="bg-[#111419] text-[#cbd5e1]"><tr>
                    <th scope="col" className="px-4 py-3 font-semibold">SỰ KIỆN</th>
                    <th scope="col" className="px-3 py-3 font-semibold">NGƯỜI NHẬN</th>
                    <th scope="col" className="px-3 py-3 font-semibold">MÃ VÉ</th>
                    <th scope="col" className="px-3 py-3 font-semibold">GHẾ</th>
                    <th scope="col" className="px-3 py-3 font-semibold">PHÁT HÀNH</th>
                    <th scope="col" className="px-3 py-3 font-semibold">TRẠNG THÁI</th>
                    <th scope="col" className="px-3 py-3 font-semibold">CHECK-IN</th>
                    {canManageCheckIn && <th scope="col" className="px-4 py-3 text-right font-semibold">THAO TÁC</th>}
                  </tr></thead>
                  <tbody>{tickets.items.map((ticket) => (
                    <tr key={ticket.ticketId} className="border-t border-[#1f2937] hover:bg-[#202631]">
                      <th scope="row" className="px-4 py-3 font-semibold text-white"><Link to={`/my-events/${ticket.eventId}/attendees`} className="hover:text-[#4ade80]">{ticket.eventTitle}</Link><span className="mt-1 block font-normal text-[#9ca3af]">{formatDateTime(ticket.showStartAt)} UTC</span></th>
                      <td className="px-3 py-3 text-[#cbd5e1]">{ticket.buyerEmail || 'Người mua không cung cấp email'}</td>
                      <td className="px-3 py-3 font-mono text-[#cbd5e1]" title={ticket.ticketId}>{ticket.ticketId.slice(0, 8).toUpperCase()}</td>
                      <td className="px-3 py-3 text-[#cbd5e1]">{ticket.seatLabel || '—'}</td>
                      <td className="whitespace-nowrap px-3 py-3 text-[#cbd5e1]">{formatDateTime(ticket.issuedAt)}</td>
                      <td className="px-3 py-3"><span className={`rounded-full px-2 py-1 font-semibold ${ticket.status === 0 ? 'bg-[#22c55e]/10 text-[#4ade80]' : 'bg-red-500/10 text-red-300'}`}>{ticket.status === 0 ? 'Còn hiệu lực' : 'Đã thu hồi'}</span></td>
                      <td className="px-3 py-3"><span className={`rounded-full px-2 py-1 font-semibold ${ticket.checkedIn ? 'bg-[#22c55e]/10 text-[#4ade80]' : 'bg-[#2d323f] text-[#cbd5e1]'}`}>{ticket.checkedIn ? 'Đã check-in' : 'Chưa check-in'}</span></td>
                      {canManageCheckIn && <td className="px-4 py-3 text-right"><Link to={`/my-events/${ticket.eventId}/checkin`} className="rounded-lg border border-[#374151] px-3 py-2 font-semibold text-white hover:border-[#22c55e]">Mở check-in</Link></td>}
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            )}
            {tickets.totalCount > 0 && <div className="flex items-center justify-between border-t border-[#1f2937] px-4 py-3">
              <button type="button" disabled={page <= 1 || loading} onClick={() => changeFilters({ page: String(page - 1) })} className="rounded-lg border border-[#374151] px-3 py-2 text-xs font-semibold text-white disabled:opacity-40">Trang trước</button>
              <span className="text-xs tabular-nums text-[#cbd5e1]">{tickets.totalCount.toLocaleString('vi-VN')} vé</span>
              <button type="button" disabled={page >= totalPages || loading} onClick={() => changeFilters({ page: String(page + 1) })} className="rounded-lg border border-[#374151] px-3 py-2 text-xs font-semibold text-white disabled:opacity-40">Trang sau</button>
            </div>}
          </section>
        )}
      </div>
    </OrganizerLayout>
  );
}
