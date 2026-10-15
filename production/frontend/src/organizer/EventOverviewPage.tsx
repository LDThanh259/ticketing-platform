import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import {
  CalendarDays,
  CheckCircle2,
  CircleHelp,
  Clock3,
  ExternalLink,
  MapPin,
  Pencil,
  RefreshCw,
  Receipt,
  Share2,
  Ticket,
  TrendingUp,
} from 'lucide-react';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerEventOverview } from '../shared/organizerApi';
import { catalogApi } from '../shared/catalogApi';
import type { CatalogEventDto, VenueDto } from '../shared/catalogApi';
import { formatMinor } from '../shared/money';
import { useOrganizerLocale } from './OrganizerLocaleContext';
import { resolveCheckInContext, resolveEventLifecycle } from './eventOverviewUtils';

type ClockMode = 'local' | 'utc';

function formatDateTime(iso: string, locale: 'vi' | 'en', mode: ClockMode): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat(locale === 'en' ? 'en-US' : 'vi-VN', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    timeZone: mode === 'utc' ? 'UTC' : undefined,
  }).format(date);
}

function formatOverviewMoney(amountMinor: number, currency: string, locale: 'vi' | 'en'): string {
  return formatMinor(
    amountMinor,
    currency,
    currency === 'VND' || locale === 'vi' ? 'vi-VN' : 'en-US'
  );
}

function formatTicketPrice(amount: number, currency: string, locale: 'vi' | 'en'): string {
  return new Intl.NumberFormat(locale === 'en' ? 'en-US' : 'vi-VN', {
    style: 'currency',
    currency,
  }).format(amount);
}

function formatCount(value: number, locale: 'vi' | 'en'): string {
  return value.toLocaleString(locale === 'en' ? 'en-US' : 'vi-VN');
}

function errorMessage(error: unknown, locale: 'vi' | 'en'): string {
  return error instanceof Error
    ? error.message
    : locale === 'en'
      ? 'Could not load the event overview.'
      : 'Không thể tải tổng quan sự kiện.';
}

const copy = {
  vi: {
    overview: 'Tổng quan sự kiện',
    refresh: 'Làm mới',
    refreshing: 'Đang làm mới…',
    updated: 'Cập nhật lúc',
    localTime: 'Giờ thiết bị',
    utc: 'UTC',
    publicPage: 'Xem trang công khai',
    share: 'Chia sẻ',
    copied: 'Đã sao chép liên kết sự kiện.',
    shareError: 'Không thể sao chép liên kết. Hãy thử lại.',
    edit: 'Chỉnh sửa',
    startsIn: (days: number) => `Còn ${days} ngày`,
    started: 'Đã bắt đầu',
    shows: (count: number) => `${count} suất diễn`,
    noVenue: 'Chưa có địa điểm',
    online: 'Sự kiện trực tuyến',
    needsAttention: 'Cần xử lý',
    draftAttention: 'Sự kiện đang ở trạng thái nháp.',
    finishSetup: 'Hoàn thiện sự kiện',
    tickets: 'Vé đã phát hành',
    capacity: (value: number) => `Sức chứa ${value}`,
    capacityMissing: 'Chưa có dữ liệu sức chứa',
    gross: 'Doanh thu gộp',
    paidGross: 'Tổng đơn đã thanh toán',
    net: 'Sau khi trừ hoàn',
    netHint: 'Chưa trừ phí nền tảng, cổng thanh toán hoặc thuế.',
    paidOrders: 'Đơn đã thanh toán',
    paidOrdersHint: 'Đơn đã được xác nhận thanh toán.',
    checkIn: 'Check-in',
    checkInUpcoming: 'Chưa mở check-in',
    checkInUpcomingHint: 'Tỷ lệ sẽ hiển thị khi suất diễn bắt đầu.',
    checkInLive: 'Đang diễn ra',
    checkInEnded: 'Đã kết thúc',
    noIssuedTickets: 'Chưa có vé phát hành',
    status: {
      draft: 'Nháp',
      pending: 'Chờ duyệt',
      onSale: 'Đang mở bán',
      soldOut: 'Hết vé',
      published: 'Đã xuất bản',
      completed: 'Đã kết thúc',
      cancelled: 'Đã hủy',
    },
    oneShow: 'Suất diễn',
    eventDate: 'Thời gian sự kiện',
    byShow: 'Theo suất diễn',
    byShowHint: 'Tổng vé, check-in và doanh thu theo từng suất.',
    showDate: 'Suất diễn',
    issued: 'Vé phát hành',
    revoked: 'Hủy/Hoàn',
    orders: 'Đơn đã trả',
    showRevenue: 'Doanh thu sau hoàn',
    ticketTypes: 'Hạng vé',
    ticketTypesHint: 'Sức chứa từ cấu hình vé; doanh thu là tổng trước khi trừ hoàn.',
    ticketType: 'Hạng vé',
    price: 'Giá vé',
    capacityLabel: 'Sức chứa',
    ticketGross: 'Doanh thu gộp',
    noTicketTypes: 'Chưa có hạng vé nào được cấu hình.',
    checkInRate: (rate: number) => `${rate}% vé đã phát hành đã check-in`,
    issuedCount: (value: number) => `${value} vé đã phát hành`,
    definitions:
      'Doanh thu gộp gồm đơn đã thanh toán. Số sau hoàn trừ khoản hoàn đã xác nhận; chưa bao gồm phí và thuế. Vé phát hành không tính vé đang giữ chỗ.',
    emptyTitle: 'Chưa có dữ liệu tổng quan cho sự kiện này.',
    retry: 'Thử lại',
    timeZoneLabel: 'Múi giờ',
  },
  en: {
    overview: 'Event overview',
    refresh: 'Refresh',
    refreshing: 'Refreshing…',
    updated: 'Updated at',
    localTime: 'Device time',
    utc: 'UTC',
    publicPage: 'View public page',
    share: 'Share',
    copied: 'Event link copied.',
    shareError: 'Could not copy the link. Please try again.',
    edit: 'Edit event',
    startsIn: (days: number) => `${days} days to go`,
    started: 'Started',
    shows: (count: number) => `${count} shows`,
    noVenue: 'No venue set',
    online: 'Online event',
    needsAttention: 'Needs attention',
    draftAttention: 'This event is still a draft.',
    finishSetup: 'Complete event setup',
    tickets: 'Tickets issued',
    capacity: (value: number) => `Capacity ${value}`,
    capacityMissing: 'Capacity not available',
    gross: 'Gross revenue',
    paidGross: 'Paid orders total',
    net: 'After refunds',
    netHint: 'Platform fees, payment fees, and tax are not deducted.',
    paidOrders: 'Paid orders',
    paidOrdersHint: 'Orders with confirmed payment.',
    checkIn: 'Check-in',
    checkInUpcoming: 'Check-in has not started',
    checkInUpcomingHint: 'The rate will appear when a show begins.',
    checkInLive: 'In progress',
    checkInEnded: 'Ended',
    noIssuedTickets: 'No tickets issued yet',
    status: {
      draft: 'Draft',
      pending: 'Pending review',
      onSale: 'On sale',
      soldOut: 'Sold out',
      published: 'Published',
      completed: 'Ended',
      cancelled: 'Cancelled',
    },
    oneShow: 'Show',
    eventDate: 'Event time',
    byShow: 'By show',
    byShowHint: 'Tickets, check-ins, and revenue for each show.',
    showDate: 'Show',
    issued: 'Tickets issued',
    revoked: 'Cancelled/refunded',
    orders: 'Paid orders',
    showRevenue: 'Revenue after refunds',
    ticketTypes: 'Ticket types',
    ticketTypesHint: 'Capacity comes from ticket setup; revenue is before refunds.',
    ticketType: 'Ticket type',
    price: 'Price',
    capacityLabel: 'Capacity',
    ticketGross: 'Gross revenue',
    noTicketTypes: 'No ticket types have been configured.',
    checkInRate: (rate: number) => `${rate}% of issued tickets checked in`,
    issuedCount: (value: number) => `${value} tickets issued`,
    definitions:
      'Gross revenue includes paid orders. The after-refund amount subtracts confirmed refunds; fees and taxes are not included. Issued tickets exclude tickets on hold.',
    emptyTitle: 'No overview data is available for this event.',
    retry: 'Try again',
    timeZoneLabel: 'Time zone',
  },
} as const;

function KpiCard({
  icon: Icon,
  label,
  value,
  hint,
  progress,
  help,
}: {
  icon: typeof Ticket;
  label: string;
  value: string;
  hint: string;
  progress?: number;
  help?: string;
}) {
  return (
    <article className="min-w-0 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
      <div className="flex items-center justify-between gap-3 text-[#cbd5e1]">
        <h3 className="truncate text-xs font-semibold sm:text-sm">{label}</h3>
        <Icon className="h-4 w-4 shrink-0 text-[#86efac]" aria-hidden="true" />
      </div>
      <p className="mt-3 truncate text-2xl font-black text-white tabular-nums sm:text-[28px]">
        {value}
      </p>
      <div className="mt-1 flex min-h-8 items-start gap-1.5 text-xs leading-relaxed text-[#cbd5e1]">
        <span className="min-w-0">{hint}</span>
        {help && (
          <span className="group relative inline-flex shrink-0" tabIndex={0}>
            <CircleHelp className="h-3.5 w-3.5 text-[#cbd5e1]" aria-label={help} />
            <span
              role="tooltip"
              className="pointer-events-none absolute bottom-full right-0 z-20 mb-2 hidden w-56 rounded-md border border-[#374151] bg-[#111419] p-2 text-xs font-normal text-white shadow-xl group-hover:block group-focus:block"
            >
              {help}
            </span>
          </span>
        )}
      </div>
      {progress !== undefined && (
        <div
          className="mt-3 h-2 overflow-hidden rounded-full bg-[#111419]"
          role="progressbar"
          aria-label={label}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(progress)}
        >
          <div
            className="h-full rounded-full bg-[#22c55e]"
            style={{ width: `${Math.min(Math.max(progress, 0), 100)}%` }}
          />
        </div>
      )}
    </article>
  );
}

export default function EventOverviewPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const { locale } = useOrganizerLocale();
  const t = copy[locale];
  const [data, setData] = useState<OrganizerEventOverview | null>(null);
  const [catalogEvent, setCatalogEvent] = useState<CatalogEventDto | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [clockMode, setClockMode] = useState<ClockMode>('local');
  const [updatedAt, setUpdatedAt] = useState<Date | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const requestId = useRef(0);
  const controllerRef = useRef<AbortController | null>(null);
  const localeRef = useRef(locale);
  localeRef.current = locale;

  const load = useCallback(async () => {
    if (!eventId) return;
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    const currentRequest = ++requestId.current;
    setLoading(true);
    setError(null);
    setNotice(null);
    try {
      const [overviewResult, eventResult] = await Promise.allSettled([
        organizerApi.getEventOverview(eventId, { signal: controller.signal }),
        catalogApi.getMyEvent(eventId, controller.signal),
      ]);
      if (currentRequest !== requestId.current || controller.signal.aborted) return;
      if (overviewResult.status === 'rejected') throw overviewResult.reason;
      setData(overviewResult.value);

      if (eventResult.status === 'fulfilled') {
        setCatalogEvent(eventResult.value);
        if (eventResult.value.venueId) {
          try {
            const nextVenue = await catalogApi.getVenue(
              eventResult.value.venueId,
              controller.signal
            );
            if (currentRequest === requestId.current && !controller.signal.aborted)
              setVenue(nextVenue);
          } catch {
            if (currentRequest === requestId.current) setVenue(null);
          }
        } else {
          setVenue(null);
        }
      } else {
        setCatalogEvent(null);
        setVenue(null);
      }
      if (currentRequest === requestId.current) setUpdatedAt(new Date());
    } catch (err) {
      if (currentRequest === requestId.current && !controller.signal.aborted)
        setError(errorMessage(err, localeRef.current));
    } finally {
      if (currentRequest === requestId.current && !controller.signal.aborted) setLoading(false);
    }
  }, [eventId]);

  useEffect(() => {
    setData(null);
    setCatalogEvent(null);
    setVenue(null);
    void load();
    return () => controllerRef.current?.abort();
  }, [load]);

  const currency = data?.currency ?? 'VND';
  const shows = useMemo(
    () =>
      [...(catalogEvent?.shows ?? [])].sort(
        (a, b) => Date.parse(a.startAt) - Date.parse(b.startAt)
      ),
    [catalogEvent]
  );
  const ticketTypes = useMemo(() => shows.flatMap((show) => show.ticketTypes), [shows]);
  const totalCapacity = ticketTypes.reduce((total, type) => total + type.capacity, 0);
  const showDates = new Map(data?.byShow.map((show) => [show.showId, show.startAt]) ?? []);
  const lifecycle = data
    ? resolveEventLifecycle(
        data.event.status,
        data.event.endAt,
        ticketTypes.map((type) => type.status)
      )
    : 'published';
  const startDate = data ? new Date(data.event.startAt) : null;
  const timeZone = clockMode === 'utc' ? 'UTC' : Intl.DateTimeFormat().resolvedOptions().timeZone;
  const timeZoneLabel = clockMode === 'utc' ? t.utc : `${t.localTime} · ${timeZone}`;
  const venueLabel = venue
    ? [venue.name, venue.addressDetail, venue.ward, venue.district, venue.province]
        .filter(Boolean)
        .join(', ')
    : t.noVenue;
  const checkInContext = data
    ? resolveCheckInContext(data.event.startAt, data.event.endAt)
    : 'upcoming';
  const issuedProgress =
    totalCapacity > 0 && data ? (data.ticketsIssued / totalCapacity) * 100 : undefined;
  const showCount = data?.event.showCount ?? shows.length;
  const countdownDays =
    startDate && startDate.getTime() > Date.now()
      ? Math.ceil((startDate.getTime() - Date.now()) / 86_400_000)
      : undefined;
  const statusLabel = t.status[lifecycle];
  const isPublic = data?.event.status === 2 || data?.event.status === 3;
  const statusTone =
    lifecycle === 'cancelled'
      ? 'border-red-400/40 bg-red-400/10 text-red-200'
      : lifecycle === 'draft' || lifecycle === 'pending'
        ? 'border-amber-300/40 bg-amber-300/10 text-amber-100'
        : lifecycle === 'onSale'
          ? 'border-[#22c55e]/40 bg-[#22c55e]/10 text-[#bbf7d0]'
          : 'border-[#374151] bg-[#111419] text-[#e5e7eb]';

  const shareEvent = async () => {
    const url = new URL(`/event/${encodeURIComponent(eventId)}`, window.location.origin);
    url.searchParams.set('utm_source', 'organizer_center');
    try {
      await navigator.clipboard.writeText(url.toString());
      setNotice(t.copied);
    } catch {
      setNotice(t.shareError);
    }
  };

  const title = data?.event.title ?? (locale === 'en' ? 'Loading event…' : 'Đang tải sự kiện…');
  const startLabel = data ? formatDateTime(data.event.startAt, locale, clockMode) : '—';
  const endLabel = data ? formatDateTime(data.event.endAt, locale, clockMode) : '—';

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="overview"
      title={title}
      subtitle={
        data
          ? `${startLabel} · ${showCount} ${locale === 'en' ? 'shows' : 'suất'} · ${timeZoneLabel}`
          : undefined
      }
      onLogout={() => {
        window.location.href = '/';
      }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading && !data}
        error={data ? null : error}
        isEmpty={!data}
        emptyTitle={t.emptyTitle}
        onRetry={load}
      >
        {data && (
          <div className="space-y-5">
            <header className="flex flex-col gap-4 border-b border-[#1f2937] pb-5 xl:flex-row xl:items-end xl:justify-between">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2.5">
                  <h2 className="text-xl font-black text-white sm:text-2xl">{t.overview}</h2>
                  <span
                    className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs font-bold ${statusTone}`}
                  >
                    <span aria-hidden="true">
                      {lifecycle === 'onSale' ? '●' : lifecycle === 'cancelled' ? '×' : '•'}
                    </span>
                    {statusLabel}
                  </span>
                </div>
                <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm text-[#d1d5db]">
                  <span className="inline-flex items-center gap-1.5">
                    <CalendarDays className="h-4 w-4 text-[#86efac]" aria-hidden="true" />
                    {t.eventDate}: {startLabel} – {endLabel}
                  </span>
                  <span className="inline-flex items-center gap-1.5">
                    <MapPin className="h-4 w-4 shrink-0 text-[#86efac]" aria-hidden="true" />
                    {catalogEvent?.mode === 1 ? t.online : venueLabel}
                  </span>
                  <span>{showCount === 1 ? t.oneShow : t.shows(showCount)}</span>
                  {countdownDays !== undefined && (
                    <span className="rounded-full bg-[#1c212b] px-2.5 py-1 text-xs font-semibold text-[#e5e7eb]">
                      {t.startsIn(countdownDays)}
                    </span>
                  )}
                  {lifecycle === 'completed' && (
                    <span className="rounded-full bg-[#1c212b] px-2.5 py-1 text-xs font-semibold text-[#e5e7eb]">
                      {t.started}
                    </span>
                  )}
                </div>
              </div>

              <div className="flex flex-wrap items-center gap-2">
                <div
                  role="group"
                  aria-label={t.timeZoneLabel}
                  className="inline-flex rounded-lg border border-[#374151] bg-[#111419] p-1"
                >
                  <button
                    type="button"
                    aria-pressed={clockMode === 'local'}
                    onClick={() => setClockMode('local')}
                    className={`min-h-9 rounded-md px-2.5 text-xs font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e] ${clockMode === 'local' ? 'bg-[#303846] text-white' : 'text-[#cbd5e1] hover:text-white'}`}
                  >
                    {t.localTime}
                  </button>
                  <button
                    type="button"
                    aria-pressed={clockMode === 'utc'}
                    onClick={() => setClockMode('utc')}
                    className={`min-h-9 rounded-md px-2.5 text-xs font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e] ${clockMode === 'utc' ? 'bg-[#303846] text-white' : 'text-[#cbd5e1] hover:text-white'}`}
                  >
                    {t.utc}
                  </button>
                </div>
                {isPublic && (
                  <>
                    <a
                      href={`/event/${encodeURIComponent(eventId)}`}
                      className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg border border-[#374151] px-3 text-xs font-bold text-white transition hover:border-[#22c55e] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                    >
                      {t.publicPage}
                      <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
                    </a>
                    <button
                      type="button"
                      onClick={() => void shareEvent()}
                      className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg border border-[#374151] px-3 text-xs font-bold text-white transition hover:border-[#22c55e] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
                    >
                      <Share2 className="h-3.5 w-3.5" aria-hidden="true" />
                      {t.share}
                    </button>
                  </>
                )}
                <button
                  type="button"
                  onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)}
                  className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg bg-[#22c55e] px-3.5 text-xs font-bold text-black transition hover:brightness-110 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#86efac]"
                >
                  <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
                  {t.edit}
                </button>
              </div>
            </header>

            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex min-h-6 items-center gap-2 text-xs text-[#cbd5e1]">
                <Clock3 className="h-3.5 w-3.5" aria-hidden="true" />
                {updatedAt && (
                  <span>
                    {t.updated}{' '}
                    {updatedAt.toLocaleTimeString(locale === 'en' ? 'en-US' : 'vi-VN', {
                      hour: '2-digit',
                      minute: '2-digit',
                    })}
                  </span>
                )}
                {notice && (
                  <span role="status" className="text-[#86efac]">
                    {notice}
                  </span>
                )}
              </div>
              <button
                type="button"
                onClick={() => void load()}
                disabled={loading}
                className="inline-flex min-h-10 items-center gap-2 rounded-lg border border-[#374151] px-3 text-xs font-bold text-white transition hover:border-[#22c55e] disabled:cursor-wait disabled:opacity-60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
              >
                <RefreshCw
                  className={`h-3.5 w-3.5 ${loading ? 'animate-spin' : ''}`}
                  aria-hidden="true"
                />
                {loading ? t.refreshing : t.refresh}
              </button>
            </div>

            {lifecycle === 'draft' && (
              <section
                aria-label={t.needsAttention}
                className="flex flex-col gap-3 rounded-xl border border-amber-300/30 bg-amber-300/[0.06] p-4 sm:flex-row sm:items-center sm:justify-between"
              >
                <div>
                  <h3 className="text-sm font-bold text-amber-100">{t.needsAttention}</h3>
                  <p className="mt-1 text-sm text-[#e5e7eb]">{t.draftAttention}</p>
                </div>
                <button
                  type="button"
                  onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)}
                  className="min-h-10 rounded-lg border border-amber-200/30 px-3 text-xs font-bold text-amber-50 hover:bg-amber-200/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-200"
                >
                  {t.finishSetup}
                </button>
              </section>
            )}

            <section
              aria-label={t.overview}
              className="grid grid-cols-1 gap-3 sm:grid-cols-2 2xl:grid-cols-5"
            >
              <KpiCard
                icon={Ticket}
                label={t.tickets}
                value={
                  totalCapacity > 0
                    ? `${formatCount(data.ticketsIssued, locale)} / ${formatCount(totalCapacity, locale)}`
                    : formatCount(data.ticketsIssued, locale)
                }
                hint={
                  totalCapacity > 0
                    ? t.capacity(totalCapacity)
                    : catalogEvent
                      ? t.capacityMissing
                      : t.issuedCount(data.ticketsIssued)
                }
                progress={issuedProgress}
              />
              <KpiCard
                icon={TrendingUp}
                label={t.gross}
                value={formatOverviewMoney(data.grossRevenueMinor, currency, locale)}
                hint={t.paidGross}
              />
              <KpiCard
                icon={Receipt}
                label={t.net}
                value={formatOverviewMoney(data.netRevenueMinor, currency, locale)}
                hint={t.netHint}
                help={
                  locale === 'en'
                    ? 'Gross revenue minus refunds confirmed by the payment provider. Fees and taxes are not included.'
                    : 'Doanh thu gộp trừ khoản hoàn đã được cổng thanh toán xác nhận. Chưa trừ phí và thuế.'
                }
              />
              <KpiCard
                icon={Receipt}
                label={t.paidOrders}
                value={formatCount(data.paidOrders, locale)}
                hint={t.paidOrdersHint}
              />
              <KpiCard
                icon={CheckCircle2}
                label={t.checkIn}
                value={
                  checkInContext === 'upcoming'
                    ? t.checkInUpcoming
                    : data.ticketsIssued > 0
                      ? `${formatCount(data.checkedIn, locale)} / ${formatCount(data.ticketsIssued, locale)}`
                      : '—'
                }
                hint={
                  checkInContext === 'upcoming'
                    ? t.checkInUpcomingHint
                    : data.ticketsIssued > 0
                      ? checkInContext === 'live'
                        ? `${t.checkInLive} · ${t.checkInRate(Math.round((data.checkedIn / data.ticketsIssued) * 100))}`
                        : `${t.checkInEnded} · ${t.checkInRate(Math.round((data.checkedIn / data.ticketsIssued) * 100))}`
                      : t.noIssuedTickets
                }
              />
            </section>

            {data.byShow.length >= 2 && (
              <section
                className="min-w-0 overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]"
                aria-labelledby="overview-shows-title"
              >
                <div className="flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] px-4 py-3 sm:px-5">
                  <div>
                    <h3 id="overview-shows-title" className="text-base font-bold text-white">
                      {t.byShow}
                    </h3>
                    <p className="mt-1 text-xs text-[#cbd5e1]">{t.byShowHint}</p>
                  </div>
                  <span className="text-xs text-[#d1d5db]">{t.shows(data.byShow.length)}</span>
                </div>
                <div
                  className="hidden overflow-x-auto sm:block"
                  role="region"
                  aria-label={t.byShow}
                  tabIndex={0}
                >
                  <table className="w-full min-w-[680px] border-collapse text-left text-xs">
                    <caption className="sr-only">{t.byShowHint}</caption>
                    <thead>
                      <tr className="bg-[#111419] text-[#cbd5e1]">
                        <th scope="col" className="px-4 py-3 font-semibold">
                          {t.showDate} · {timeZoneLabel}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-semibold">
                          {t.issued}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-semibold">
                          {t.revoked}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-semibold">
                          {t.checkIn}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-semibold">
                          {t.orders}
                        </th>
                        <th scope="col" className="px-4 py-3 text-right font-semibold">
                          {t.showRevenue}
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.byShow.map((show) => (
                        <tr key={show.showId} className="border-t border-[#1f2937]">
                          <th
                            scope="row"
                            className="whitespace-nowrap px-4 py-3 font-medium text-white"
                          >
                            {formatDateTime(show.startAt, locale, clockMode)}
                          </th>
                          <td className="px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                            {formatCount(show.ticketsIssued, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                            {formatCount(show.ticketsRevoked, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                            {formatCount(show.checkedIn, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                            {formatCount(show.paidOrders, locale)}
                          </td>
                          <td className="whitespace-nowrap px-4 py-3 text-right font-semibold tabular-nums text-white">
                            {formatOverviewMoney(show.netRevenueMinor, currency, locale)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <ul className="space-y-3 p-3 sm:hidden">
                  {data.byShow.map((show) => (
                    <li
                      key={show.showId}
                      className="rounded-lg border border-[#374151] bg-[#151922] p-3"
                    >
                      <h4 className="text-sm font-bold text-white">
                        {formatDateTime(show.startAt, locale, clockMode)}
                      </h4>
                      <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-2 text-xs">
                        <div>
                          <dt className="text-[#cbd5e1]">{t.issued}</dt>
                          <dd className="mt-0.5 font-semibold tabular-nums text-white">
                            {formatCount(show.ticketsIssued, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[#cbd5e1]">{t.revoked}</dt>
                          <dd className="mt-0.5 font-semibold tabular-nums text-white">
                            {formatCount(show.ticketsRevoked, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[#cbd5e1]">{t.checkIn}</dt>
                          <dd className="mt-0.5 font-semibold tabular-nums text-white">
                            {formatCount(show.checkedIn, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[#cbd5e1]">{t.orders}</dt>
                          <dd className="mt-0.5 font-semibold tabular-nums text-white">
                            {formatCount(show.paidOrders, locale)}
                          </dd>
                        </div>
                        <div className="col-span-2">
                          <dt className="text-[#cbd5e1]">{t.showRevenue}</dt>
                          <dd className="mt-0.5 font-semibold tabular-nums text-white">
                            {formatOverviewMoney(show.netRevenueMinor, currency, locale)}
                          </dd>
                        </div>
                      </dl>
                    </li>
                  ))}
                </ul>
              </section>
            )}

            {catalogEvent && (
              <section
                className="min-w-0 overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]"
                aria-labelledby="overview-ticket-types-title"
              >
                <div className="flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] px-4 py-3 sm:px-5">
                  <div>
                    <h3 id="overview-ticket-types-title" className="text-base font-bold text-white">
                      {t.ticketTypes}
                    </h3>
                    <p className="mt-1 text-xs text-[#cbd5e1]">{t.ticketTypesHint}</p>
                  </div>
                  <span className="text-xs text-[#d1d5db]">{ticketTypes.length}</span>
                </div>
                {ticketTypes.length === 0 ? (
                  <p className="px-5 py-8 text-center text-sm text-[#d1d5db]">{t.noTicketTypes}</p>
                ) : (
                  <>
                    <div
                      className="hidden overflow-x-auto sm:block"
                      role="region"
                      aria-label={t.ticketTypes}
                      tabIndex={0}
                    >
                      <table className="w-full min-w-[580px] border-collapse text-left text-xs">
                        <caption className="sr-only">{t.ticketTypesHint}</caption>
                        <thead>
                          <tr className="bg-[#111419] text-[#cbd5e1]">
                            <th scope="col" className="px-4 py-3 font-semibold">
                              {t.ticketType}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">
                              {t.price}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">
                              {t.capacityLabel}
                            </th>
                            <th scope="col" className="px-4 py-3 text-right font-semibold">
                              {t.ticketGross}
                            </th>
                          </tr>
                        </thead>
                        <tbody>
                          {ticketTypes.map((ticketType) => {
                            const total = data.byTicketType.find(
                              (item) =>
                                item.ticketTypeId === ticketType.id &&
                                item.showId === ticketType.showId
                            );
                            return (
                              <tr
                                key={`${ticketType.showId}-${ticketType.id}`}
                                className="border-t border-[#1f2937]"
                              >
                                <th scope="row" className="px-4 py-3 font-medium text-white">
                                  <span className="block">{ticketType.name}</span>
                                  <span className="mt-1 block text-[11px] font-normal text-[#cbd5e1]">
                                    {showDates.has(ticketType.showId)
                                      ? formatDateTime(
                                          showDates.get(ticketType.showId)!,
                                          locale,
                                          clockMode
                                        )
                                      : ''}
                                  </span>
                                </th>
                                <td className="whitespace-nowrap px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                                  {formatTicketPrice(ticketType.price, currency, locale)}
                                </td>
                                <td className="px-3 py-3 text-right tabular-nums text-[#e5e7eb]">
                        {formatCount(ticketType.capacity, locale)}
                                </td>
                                <td className="whitespace-nowrap px-4 py-3 text-right font-semibold tabular-nums text-white">
                                  {total
                                    ? formatOverviewMoney(total.revenueMinor, currency, locale)
                                    : '—'}
                                </td>
                              </tr>
                            );
                          })}
                        </tbody>
                      </table>
                    </div>
                    <ul className="space-y-3 p-3 sm:hidden">
                      {ticketTypes.map((ticketType) => {
                        const total = data.byTicketType.find(
                          (item) =>
                            item.ticketTypeId === ticketType.id && item.showId === ticketType.showId
                        );
                        return (
                          <li
                            key={`${ticketType.showId}-${ticketType.id}`}
                            className="rounded-lg border border-[#374151] bg-[#151922] p-3"
                          >
                            <h4 className="text-sm font-bold text-white">{ticketType.name}</h4>
                            <p className="mt-1 text-xs text-[#cbd5e1]">
                              {showDates.has(ticketType.showId)
                                ? formatDateTime(
                                    showDates.get(ticketType.showId)!,
                                    locale,
                                    clockMode
                                  )
                                : ''}
                            </p>
                            <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-2 text-xs">
                              <div>
                                <dt className="text-[#cbd5e1]">{t.price}</dt>
                                <dd className="mt-0.5 font-semibold text-white">
                                  {formatTicketPrice(ticketType.price, currency, locale)}
                                </dd>
                              </div>
                              <div>
                                <dt className="text-[#cbd5e1]">{t.capacityLabel}</dt>
                                <dd className="mt-0.5 font-semibold tabular-nums text-white">
                                  {formatCount(ticketType.capacity, locale)}
                                </dd>
                              </div>
                              <div className="col-span-2">
                                <dt className="text-[#cbd5e1]">{t.ticketGross}</dt>
                                <dd className="mt-0.5 font-semibold tabular-nums text-white">
                                  {total
                                    ? formatOverviewMoney(total.revenueMinor, currency, locale)
                                    : '—'}
                                </dd>
                              </div>
                            </dl>
                          </li>
                        );
                      })}
                    </ul>
                  </>
                )}
              </section>
            )}

            <p className="text-xs leading-relaxed text-[#cbd5e1]">{t.definitions}</p>
          </div>
        )}
      </WorkspaceState>
      {data && loading && (
        <p className="mt-3 text-xs text-[#cbd5e1]" role="status">
          {t.refreshing}
        </p>
      )}
      {data && error && (
        <p className="mt-3 text-xs text-amber-200" role="alert">
          {error}{' '}
          <button type="button" onClick={() => void load()} className="font-bold underline">
            {t.retry}
          </button>
        </p>
      )}
    </EventWorkspace>
  );
}
