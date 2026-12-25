import { formatInEventZone, zoneLabel } from '../shared/eventTime';
import { type FormEvent, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ArrowRight, CheckCircle2, Info, X } from 'lucide-react';
import OrganizerLayout, { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import { WorkspacePagination } from './EventWorkspace';
import { MetricTile, OcButton, PageHeader, PrefixSelect, SearchField, StateBlock, StatusBadge, UnderlineTabs } from './ui';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerPortfolioAttendee, OrganizerPortfolioAttendeePage, OrganizerPortfolioEvent, OrganizerPortfolioOverview } from '../shared/organizerApi';
import { formatCompactAmount, formatMinor, fromMinor } from '../shared/money';
import { useAuth } from '../shared/auth';
import type { BadgeTone } from '../components/arc/badge/badge';

/**
 * Organizer V2 · H (Tổng quan tổ chức) and V3 · B (Tra cứu vé).
 * design/ticketing.pen → "OC V2 / Tổng quan tổ chức" and "OC V3 / Tổ chức / Tra cứu vé".
 */

type PortfolioStatus = 'all' | 'upcoming' | 'live' | 'past' | 'pending' | 'draft' | 'cancelled';
const PAGE_SIZE = 20;
const TICKET_PAGE_SIZE = 25;

const FILTERS: { key: PortfolioStatus; label: string }[] = [
  { key: 'all', label: 'Tất cả' },
  { key: 'upcoming', label: 'Đang mở bán' },
  { key: 'live', label: 'Đang diễn' },
  { key: 'past', label: 'Đã qua' },
  { key: 'pending', label: 'Chờ duyệt' },
  { key: 'draft', label: 'Nháp' },
  { key: 'cancelled', label: 'Đã hủy' },
];

const STATUS_BADGE: Record<Exclude<PortfolioStatus, 'all'>, { label: string; tone: BadgeTone }> = {
  // Cùng nhãn và quy tắc với danh sách Sự kiện (useOrganizerEvents.mapStatus).
  upcoming: { label: 'Đang mở bán', tone: 'success' },
  live: { label: 'Đang diễn', tone: 'info' },
  past: { label: 'Đã qua', tone: 'neutral' },
  pending: { label: 'Chờ duyệt', tone: 'warning' },
  draft: { label: 'Nháp', tone: 'neutral' },
  cancelled: { label: 'Đã hủy', tone: 'danger' },
};

function getStatus(event: OrganizerPortfolioEvent): Exclude<PortfolioStatus, 'all'> {
  if (event.status === 0) return 'draft';
  if (event.status === 1) return 'pending';
  if (event.status === 4) return 'cancelled';
  if (event.status === 3 || Date.parse(event.endAt) < Date.now()) return 'past';
  return Date.parse(event.startAt) <= Date.now() ? 'live' : 'upcoming';
}

// Luôn có năm: vi-VN bỏ năm sẽ ra "25-12", lệch với "25/12/2026" ở các trang khác.
function formatDateTime(iso: string, timeZone?: string): string {
  return formatInEventZone(iso, timeZone, {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
  });
}

function formatMoney(amount: number, currency: string): string {
  return formatMinor(amount, currency);
}

function compactMoney(amount: number, currency: string): string {
  return formatCompactAmount(fromMinor(amount, currency), currency);
}

const n = (value: number) => value.toLocaleString('vi-VN');

/** Totals shared by both screens: one pass over the events the overview returns. */
function summarize(events: OrganizerPortfolioEvent[]) {
  const tickets = events.reduce((sum, event) => sum + event.ticketsIssued, 0);
  const checkedIn = events.reduce((sum, event) => sum + event.checkedIn, 0);
  const revoked = events.reduce((sum, event) => sum + event.ticketsRevoked, 0);
  const paidOrders = events.reduce((sum, event) => sum + event.paidOrders, 0);
  const revenue = [...events.reduce((totals, event) => {
    totals.set(event.currency, (totals.get(event.currency) ?? 0) + event.netRevenueMinor);
    return totals;
  }, new Map<string, number>())];
  return { tickets, checkedIn, revoked, paidOrders, revenue, checkInRate: tickets > 0 ? Math.round((checkedIn / tickets) * 100) : 0 };
}

function CheckInBar({ checkedIn, tickets }: { checkedIn: number; tickets: number }) {
  if (tickets === 0) return <span className="oc-mono text-xs text-[var(--tbx-muted)]">—</span>;
  const pct = Math.round((checkedIn / tickets) * 100);
  return (
    <div className="min-w-0">
      <span className="oc-mono text-xs text-[var(--tbx-text-secondary)]">{n(checkedIn)} / {n(tickets)}</span>
      <div className="mt-1.5 h-1 w-full max-w-[140px] overflow-hidden rounded-full bg-[var(--tbx-surface-muted)]" role="img" aria-label={`${pct}% đã check-in`}>
        <div className="h-full rounded-full bg-[var(--tbx-accent)]" style={{ width: `${pct}%` }} />
      </div>
    </div>
  );
}

function useOrganizationReload(reload: () => void) {
  useEffect(() => {
    window.addEventListener('ticketing:organization-changed', reload);
    return () => window.removeEventListener('ticketing:organization-changed', reload);
  }, [reload]);
}

function OrganizerPortfolioOverview() {
  const navigate = useNavigate();
  const { logout } = useAuth();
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
  useOrganizationReload(useCallback(() => { latestRequest.current++; setData(null); void load(); }, [load]));

  const events = useMemo(() => data?.events ?? [], [data]);
  const statuses = useMemo(() => new Map(events.map((event) => [event.eventId, getStatus(event)] as const)), [events]);
  const counts = useMemo(() => {
    const result: Record<PortfolioStatus, number> = { all: events.length, upcoming: 0, live: 0, past: 0, pending: 0, draft: 0, cancelled: 0 };
    for (const value of statuses.values()) result[value]++;
    return result;
  }, [events, statuses]);
  const matching = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    return events.filter((event) =>
      (status === 'all' || statuses.get(event.eventId) === status) &&
      (!term || event.title.toLocaleLowerCase('vi-VN').includes(term)));
  }, [events, statuses, query, status]);
  const visible = matching.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE);
  const totals = summarize(events);
  const published = events.filter((event) => event.status === 2 || event.status === 3).length;

  return (
    <OrganizerLayout
      activeItem="overview"
      title={<span className="font-medium text-[var(--tbx-ink)]">Tổng quan</span>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => { void logout().then(() => navigate('/')); }}
    >
      <div className="mx-auto max-w-[1280px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader title="Tổng quan" description={data ? `Vé, check-in, đơn hàng và doanh thu của ${n(events.length)} sự kiện` : 'Vé, check-in, đơn hàng và doanh thu của tổ chức'} />

        {loading && !data ? <StateBlock kind="loading" title="Đang tải tổng quan…" />
          : !data ? <StateBlock kind="error" title="Không tải được tổng quan" hint={error ?? undefined} action={<OcButton size="sm" onClick={() => void load()}>Thử lại</OcButton>} />
          : events.length === 0 ? <StateBlock kind="empty" title="Chưa có sự kiện nào trong tổ chức này" hint="Tạo sự kiện đầu tiên để theo dõi vé, check-in và doanh thu tại đây." />
          : (
            <>
              <section aria-label="Chỉ số tổ chức" className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
                <MetricTile label="Sự kiện" value={n(events.length)} hint={`${n(published)} đã phát hành`} />
                <MetricTile label="Vé hiệu lực" value={n(totals.tickets)} hint={`${n(totals.revoked)} vé đã thu hồi`} />
                <MetricTile label="Đã check-in" value={n(totals.checkedIn)} hint={`${totals.checkInRate}% vé hiệu lực`} progress={totals.checkInRate} />
                <MetricTile
                  label="Doanh thu sau hoàn"
                  // Bỏ các loại tiền bằng 0 (sự kiện chưa bán) để ô không hiện "0 ₫" cạnh số thật; hết thì hiện 0 của loại đầu.
                  value={totals.revenue.length === 0 ? '—' : (totals.revenue.some(([, amount]) => amount !== 0) ? totals.revenue.filter(([, amount]) => amount !== 0) : totals.revenue.slice(0, 1)).map(([currency, amount]) => (
                    <span key={currency} className="block truncate" title={formatMoney(amount, currency)}>{compactMoney(amount, currency)}</span>
                  ))}
                  hint={`${n(totals.paidOrders)} đơn · sau hoàn, chưa trừ phí`}
                />
              </section>

              <section className="oc-panel overflow-hidden" aria-labelledby="portfolio-events-title">
                <div className="space-y-3 px-4 pt-4 sm:px-5">
                  <div className="flex flex-wrap items-center justify-between gap-3">
                    <h2 id="portfolio-events-title" className="text-base font-medium text-[var(--tbx-ink)]">Theo sự kiện</h2>
                    <SearchField label="Tìm sự kiện" placeholder="Tìm sự kiện" value={query} onChange={(event) => { setQuery(event.target.value); setPage(1); }} className="w-full sm:w-72" />
                  </div>
                  <UnderlineTabs
                    label="Lọc theo trạng thái sự kiện"
                    active={status}
                    items={FILTERS.map((filter) => ({ key: filter.key, label: filter.label, count: counts[filter.key], onSelect: () => { setStatus(filter.key); setPage(1); } }))}
                  />
                </div>

                {matching.length === 0 ? (
                  <StateBlock kind="empty" title="Không có sự kiện khớp với bộ lọc" hint="Thử trạng thái khác hoặc xóa từ khóa tìm kiếm." />
                ) : (
                  <div className="overflow-x-auto" role="region" aria-label="Bảng tổng hợp sự kiện" tabIndex={0}>
                    <table className="oc-table min-w-[880px]">
                      <caption className="sr-only">Chỉ số theo từng sự kiện thuộc tổ chức</caption>
                      <thead>
                        <tr>
                          <th scope="col">Sự kiện</th>
                          <th scope="col">Trạng thái</th>
                          <th scope="col" className="num">Vé</th>
                          <th scope="col">Check-in</th>
                          <th scope="col" className="num">Đơn</th>
                          <th scope="col" className="num">Doanh thu sau hoàn</th>
                        </tr>
                      </thead>
                      <tbody>
                        {visible.map((event) => {
                          const badge = STATUS_BADGE[getStatus(event)];
                          return (
                            <tr key={event.eventId}>
                              <th scope="row" className="font-normal">
                                <Link to={`/my-events/${event.eventId}`} className="font-medium text-[var(--tbx-ink)] hover:underline">{event.title}</Link>
                                <span className="oc-mono mt-0.5 block text-xs text-[var(--tbx-muted)]">{formatDateTime(event.startAt, event.timeZone)} {zoneLabel(event.timeZone, event.startAt)} · {n(event.showCount)} suất</span>
                              </th>
                              <td><StatusBadge tone={badge.tone}>{badge.label}</StatusBadge></td>
                              <td className="num">{n(event.ticketsIssued)}</td>
                              <td><CheckInBar checkedIn={event.checkedIn} tickets={event.ticketsIssued} /></td>
                              <td className="num">{n(event.paidOrders)}</td>
                              <td className="num whitespace-nowrap">{formatMoney(event.netRevenueMinor, event.currency)}</td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
                {matching.length > 0 && (
                  <div className="border-t border-[var(--tbx-border)] px-4 pb-4 sm:px-5">
                    <WorkspacePagination page={page} totalPages={Math.ceil(matching.length / PAGE_SIZE)} totalCount={matching.length} pageSize={PAGE_SIZE} unit="sự kiện" onChange={setPage} />
                  </div>
                )}
              </section>
              <p className="text-xs text-[var(--tbx-muted)]">Doanh thu sau hoàn = đơn đã thanh toán trừ khoản hoàn đã xác nhận, chưa trừ phí nền tảng hoặc phí cổng thanh toán. Mỗi tiền tệ tính riêng.</p>
            </>
          )}
        {data && loading && <p className="text-xs text-[var(--tbx-muted)]" role="status">Đang cập nhật…</p>}
        {data && error && <p className="text-xs text-[var(--tbx-warning)]" role="alert">{error}{' '}<button type="button" onClick={() => void load()} className="underline">Thử lại</button></p>}
      </div>
    </OrganizerLayout>
  );
}

export default function OrganizerPortfolioOverviewPage() {
  return <OrganizerPortfolioOverview />;
}

/**
 * Ngăn chi tiết vé ở tầng tổ chức: xem tại chỗ, không đổi ngữ cảnh. Thao tác trên vé (thu hồi,
 * check-in) nằm trong sự kiện, nên muốn sang đó phải bấm nút ghi rõ "Mở trong sự kiện".
 */
function TicketDrawer({ ticket, timeZone, onClose }: { ticket: OrganizerPortfolioAttendee; timeZone?: string; onClose: () => void }) {
  const closeRef = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    closeRef.current?.focus();
    const onKeyDown = (event: KeyboardEvent) => { if (event.key === 'Escape') onClose(); };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [onClose]);
  const code = ticket.ticketId.slice(0, 8).toUpperCase();
  const rows: [string, string][] = [
    ['Người nhận', ticket.buyerEmail || 'Không có email'],
    ['Sự kiện', ticket.eventTitle],
    ['Suất', `${formatDateTime(ticket.showStartAt, timeZone)} ${zoneLabel(timeZone, ticket.showStartAt)}`],
    ['Ghế', ticket.seatLabel || '—'],
    ['Đơn hàng', ticket.orderId ? `#${ticket.orderId.slice(0, 8)}` : '—'],
    ['Phát hành', formatDateTime(ticket.issuedAt, timeZone)],
    ['Check-in', ticket.checkedIn ? 'Đã vào cổng' : 'Chưa vào cổng'],
  ];
  return (
    <div className="fixed inset-0 z-50">
      <button type="button" aria-label="Đóng chi tiết vé" tabIndex={-1} onClick={onClose} className="absolute inset-0 bg-black/60" />
      <aside role="dialog" aria-modal="true" aria-labelledby="ticket-drawer-title" className="absolute inset-y-0 right-0 flex w-full max-w-[420px] flex-col border-l border-[var(--tbx-border)] bg-[var(--tbx-surface)]">
        <header className="flex items-start gap-3 border-b border-[var(--tbx-border)] p-5">
          <div className="min-w-0 flex-1">
            <p className="text-xs text-[var(--tbx-muted)]">Vé</p>
            <h2 id="ticket-drawer-title" className="oc-mono text-lg font-bold text-[var(--tbx-ink)]" title={ticket.ticketId}>{code}</h2>
          </div>
          <button ref={closeRef} type="button" aria-label="Đóng" onClick={onClose} className="grid h-8 w-8 place-items-center rounded-lg border border-[var(--tbx-border)] text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface-elevated)]">
            <X className="h-4 w-4" aria-hidden="true" />
          </button>
        </header>
        <div className="min-h-0 flex-1 space-y-5 overflow-y-auto p-5">
          <StatusBadge tone={ticket.status === 0 ? 'success' : 'neutral'}>{ticket.status === 0 ? 'Còn hiệu lực' : 'Đã thu hồi'}</StatusBadge>
          <dl className="space-y-3 text-[13px]">
            {rows.map(([label, value]) => (
              <div key={label} className="flex gap-4">
                <dt className="w-[110px] shrink-0 text-[var(--tbx-muted)]">{label}</dt>
                <dd className="oc-mono min-w-0 flex-1 break-words text-[var(--tbx-ink)]">{value}</dd>
              </div>
            ))}
          </dl>
          <p className="flex gap-2.5 rounded-xl bg-[var(--tbx-info-subtle)] p-3.5 text-[13px] leading-relaxed text-[var(--tbx-text-secondary)]">
            <Info className="mt-0.5 h-4 w-4 shrink-0 text-[var(--tbx-info)]" aria-hidden="true" />
            Thu hồi vé, check-in thủ công và gửi lại email vé nằm trong trang của sự kiện này.
          </p>
        </div>
        <footer className="space-y-2.5 border-t border-[var(--tbx-border)] p-5">
          <Link to={`/my-events/${encodeURIComponent(ticket.eventId)}/attendees?q=${encodeURIComponent(ticket.ticketId)}`} className="flex h-10 w-full items-center justify-center gap-2 rounded-[10px] bg-[var(--tbx-accent)] text-sm font-semibold text-[var(--tbx-on-accent)] hover:brightness-110">
            Mở trong sự kiện · Khách tham dự
            <ArrowRight className="h-4 w-4" aria-hidden="true" />
          </Link>
          <p className="text-center text-xs text-[var(--tbx-muted)]">Bạn sẽ chuyển sang menu của sự kiện; quay lại bằng “← Tất cả sự kiện”.</p>
        </footer>
      </aside>
    </div>
  );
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
  const eventZones = new Map((data?.events ?? []).map((event) => [event.eventId, event.timeZone]));
  const [overview, setOverview] = useState<OrganizerPortfolioOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const latestRequest = useRef(0);
  const { logout } = useAuth();

  const load = useCallback(async (signal?: AbortSignal) => {
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    try {
      const result = await organizerApi.getPortfolioAttendees({
        eventId: eventId || undefined,
        status: (status || undefined) as 'issued' | 'revoked' | undefined,
        q: q || undefined,
        page,
        pageSize: TICKET_PAGE_SIZE,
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

  const loadOverview = useCallback(() => {
    // Metrics are optional: members without report access still get the ticket list.
    organizerApi.getPortfolioOverview().then(setOverview, () => setOverview(null));
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);
  useEffect(() => { loadOverview(); }, [loadOverview]);
  useEffect(() => { setSearch(q); }, [q]);
  useOrganizationReload(useCallback(() => { latestRequest.current++; setData(null); void load(); loadOverview(); }, [load, loadOverview]));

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
  const totalPages = Math.max(1, Math.ceil((tickets?.totalCount ?? 0) / TICKET_PAGE_SIZE));
  const [selected, setSelected] = useState<OrganizerPortfolioAttendee | null>(null);
  const closeDrawer = useCallback(() => setSelected(null), []);
  const scoped = overview ? summarize(overview.events.filter((event) => !eventId || event.eventId === eventId)) : null;

  return (
    <OrganizerLayout
      activeItem="tickets"
      title={<span className="font-medium text-[var(--tbx-ink)]">Tra cứu vé</span>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => { void logout().then(() => navigate('/')); }}
    >
      <div className="mx-auto max-w-[1280px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader title="Tra cứu vé" description="Tìm một vé trên mọi sự kiện theo mã vé hoặc ghế khi khách hỏi. Chỉ để xem; thu hồi và check-in làm trong từng sự kiện." />

        {scoped && (
          <section aria-label="Chỉ số vé" className="grid grid-cols-1 gap-4 sm:grid-cols-3">
            <MetricTile label="Vé hiệu lực" value={n(scoped.tickets)} hint={eventId ? 'của sự kiện đã chọn' : `trên ${n(overview?.events.length ?? 0)} sự kiện`} />
            <MetricTile label="Đã check-in" value={n(scoped.checkedIn)} hint={`${scoped.checkInRate}% vé hiệu lực`} progress={scoped.checkInRate} />
            <MetricTile label="Đã thu hồi" value={n(scoped.revoked)} hint="do hoàn tiền hoặc hủy đơn" />
          </section>
        )}

        <section className="oc-panel overflow-hidden" aria-label="Danh sách vé toàn tổ chức">
          <form
            className="flex flex-wrap items-center gap-2 p-4"
            onSubmit={(formEvent: FormEvent) => { formEvent.preventDefault(); changeFilters({ q: search.trim() }); }}
          >
            <PrefixSelect prefix="Sự kiện" value={eventId} onChange={(event) => changeFilters({ eventId: event.target.value })} className="w-full sm:w-auto sm:min-w-[260px]">
              <option value="">Tất cả sự kiện</option>
              {(data?.events ?? []).map((event) => <option key={event.eventId} value={event.eventId}>{event.title}</option>)}
            </PrefixSelect>
            <PrefixSelect prefix="Trạng thái" value={status} onChange={(event) => changeFilters({ status: event.target.value })}>
              <option value="">Tất cả</option>
              <option value="issued">Còn hiệu lực</option>
              <option value="revoked">Đã thu hồi</option>
            </PrefixSelect>
            <SearchField
              label="Tìm mã vé đầy đủ hoặc ghế"
              placeholder="Mã vé đầy đủ hoặc ghế"
              value={search}
              maxLength={100}
              onChange={(event) => setSearch(event.target.value)}
              className="w-full sm:ml-auto sm:w-72"
            />
          </form>

          {error && <p role="alert" className="mx-4 mb-4 rounded-lg border border-[var(--tbx-border)] p-3 text-sm text-[var(--tbx-danger)]">{error}{' '}<button type="button" onClick={() => void load()} className="underline">Thử lại</button></p>}
          {loading && !data ? <StateBlock kind="loading" title="Đang tải danh sách vé…" />
            : tickets && (tickets.items.length === 0
              ? <StateBlock kind="empty" title={tickets.totalCount ? 'Trang này không có vé' : 'Không có vé phù hợp với bộ lọc'} hint={tickets.totalCount ? 'Quay lại trang trước.' : 'Thử sự kiện hoặc trạng thái khác.'} />
              : (
                <div className="overflow-x-auto" role="region" aria-label="Bảng vé, cuộn ngang để xem thêm" tabIndex={0}>
                  <table className="oc-table min-w-[1000px]" aria-busy={loading}>
                    <thead><tr>
                      <th scope="col">Mã vé</th>
                      <th scope="col">Người nhận</th>
                      <th scope="col">Sự kiện</th>
                      <th scope="col">Ghế</th>
                      <th scope="col">Phát hành</th>
                      <th scope="col">Trạng thái</th>
                      <th scope="col">Check-in</th>
                    </tr></thead>
                    <tbody>{tickets.items.map((ticket) => (
                      <tr key={ticket.ticketId} onClick={() => setSelected(ticket)} aria-selected={selected?.ticketId === ticket.ticketId} className="cursor-pointer">
                        <td className="oc-mono text-xs" title={ticket.ticketId}>
                          <button type="button" onClick={(clickEvent) => { clickEvent.stopPropagation(); setSelected(ticket); }} aria-label={`Xem vé ${ticket.ticketId.slice(0, 8).toUpperCase()}`} className="font-medium text-[var(--tbx-ink)] hover:underline">
                            {ticket.ticketId.slice(0, 8).toUpperCase()}
                          </button>
                        </td>
                        <td className="text-[var(--tbx-text-secondary)]">{ticket.buyerEmail || 'Không có email'}</td>
                        <th scope="row" className="font-normal">
                          <span className="font-medium text-[var(--tbx-ink)]">{ticket.eventTitle}</span>
                          <span className="oc-mono mt-0.5 block text-xs text-[var(--tbx-muted)]">{formatDateTime(ticket.showStartAt, eventZones.get(ticket.eventId))} {zoneLabel(eventZones.get(ticket.eventId), ticket.showStartAt)}</span>
                        </th>
                        <td className="oc-mono text-xs">{ticket.seatLabel || '—'}</td>
                        <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-muted)]">{formatDateTime(ticket.issuedAt, eventZones.get(ticket.eventId))}</td>
                        <td><StatusBadge tone={ticket.status === 0 ? 'success' : 'neutral'}>{ticket.status === 0 ? 'Còn hiệu lực' : 'Đã thu hồi'}</StatusBadge></td>
                        <td>{ticket.checkedIn
                          ? <span className="inline-flex items-center gap-1.5 text-[var(--tbx-ink)]"><CheckCircle2 className="h-3.5 w-3.5 text-[var(--tbx-accent)]" aria-hidden="true" />Đã vào</span>
                          : <span className="text-[var(--tbx-muted)]">Chưa</span>}</td>
                      </tr>
                    ))}</tbody>
                  </table>
                </div>
              ))}
          {tickets && tickets.totalCount > 0 && (
            <div className="border-t border-[var(--tbx-border)] px-4 pb-4">
              <WorkspacePagination page={page} totalPages={totalPages} totalCount={tickets.totalCount} pageSize={TICKET_PAGE_SIZE} unit="vé" onChange={(next) => changeFilters({ page: String(next) })} />
            </div>
          )}
        </section>
      </div>
      {selected && <TicketDrawer ticket={selected} timeZone={eventZones.get(selected.eventId)} onClose={closeDrawer} />}
    </OrganizerLayout>
  );
}
