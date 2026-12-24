import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import {
  CalendarDays,
  CheckCircle2,
  Circle,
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
import type {
  OrganizerCheckInOperations,
  OrganizerEventOverview,
  OrganizerEventReadiness,
  OrganizerInventoryReport,
  OrganizerReadinessKey,
  OrganizerRecentOrders,
  OrganizerSalesRange,
  OrganizerSalesTimeseries,
} from '../shared/organizerApi';
import { catalogApi } from '../shared/catalogApi';
import type { CatalogEventDto, VenueDto } from '../shared/catalogApi';
import { formatMinor } from '../shared/money';
import { useOrganizerLocale } from './OrganizerLocaleContext';
import { estimateSalesPace, resolveCheckInContext, resolveEventLifecycle } from './eventOverviewUtils';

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

function formatUtcDay(iso: string, locale: 'vi' | 'en'): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat(locale === 'en' ? 'en-US' : 'vi-VN', {
    day: '2-digit',
    month: 'short',
    timeZone: 'UTC',
  }).format(date);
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
    lowStockAttention: (names: string) => `Sắp hết vé: ${names}.`,
    checkInSetupAttention: 'Sự kiện sắp diễn ra nhưng chưa đủ cổng và nhân viên check-in.',
    openTickets: 'Mở Vé & giá',
    openCheckIn: 'Mở Check-in',
    readiness: 'Sẵn sàng cho ngày diễn',
    readinessProgress: (done: number, total: number) => `${done}/${total} mục đã xong`,
    readinessItems: {
      published: 'Sự kiện đã công khai',
      ticketsOnSale: 'Có hạng vé đang mở bán',
      seatMap: 'Mọi suất cần sơ đồ đã gán sơ đồ ghế',
      gates: 'Đã cấu hình cổng check-in',
      staff: 'Đã phân công nhân viên check-in',
    } satisfies Record<OrganizerReadinessKey, string>,
    readinessFix: 'Xử lý',
    tickets: 'Vé đã phát hành',
    capacity: (value: number) => `Sức chứa ${value}`,
    capacityMissing: 'Chưa có dữ liệu sức chứa',
    liveAvailable: (value: number) => `Còn ${value} vé có thể bán`,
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
    inventorySold: 'Đã bán (tồn kho)',
    held: 'Đang giữ chỗ',
    available: 'Còn bán',
    inventoryPending: 'Tồn kho chưa được khởi tạo',
    trend: 'Xu hướng bán vé',
    trendHint: 'Đơn đã thanh toán theo ngày; doanh thu gộp chưa trừ hoàn.',
    trendRange: 'Khoảng thời gian',
    averageSalesPace: 'Trung bình {count} vé/ngày',
    selloutEstimate: 'Ước tính còn {days} ngày sẽ hết vé',
    sevenDays: '7 ngày',
    thirtyDays: '30 ngày',
    allTime: 'Toàn thời gian',
    revenueByDay: 'Doanh thu/ngày',
    ticketsByDay: 'Vé bán/ngày',
    noTrend: 'Chưa có đơn thanh toán trong khoảng này.',
    recentOrders: 'Đơn hàng gần đây',
    recentOrdersHint: 'Thông tin người mua được che mặc định; mã đơn kỹ thuật không hiển thị.',
    noRecentOrders: 'Chưa có đơn hàng — hãy chia sẻ trang sự kiện.',
    ticketCount: (count: number) => `${count} vé`,
    unknownBuyer: 'Khách mua vé',
    paymentProvider: 'Thanh toán',
    orderStatus: {
      Paid: 'Đã thanh toán',
      PendingPayment: 'Chờ thanh toán',
      Expired: 'Hết hạn',
      RefundPending: 'Chờ hoàn tiền',
      Refunded: 'Đã hoàn tiền',
      LateSuccessRefundPending: 'Chờ xử lý hoàn tiền',
    },
    checkInOps: 'Vận hành check-in',
    gates: 'Cổng',
    activeGates: (active: number, total: number) => `${active}/${total} đang hoạt động`,
    assignedStaff: 'Nhân viên đã phân công',
    failedScans: 'Lượt quét lỗi (7 ngày)',
    duplicateScans: 'Quét trùng (7 ngày)',
    checkInsByGate: 'Check-in theo cổng',
    hourlyCheckIns: 'Check-in theo giờ · 24 giờ',
    noGates: 'Chưa cấu hình cổng check-in.',
    scanRetention: 'Lượt quét lỗi chỉ được lưu trong 7 ngày.',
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
    lowStockAttention: (names: string) => `Tickets are running low: ${names}.`,
    checkInSetupAttention: 'The event is within seven days, but check-in gates or staff are missing.',
    openTickets: 'Open Tickets & pricing',
    openCheckIn: 'Open Check-in',
    readiness: 'Ready for show day',
    readinessProgress: (done: number, total: number) => `${done} of ${total} done`,
    readinessItems: {
      published: 'Event is published',
      ticketsOnSale: 'A ticket type is on sale',
      seatMap: 'Every seated show has a seat map',
      gates: 'Check-in gates are configured',
      staff: 'Check-in staff are assigned',
    } satisfies Record<OrganizerReadinessKey, string>,
    readinessFix: 'Fix',
    tickets: 'Tickets issued',
    capacity: (value: number) => `Capacity ${value}`,
    capacityMissing: 'Capacity not available',
    liveAvailable: (value: number) => `${value} tickets available`,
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
    inventorySold: 'Sold (inventory)',
    held: 'On hold',
    available: 'Available',
    inventoryPending: 'Inventory has not been provisioned',
    trend: 'Sales trend',
    trendHint: 'Paid orders by day; gross revenue does not subtract refunds.',
    trendRange: 'Time range',
    averageSalesPace: 'Average {count} tickets/day',
    selloutEstimate: 'Estimated sellout in {days} days',
    sevenDays: '7 days',
    thirtyDays: '30 days',
    allTime: 'All time',
    revenueByDay: 'Revenue/day',
    ticketsByDay: 'Tickets sold/day',
    noTrend: 'No paid orders in this range.',
    recentOrders: 'Recent orders',
    recentOrdersHint: 'Buyer details are masked by default; technical order IDs are hidden.',
    noRecentOrders: 'No orders yet — share the event page.',
    ticketCount: (count: number) => `${count} tickets`,
    unknownBuyer: 'Ticket buyer',
    paymentProvider: 'Payment',
    orderStatus: {
      Paid: 'Paid',
      PendingPayment: 'Awaiting payment',
      Expired: 'Expired',
      RefundPending: 'Refund pending',
      Refunded: 'Refunded',
      LateSuccessRefundPending: 'Refund processing',
    },
    checkInOps: 'Check-in operations',
    gates: 'Gates',
    activeGates: (active: number, total: number) => `${active}/${total} active`,
    assignedStaff: 'Assigned staff',
    failedScans: 'Failed scans (7 days)',
    duplicateScans: 'Duplicate scans (7 days)',
    checkInsByGate: 'Check-ins by gate',
    hourlyCheckIns: 'Check-ins by hour · 24 hours',
    noGates: 'No check-in gates configured.',
    scanRetention: 'Failed scan records are retained for 7 days.',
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
    // Số là nội dung chính: không icon, không màu nhấn; icon giữ trong props để không đổi API.
    <article data-icon={Icon.displayName} className="flex min-w-0 flex-col rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] p-4 sm:p-5">
      <h3 className="truncate text-[13px] font-normal text-[var(--tbx-muted)]">{label}</h3>
      <p className="oc-mono mt-2 truncate text-2xl font-medium text-[var(--tbx-ink)] sm:text-[28px]">
        {value}
      </p>
      <div className="mt-1 flex items-start gap-1.5 text-xs leading-relaxed text-[var(--tbx-muted)]">
        <span className="min-w-0">{hint}</span>
        {help && (
          <span className="group relative inline-flex shrink-0" tabIndex={0}>
            <CircleHelp className="h-3.5 w-3.5 text-[var(--tbx-text-secondary)]" aria-label={help} />
            <span
              role="tooltip"
              className="pointer-events-none absolute bottom-full right-0 z-20 mb-2 hidden w-56 rounded-md border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-2 text-xs font-normal text-[var(--tbx-ink)] shadow-xl group-hover:block group-focus:block"
            >
              {help}
            </span>
          </span>
        )}
      </div>
      {progress !== undefined && (
        <div
          className="mt-auto h-1 translate-y-2 overflow-hidden rounded-full bg-[var(--tbx-surface-muted)]"
          role="progressbar"
          aria-label={label}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(progress)}
        >
          <div
            className="h-full rounded-full bg-[var(--tbx-accent)]"
            style={{ width: `${Math.min(Math.max(progress, 0), 100)}%` }}
          />
        </div>
      )}
    </article>
  );
}

/** Nơi xử lý từng mục readiness; route do FE quyết định, server chỉ trả key. */
function readinessRoute(key: OrganizerReadinessKey, eventId: string, eventRouteBase: string): string {
  switch (key) {
    case 'published': return `/edit/${encodeURIComponent(eventId)}`;
    case 'ticketsOnSale': return `${eventRouteBase}/tickets`;
    case 'seatMap': return `/my-events/${encodeURIComponent(eventId)}/map`;
    case 'gates':
    case 'staff': return `${eventRouteBase}/checkin`;
  }
}

function ReadinessPanel({ readiness, labels, onFix }: {
  readiness: OrganizerEventReadiness;
  labels: { readiness: string; readinessProgress: (done: number, total: number) => string; readinessItems: Record<OrganizerReadinessKey, string>; readinessFix: string };
  onFix: (key: OrganizerReadinessKey) => void;
}) {
  const total = readiness.items.length;
  return (
    <section aria-label={labels.readiness} className="rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] p-4">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="text-sm font-medium text-[var(--tbx-ink)]">{labels.readiness}</h3>
        <p className="oc-mono text-xs text-[var(--tbx-muted)]">{labels.readinessProgress(readiness.doneCount, total)}</p>
      </div>
      <div className="mt-2 h-1 overflow-hidden rounded-full bg-[var(--tbx-surface-muted)]" aria-hidden="true">
        <div className="h-full rounded-full bg-[var(--tbx-accent)]" style={{ width: `${total ? Math.round((readiness.doneCount / total) * 100) : 0}%` }} />
      </div>
      <ul className="mt-3 divide-y divide-[var(--tbx-border)] text-sm">
        {readiness.items.map((item) => (
          <li key={item.key} className="flex min-h-11 items-center justify-between gap-3 py-2">
            <span className="flex min-w-0 items-center gap-2">
              {item.done
                ? <CheckCircle2 className="h-4 w-4 shrink-0 text-[var(--tbx-success)]" aria-hidden="true" />
                : <Circle className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />}
              <span className={item.done ? 'text-[var(--tbx-text-secondary)]' : 'text-[var(--tbx-ink)]'}>
                {labels.readinessItems[item.key]}
                {item.total != null && <span className="oc-mono ml-2 text-xs text-[var(--tbx-muted)]">{item.count ?? 0}/{item.total}</span>}
              </span>
              <span className="sr-only">{item.done ? '(xong)' : '(chưa xong)'}</span>
            </span>
            {!item.done && (
              <button type="button" onClick={() => onFix(item.key)} aria-label={`${labels.readinessFix}: ${labels.readinessItems[item.key]}`}
                className="min-h-9 shrink-0 rounded-lg border border-[var(--tbx-border)] px-3 text-xs font-medium text-[var(--tbx-ink)] hover:bg-[var(--tbx-surface-elevated)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-accent)]">
                {labels.readinessFix}
              </button>
            )}
          </li>
        ))}
      </ul>
    </section>
  );
}

export default function EventOverviewPage() {
  const { eventId = '', orgId = '' } = useParams();
  const eventRouteBase = orgId
    ? `/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}`
    : `/my-events/${encodeURIComponent(eventId)}`;
  const navigate = useNavigate();
  const { locale } = useOrganizerLocale();
  const t = copy[locale];
  const [data, setData] = useState<OrganizerEventOverview | null>(null);
  const [catalogEvent, setCatalogEvent] = useState<CatalogEventDto | null>(null);
  const [inventoryReport, setInventoryReport] = useState<OrganizerInventoryReport | null>(null);
  const [salesReport, setSalesReport] = useState<OrganizerSalesTimeseries | null>(null);
  const [recentOrders, setRecentOrders] = useState<OrganizerRecentOrders | null>(null);
  const [checkInOps, setCheckInOps] = useState<OrganizerCheckInOperations | null>(null);
  const [readiness, setReadiness] = useState<OrganizerEventReadiness | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [clockMode, setClockMode] = useState<ClockMode>('local');
  const [updatedAt, setUpdatedAt] = useState<Date | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [salesRange, setSalesRange] = useState<OrganizerSalesRange>('30d');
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
      const [overviewResult, eventResult, inventoryResult, salesResult, ordersResult, checkInResult, readinessResult] = await Promise.allSettled([
        organizerApi.getEventOverview(eventId, { signal: controller.signal }),
        catalogApi.getMyEvent(eventId, controller.signal),
        organizerApi.getEventInventory(eventId, controller.signal),
        organizerApi.getEventSalesTimeseries(eventId, salesRange, controller.signal),
        organizerApi.getRecentEventOrders(eventId, controller.signal),
        organizerApi.getEventCheckInOperations(eventId, controller.signal),
        organizerApi.getEventReadiness(eventId, controller.signal),
      ]);
      if (currentRequest !== requestId.current || controller.signal.aborted) return;
      if (overviewResult.status === 'rejected') throw overviewResult.reason;
      setData(overviewResult.value);
      setInventoryReport(inventoryResult.status === 'fulfilled' ? inventoryResult.value : null);
      setSalesReport(salesResult.status === 'fulfilled' ? salesResult.value : null);
      setRecentOrders(ordersResult.status === 'fulfilled' ? ordersResult.value : null);
      setCheckInOps(checkInResult.status === 'fulfilled' ? checkInResult.value : null);
      setReadiness(readinessResult.status === 'fulfilled' ? readinessResult.value : null);

      if (eventResult.status === 'fulfilled') {
        setCatalogEvent(eventResult.value);
        if (eventResult.value.venueId) {
          try {
            const nextVenue = eventResult.value.venueSnapshot ?? await catalogApi.getVenue(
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
  }, [eventId, salesRange]);

  useEffect(() => {
    setData(null);
    setCatalogEvent(null);
    setInventoryReport(null);
    setSalesReport(null);
    setRecentOrders(null);
    setCheckInOps(null);
    setReadiness(null);
    setVenue(null);
  }, [eventId]);

  useEffect(() => {
    void load();
    return () => controllerRef.current?.abort();
  }, [load]);

  const checkInStartAt = data?.event.startAt;
  const checkInEndAt = data?.event.endAt;

  useEffect(() => {
    if (!eventId || !checkInStartAt || !checkInEndAt) return;
    const startAt = Date.parse(checkInStartAt);
    const endAt = Date.parse(checkInEndAt);
    if (!Number.isFinite(startAt) || !Number.isFinite(endAt)) return;

    const controller = new AbortController();
    let inFlight = false;
    const timer = window.setInterval(() => {
      const now = Date.now();
      if (document.visibilityState !== 'visible' || now < startAt || now > endAt || inFlight) return;
      inFlight = true;
      void organizerApi
        .getEventCheckInOperations(eventId, controller.signal)
        .then((latest) => {
          if (!controller.signal.aborted) {
            setCheckInOps(latest);
            setUpdatedAt(new Date());
          }
        })
        .catch(() => {
          // Keep the dashboard usable during a transient polling failure; manual refresh
          // still exposes the normal page-level error state.
        })
        .finally(() => {
          inFlight = false;
        });
    }, 20_000);

    return () => {
      window.clearInterval(timer);
      controller.abort();
    };
  }, [eventId, checkInStartAt, checkInEndAt]);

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
  const inventoryByType = new Map(
    inventoryReport?.ticketTypes.map((item) => [`${item.showId}:${item.ticketTypeId}`, item]) ?? []
  );
  const liveInventory = inventoryReport?.ticketTypes.filter((item) => item.inventoryProvisioned) ?? [];
  const liveAvailable = liveInventory.length === inventoryReport?.ticketTypes.length && liveInventory.length > 0
    ? liveInventory.reduce((total, item) => total + (item.available ?? 0), 0)
    : null;
  const salesPoints = useMemo(() => {
    const actual = new Map((salesReport?.days ?? []).map((item) => [item.dateUtc.slice(0, 10), item]));
    if (salesRange === 'all') return [...actual.values()];
    const count = salesRange === '7d' ? 7 : 30;
    const today = new Date();
    const todayUtc = new Date(Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), today.getUTCDate()));
    return Array.from({ length: count }, (_, index) => {
      const day = new Date(todayUtc);
      day.setUTCDate(day.getUTCDate() - (count - 1 - index));
      const key = day.toISOString().slice(0, 10);
      return actual.get(key) ?? { dateUtc: `${key}T00:00:00Z`, paidOrders: 0, ticketsSold: 0, grossRevenueMinor: 0 };
    });
  }, [salesReport, salesRange]);
  const showDates = new Map(data?.byShow.map((show) => [show.showId, show.startAt]) ?? []);
  const salesPace = useMemo(
    () => estimateSalesPace(salesPoints, salesRange, liveAvailable),
    [salesPoints, salesRange, liveAvailable]
  );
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
  const checkedInCount = checkInOps?.byGate.length
    ? checkInOps.byGate.reduce((total, gate) => total + gate.checkedInCount, 0)
    : data?.checkedIn ?? 0;
  const issuedProgress =
    totalCapacity > 0 && data ? (data.ticketsIssued / totalCapacity) * 100 : undefined;
  const showCount = data?.event.showCount ?? shows.length;
  const lowStockTypes = inventoryReport?.ticketTypes.filter(
    (item) => item.inventoryProvisioned && item.sellableCapacity != null && item.sellableCapacity > 0 &&
      item.available != null && item.available / item.sellableCapacity < 0.1
  ) ?? [];
  const countdownDays =
    startDate && startDate.getTime() > Date.now()
      ? Math.ceil((startDate.getTime() - Date.now()) / 86_400_000)
      : undefined;
  // Khi có readiness từ server, nháp và thiếu cổng/nhân viên đã nằm trong danh sách đó.
  const checkInSetupNeeded = readiness === null && checkInContext !== 'ended' &&
    (checkInContext === 'live' || (countdownDays !== undefined && countdownDays <= 7)) && checkInOps !== null &&
    (checkInOps.configuredGateCount === 0 || checkInOps.assignedStaffCount === 0);
  const statusLabel = t.status[lifecycle];
  const isPublic = data?.event.status === 2 || data?.event.status === 3;
  const statusTone =
    lifecycle === 'cancelled'
      ? 'border-red-400/40 bg-red-400/10 text-red-200'
      : lifecycle === 'draft' || lifecycle === 'pending'
        ? 'border-amber-300/40 bg-amber-300/10 text-amber-100'
        : lifecycle === 'onSale'
          ? 'border-[var(--tbx-border-strong)] bg-[var(--tbx-accent-subtle)] text-[var(--tbx-ink)]'
          : 'border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] text-[var(--tbx-text-secondary)]';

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
            <header className="flex flex-col gap-4 border-b border-[var(--tbx-border)] pb-5 xl:flex-row xl:items-end xl:justify-between">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2.5">
                  <h2 className="text-xl font-medium text-[var(--tbx-ink)] sm:text-2xl">{t.overview}</h2>
                  <span
                    className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs font-medium ${statusTone}`}
                  >
                    <span aria-hidden="true">
                      {lifecycle === 'onSale' ? '●' : lifecycle === 'cancelled' ? '×' : '•'}
                    </span>
                    {statusLabel}
                  </span>
                </div>
                <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm text-[var(--tbx-text-secondary)]">
                  <span className="inline-flex items-center gap-1.5">
                    <CalendarDays className="h-4 w-4 text-[var(--tbx-accent)]" aria-hidden="true" />
                    {t.eventDate}: {startLabel} – {endLabel}
                  </span>
                  <span className="inline-flex items-center gap-1.5">
                    <MapPin className="h-4 w-4 shrink-0 text-[var(--tbx-accent)]" aria-hidden="true" />
                    {catalogEvent?.mode === 1 ? t.online : venueLabel}
                  </span>
                  <span>{showCount === 1 ? t.oneShow : t.shows(showCount)}</span>
                  {countdownDays !== undefined && (
                    <span className="rounded-full bg-[var(--tbx-surface)] px-2.5 py-1 text-xs font-medium text-[var(--tbx-text-secondary)]">
                      {t.startsIn(countdownDays)}
                    </span>
                  )}
                  {lifecycle === 'completed' && (
                    <span className="rounded-full bg-[var(--tbx-surface)] px-2.5 py-1 text-xs font-medium text-[var(--tbx-text-secondary)]">
                      {t.started}
                    </span>
                  )}
                </div>
              </div>

              <div className="flex flex-wrap items-center gap-2">
                <div
                  role="group"
                  aria-label={t.timeZoneLabel}
                  className="inline-flex rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-1"
                >
                  <button
                    type="button"
                    aria-pressed={clockMode === 'local'}
                    onClick={() => setClockMode('local')}
                    className={`min-h-9 rounded-md px-2.5 text-xs font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)] ${clockMode === 'local' ? 'bg-[var(--tbx-surface-muted)] text-[var(--tbx-ink)]' : 'text-[var(--tbx-text-secondary)] hover:text-[var(--tbx-ink)]'}`}
                  >
                    {t.localTime}
                  </button>
                  <button
                    type="button"
                    aria-pressed={clockMode === 'utc'}
                    onClick={() => setClockMode('utc')}
                    className={`min-h-9 rounded-md px-2.5 text-xs font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)] ${clockMode === 'utc' ? 'bg-[var(--tbx-surface-muted)] text-[var(--tbx-ink)]' : 'text-[var(--tbx-text-secondary)] hover:text-[var(--tbx-ink)]'}`}
                  >
                    {t.utc}
                  </button>
                </div>
                {isPublic && (
                  <>
                    <a
                      href={`/event/${encodeURIComponent(eventId)}`}
                      className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)] transition hover:border-[var(--tbx-border-strong)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)]"
                    >
                      {t.publicPage}
                      <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
                    </a>
                    <button
                      type="button"
                      onClick={() => void shareEvent()}
                      className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)] transition hover:border-[var(--tbx-border-strong)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)]"
                    >
                      <Share2 className="h-3.5 w-3.5" aria-hidden="true" />
                      {t.share}
                    </button>
                  </>
                )}
                <button
                  type="button"
                  onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)}
                  className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg bg-[var(--tbx-accent)] px-3.5 text-xs font-medium text-[var(--tbx-on-accent)] transition hover:brightness-110 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)]"
                >
                  <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
                  {t.edit}
                </button>
              </div>
            </header>

            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex min-h-6 items-center gap-2 text-xs text-[var(--tbx-text-secondary)]">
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
                  <span role="status" className="text-[var(--tbx-accent)]">
                    {notice}
                  </span>
                )}
              </div>
              <button
                type="button"
                onClick={() => void load()}
                disabled={loading}
                className="inline-flex min-h-10 items-center gap-2 rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)] transition hover:border-[var(--tbx-border-strong)] disabled:cursor-wait disabled:opacity-60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)]"
              >
                <RefreshCw
                  className={`h-3.5 w-3.5 ${loading ? 'animate-spin' : ''}`}
                  aria-hidden="true"
                />
                {loading ? t.refreshing : t.refresh}
              </button>
            </div>

            {readiness && readiness.items.length > 0 && lifecycle !== 'cancelled' && lifecycle !== 'completed' && (
              <ReadinessPanel
                readiness={readiness}
                labels={t}
                onFix={(key) => navigate(readinessRoute(key, eventId, eventRouteBase))}
              />
            )}

            {((lifecycle === 'draft' && readiness === null) || lowStockTypes.length > 0 || checkInSetupNeeded) && (
              <section
                aria-label={t.needsAttention}
                className="rounded-[14px] border border-amber-300/30 bg-amber-300/[0.06] p-4"
              >
                <h3 className="text-sm font-medium text-amber-100">{t.needsAttention}</h3>
                <ul className="mt-2 space-y-2 text-sm text-[var(--tbx-text-secondary)]">
                  {lifecycle === 'draft' && readiness === null && (
                    <li className="flex flex-wrap items-center justify-between gap-3">
                      <span>{t.draftAttention}</span>
                      <button type="button" onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)} className="min-h-9 rounded-lg border border-amber-200/30 px-3 text-xs font-medium text-amber-50 hover:bg-amber-200/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-200">{t.finishSetup}</button>
                    </li>
                  )}
                  {lowStockTypes.length > 0 && (
                    <li className="flex flex-wrap items-center justify-between gap-3">
                      <span>{t.lowStockAttention(lowStockTypes.map((item) => item.ticketTypeName).join(', '))}</span>
                      <button type="button" onClick={() => navigate(`${eventRouteBase}/tickets`)} className="min-h-9 rounded-lg border border-amber-200/30 px-3 text-xs font-medium text-amber-50 hover:bg-amber-200/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-200">{t.openTickets}</button>
                    </li>
                  )}
                  {checkInSetupNeeded && (
                    <li className="flex flex-wrap items-center justify-between gap-3">
                      <span>{t.checkInSetupAttention}</span>
                      <button type="button" onClick={() => navigate(`${eventRouteBase}/checkin`)} className="min-h-9 rounded-lg border border-amber-200/30 px-3 text-xs font-medium text-amber-50 hover:bg-amber-200/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-200">{t.openCheckIn}</button>
                    </li>
                  )}
                </ul>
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
                    ? `${t.capacity(totalCapacity)}${liveAvailable === null ? '' : ` · ${t.liveAvailable(liveAvailable)}`}`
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
                      ? `${formatCount(checkedInCount, locale)} / ${formatCount(data.ticketsIssued, locale)}`
                      : '—'
                }
                hint={
                  checkInContext === 'upcoming'
                    ? t.checkInUpcomingHint
                    : data.ticketsIssued > 0
                      ? checkInContext === 'live'
                        ? `${t.checkInLive} · ${t.checkInRate(Math.round((checkedInCount / data.ticketsIssued) * 100))}`
                        : `${t.checkInEnded} · ${t.checkInRate(Math.round((checkedInCount / data.ticketsIssued) * 100))}`
                      : t.noIssuedTickets
                }
              />
            </section>

            {salesReport && (
              <section
                className="min-w-0 overflow-hidden rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)]"
                aria-labelledby="overview-sales-trend-title"
              >
                <div className="flex flex-col gap-3 border-b border-[var(--tbx-border)] px-4 py-4 sm:flex-row sm:items-center sm:justify-between sm:px-5">
                  <div>
                    <h3 id="overview-sales-trend-title" className="text-base font-medium text-[var(--tbx-ink)]">
                      {t.trend}
                    </h3>
                    <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">{t.trendHint}</p>
                    {salesPace && (
                      <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">
                        {t.averageSalesPace.replace(
                          '{count}',
                          salesPace.averageTicketsPerDay.toLocaleString(locale === 'en' ? 'en-US' : 'vi-VN', {
                            maximumFractionDigits: 1,
                          })
                        )}
                        {salesPace.daysToSellOut !== null && (
                          <> · {t.selloutEstimate.replace('{days}', formatCount(salesPace.daysToSellOut, locale))}</>
                        )}
                      </p>
                    )}
                  </div>
                  <div role="group" aria-label={t.trendRange} className="flex flex-wrap gap-1 rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-1">
                    {(['7d', '30d', 'all'] as const).map((range) => (
                      <button
                        key={range}
                        type="button"
                        aria-pressed={salesRange === range}
                        onClick={() => setSalesRange(range)}
                        className={`min-h-9 rounded-md px-3 text-xs font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)] ${salesRange === range ? 'bg-[var(--tbx-surface-muted)] text-[var(--tbx-ink)]' : 'text-[var(--tbx-text-secondary)] hover:text-[var(--tbx-ink)]'}`}
                      >
                        {range === '7d' ? t.sevenDays : range === '30d' ? t.thirtyDays : t.allTime}
                      </button>
                    ))}
                  </div>
                </div>
                {salesPoints.length === 0 ? (
                  <p className="px-5 py-8 text-center text-sm text-[var(--tbx-text-secondary)]">{t.noTrend}</p>
                ) : (
                  <div className="grid gap-5 p-4 sm:p-5 lg:grid-cols-2">
                    {([
                      { key: 'revenue' as const, title: t.revenueByDay, max: Math.max(1, ...salesPoints.map((point) => point.grossRevenueMinor)), value: (point: typeof salesPoints[number]) => point.grossRevenueMinor },
                      { key: 'tickets' as const, title: t.ticketsByDay, max: Math.max(1, ...salesPoints.map((point) => point.ticketsSold)), value: (point: typeof salesPoints[number]) => point.ticketsSold },
                    ]).map((series) => (
                      <div key={series.key} className="min-w-0">
                        <h4 className="mb-3 text-sm font-medium text-[var(--tbx-ink)]">{series.title}</h4>
                        <div className="overflow-x-auto rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-3" role="img" aria-label={series.title}>
                          <div className="flex h-36 min-w-max items-end gap-2 border-b border-[var(--tbx-border-strong)] px-1">
                            {salesPoints.map((point) => {
                              const value = series.value(point);
                              const height = value === 0 ? 1 : Math.max(4, (value / series.max) * 100);
                              return (
                                <div key={point.dateUtc} className="flex h-full w-8 flex-col items-center justify-end gap-1" title={`${formatUtcDay(point.dateUtc, locale)}: ${series.key === 'revenue' ? formatOverviewMoney(value, currency, locale) : formatCount(value, locale)}`}>
                                  <div className="flex h-full w-full items-end justify-center">
                                    <span className="w-4 rounded-t bg-[var(--tbx-accent)]" style={{ height: `${height}%` }} />
                                  </div>
                                  <span className="pb-1 text-[10px] text-[var(--tbx-text-secondary)]">{formatUtcDay(point.dateUtc, locale)}</span>
                                </div>
                              );
                            })}
                          </div>
                        </div>
                      </div>
                    ))}
                    <table className="sr-only">
                      <caption>{t.trendHint}</caption>
                      <thead><tr><th scope="col">{t.showDate}</th><th scope="col">{t.paidOrders}</th><th scope="col">{t.ticketsByDay}</th><th scope="col">{t.revenueByDay}</th></tr></thead>
                      <tbody>{salesPoints.map((point) => <tr key={point.dateUtc}><th scope="row">{formatUtcDay(point.dateUtc, locale)}</th><td>{point.paidOrders}</td><td>{point.ticketsSold}</td><td>{formatOverviewMoney(point.grossRevenueMinor, currency, locale)}</td></tr>)}</tbody>
                    </table>
                  </div>
                )}
              </section>
            )}

            {(recentOrders || checkInOps) && (
              <section className="grid min-w-0 gap-4 xl:grid-cols-2" aria-label={`${t.recentOrders} · ${t.checkInOps}`}>
                {recentOrders && (
                  <div className="min-w-0 overflow-hidden rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)]">
                    <div className="border-b border-[var(--tbx-border)] px-4 py-4 sm:px-5">
                      <h3 className="text-base font-medium text-[var(--tbx-ink)]">{t.recentOrders}</h3>
                      <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">{t.recentOrdersHint}</p>
                    </div>
                    {recentOrders.orders.length === 0 ? (
                      <p className="px-5 py-8 text-center text-sm text-[var(--tbx-text-secondary)]">{t.noRecentOrders}</p>
                    ) : (
                      <ul className="divide-y divide-[var(--tbx-border)]">
                        {recentOrders.orders.map((order, index) => (
                          <li key={`${order.createdAt}-${index}`} className="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:justify-between sm:px-5">
                            <div className="min-w-0">
                              <p className="truncate text-sm font-medium text-[var(--tbx-ink)]">{order.buyerEmail ?? t.unknownBuyer}</p>
                              <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">
                                {order.showStartAt ? formatDateTime(order.showStartAt, locale, clockMode) : '—'} · {t.ticketCount(order.ticketQuantity)} · {order.paymentProvider ?? '—'}
                              </p>
                            </div>
                            <div className="flex shrink-0 items-center justify-between gap-3 sm:flex-col sm:items-end sm:gap-1">
                              <span className="text-sm font-medium tabular-nums text-[var(--tbx-ink)]">{formatOverviewMoney(order.amountMinor, order.currency, locale)}</span>
                              <span className="text-xs text-[var(--tbx-text-secondary)]">{t.orderStatus[order.status as keyof typeof t.orderStatus] ?? order.status}</span>
                            </div>
                          </li>
                        ))}
                      </ul>
                    )}
                    <div className="border-t border-[var(--tbx-border)] px-4 py-3 text-right sm:px-5">
                      <button type="button" onClick={() => navigate(`/org/${encodeURIComponent(orgId)}/events/${encodeURIComponent(eventId)}/orders`)} className="text-xs font-medium text-[var(--tbx-accent)] underline-offset-2 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--tbx-focus)]">{locale === 'en' ? 'View all orders' : 'Xem tất cả đơn hàng'}</button>
                    </div>
                  </div>
                )}
                {checkInOps && (
                  <div className="min-w-0 overflow-hidden rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)]">
                    <div className="border-b border-[var(--tbx-border)] px-4 py-4 sm:px-5">
                      <h3 className="text-base font-medium text-[var(--tbx-ink)]">{t.checkInOps}</h3>
                      <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">{t.scanRetention}</p>
                    </div>
                    <dl className="grid grid-cols-2 gap-3 p-4 sm:grid-cols-4 sm:px-5">
                      <div><dt className="text-xs text-[var(--tbx-text-secondary)]">{t.gates}</dt><dd className="mt-1 text-sm font-medium text-[var(--tbx-ink)]">{t.activeGates(checkInOps.activeGateCount, checkInOps.configuredGateCount)}</dd></div>
                      <div><dt className="text-xs text-[var(--tbx-text-secondary)]">{t.assignedStaff}</dt><dd className="mt-1 text-sm font-medium tabular-nums text-[var(--tbx-ink)]">{formatCount(checkInOps.assignedStaffCount, locale)}</dd></div>
                      <div><dt className="text-xs text-[var(--tbx-text-secondary)]">{t.failedScans}</dt><dd className="mt-1 text-sm font-medium tabular-nums text-[var(--tbx-ink)]">{formatCount(checkInOps.failedScansLast7Days, locale)}</dd></div>
                      <div><dt className="text-xs text-[var(--tbx-text-secondary)]">{t.duplicateScans}</dt><dd className="mt-1 text-sm font-medium tabular-nums text-[var(--tbx-ink)]">{formatCount(checkInOps.duplicateScansLast7Days, locale)}</dd></div>
                    </dl>
                    {checkInOps.configuredGateCount === 0 ? (
                      <p className="px-5 pb-4 text-sm text-[var(--tbx-text-secondary)]">{t.noGates}</p>
                    ) : (
                      <div className="grid gap-4 border-t border-[var(--tbx-border)] p-4 sm:p-5 md:grid-cols-2">
                        <div>
                          <h4 className="mb-2 text-xs font-medium text-[var(--tbx-text-secondary)]">{t.checkInsByGate}</h4>
                          <ul className="space-y-2 text-xs">
                            {checkInOps.byGate.map((gate) => <li key={gate.gateId} className="flex justify-between gap-3"><span className="truncate text-[var(--tbx-text-secondary)]">{gate.name || gate.code}{gate.active ? '' : ` · ${locale === 'en' ? 'inactive' : 'ngừng hoạt động'}`}</span><span className="font-medium tabular-nums text-[var(--tbx-ink)]">{formatCount(gate.checkedInCount, locale)}</span></li>)}
                          </ul>
                        </div>
                        <div>
                          <h4 className="mb-2 text-xs font-medium text-[var(--tbx-text-secondary)]">{t.hourlyCheckIns}</h4>
                          {checkInOps.byHourLast24Hours.length === 0 ? <p className="text-xs text-[var(--tbx-text-secondary)]">—</p> : <ul className="space-y-2 text-xs">{checkInOps.byHourLast24Hours.slice(-6).map((hour) => <li key={hour.hourUtc} className="flex justify-between gap-3"><span className="text-[var(--tbx-text-secondary)]">{formatDateTime(hour.hourUtc, locale, clockMode)}</span><span className="font-medium tabular-nums text-[var(--tbx-ink)]">{formatCount(hour.checkedInCount, locale)}</span></li>)}</ul>}
                        </div>
                      </div>
                    )}
                  </div>
                )}
              </section>
            )}

            {data.byShow.length >= 2 && (
              <section
                className="min-w-0 overflow-hidden rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)]"
                aria-labelledby="overview-shows-title"
              >
                <div className="flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-[var(--tbx-border)] px-4 py-3 sm:px-5">
                  <div>
                    <h3 id="overview-shows-title" className="text-base font-medium text-[var(--tbx-ink)]">
                      {t.byShow}
                    </h3>
                    <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">{t.byShowHint}</p>
                  </div>
                  <span className="text-xs text-[var(--tbx-text-secondary)]">{t.shows(data.byShow.length)}</span>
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
                      <tr className="bg-[var(--tbx-bg)] text-[var(--tbx-text-secondary)]">
                        <th scope="col" className="px-4 py-3 font-medium">
                          {t.showDate} · {timeZoneLabel}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-medium">
                          {t.issued}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-medium">
                          {t.revoked}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-medium">
                          {t.checkIn}
                        </th>
                        <th scope="col" className="px-3 py-3 text-right font-medium">
                          {t.orders}
                        </th>
                        <th scope="col" className="px-4 py-3 text-right font-medium">
                          {t.showRevenue}
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.byShow.map((show) => (
                        <tr key={show.showId} className="border-t border-[var(--tbx-border)]">
                          <th
                            scope="row"
                            className="whitespace-nowrap px-4 py-3 font-medium text-[var(--tbx-ink)]"
                          >
                            {formatDateTime(show.startAt, locale, clockMode)}
                          </th>
                          <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                            {formatCount(show.ticketsIssued, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                            {formatCount(show.ticketsRevoked, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                            {formatCount(show.checkedIn, locale)}
                          </td>
                          <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                            {formatCount(show.paidOrders, locale)}
                          </td>
                          <td className="whitespace-nowrap px-4 py-3 text-right font-medium tabular-nums text-[var(--tbx-ink)]">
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
                      className="rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-3"
                    >
                      <h4 className="text-sm font-medium text-[var(--tbx-ink)]">
                        {formatDateTime(show.startAt, locale, clockMode)}
                      </h4>
                      <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-2 text-xs">
                        <div>
                          <dt className="text-[var(--tbx-text-secondary)]">{t.issued}</dt>
                          <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                            {formatCount(show.ticketsIssued, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[var(--tbx-text-secondary)]">{t.revoked}</dt>
                          <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                            {formatCount(show.ticketsRevoked, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[var(--tbx-text-secondary)]">{t.checkIn}</dt>
                          <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                            {formatCount(show.checkedIn, locale)}
                          </dd>
                        </div>
                        <div>
                          <dt className="text-[var(--tbx-text-secondary)]">{t.orders}</dt>
                          <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                            {formatCount(show.paidOrders, locale)}
                          </dd>
                        </div>
                        <div className="col-span-2">
                          <dt className="text-[var(--tbx-text-secondary)]">{t.showRevenue}</dt>
                          <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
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
                className="min-w-0 overflow-hidden rounded-[14px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)]"
                aria-labelledby="overview-ticket-types-title"
              >
                <div className="flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-[var(--tbx-border)] px-4 py-3 sm:px-5">
                  <div>
                    <h3 id="overview-ticket-types-title" className="text-base font-medium text-[var(--tbx-ink)]">
                      {t.ticketTypes}
                    </h3>
                    <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">{t.ticketTypesHint}</p>
                  </div>
                  <span className="text-xs text-[var(--tbx-text-secondary)]">{ticketTypes.length}</span>
                </div>
                {ticketTypes.length === 0 ? (
                  <p className="px-5 py-8 text-center text-sm text-[var(--tbx-text-secondary)]">{t.noTicketTypes}</p>
                ) : (
                  <>
                    <div
                      className="hidden overflow-x-auto sm:block"
                      role="region"
                      aria-label={t.ticketTypes}
                      tabIndex={0}
                    >
                      <table className="w-full min-w-[760px] border-collapse text-left text-xs">
                        <caption className="sr-only">{t.ticketTypesHint}</caption>
                        <thead>
                          <tr className="bg-[var(--tbx-bg)] text-[var(--tbx-text-secondary)]">
                            <th scope="col" className="px-4 py-3 font-medium">
                              {t.ticketType}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-medium">
                              {t.price}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-medium">
                              {t.capacityLabel}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-medium">
                              {t.inventorySold}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-medium">
                              {t.held}
                            </th>
                            <th scope="col" className="px-3 py-3 text-right font-medium">
                              {t.available}
                            </th>
                            <th scope="col" className="px-4 py-3 text-right font-medium">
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
                            const inventory = inventoryByType.get(`${ticketType.showId}:${ticketType.id}`);
                            return (
                              <tr
                                key={`${ticketType.showId}-${ticketType.id}`}
                                className="border-t border-[var(--tbx-border)]"
                              >
                                <th scope="row" className="px-4 py-3 font-medium text-[var(--tbx-ink)]">
                                  <span className="block">{ticketType.name}</span>
                                  <span className="mt-1 block text-[11px] font-normal text-[var(--tbx-text-secondary)]">
                                    {showDates.has(ticketType.showId)
                                      ? formatDateTime(
                                          showDates.get(ticketType.showId)!,
                                          locale,
                                          clockMode
                                        )
                                      : ''}
                                  </span>
                                </th>
                                <td className="whitespace-nowrap px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                                  {formatTicketPrice(ticketType.price, currency, locale)}
                                </td>
                                <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                                  {formatCount(ticketType.capacity, locale)}
                                </td>
                                <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.inventorySold ?? 0, locale) : '—'}
                                </td>
                                <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.held ?? 0, locale) : '—'}
                                </td>
                                <td className="px-3 py-3 text-right tabular-nums text-[var(--tbx-text-secondary)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.available ?? 0, locale) : '—'}
                                </td>
                                <td className="whitespace-nowrap px-4 py-3 text-right font-medium tabular-nums text-[var(--tbx-ink)]">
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
                        const inventory = inventoryByType.get(`${ticketType.showId}:${ticketType.id}`);
                        return (
                          <li
                            key={`${ticketType.showId}-${ticketType.id}`}
                            className="rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] p-3"
                          >
                            <h4 className="text-sm font-medium text-[var(--tbx-ink)]">{ticketType.name}</h4>
                            <p className="mt-1 text-xs text-[var(--tbx-text-secondary)]">
                              {showDates.has(ticketType.showId)
                                ? formatDateTime(
                                    showDates.get(ticketType.showId)!,
                                    locale,
                                    clockMode
                                  )
                                : ''}
                            </p>
                            {!inventory?.inventoryProvisioned && (
                              <p className="mt-1 text-xs text-amber-100">{t.inventoryPending}</p>
                            )}
                            <dl className="mt-3 grid grid-cols-2 gap-x-4 gap-y-2 text-xs">
                              <div>
                                <dt className="text-[var(--tbx-text-secondary)]">{t.price}</dt>
                                <dd className="mt-0.5 font-medium text-[var(--tbx-ink)]">
                                  {formatTicketPrice(ticketType.price, currency, locale)}
                                </dd>
                              </div>
                              <div>
                                <dt className="text-[var(--tbx-text-secondary)]">{t.inventorySold}</dt>
                                <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.inventorySold ?? 0, locale) : '—'}
                                </dd>
                              </div>
                              <div>
                                <dt className="text-[var(--tbx-text-secondary)]">{t.held}</dt>
                                <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.held ?? 0, locale) : '—'}
                                </dd>
                              </div>
                              <div>
                                <dt className="text-[var(--tbx-text-secondary)]">{t.available}</dt>
                                <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                                  {inventory?.inventoryProvisioned ? formatCount(inventory.available ?? 0, locale) : '—'}
                                </dd>
                              </div>
                              <div>
                                <dt className="text-[var(--tbx-text-secondary)]">{t.capacityLabel}</dt>
                                <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
                                  {formatCount(ticketType.capacity, locale)}
                                </dd>
                              </div>
                              <div className="col-span-2">
                                <dt className="text-[var(--tbx-text-secondary)]">{t.ticketGross}</dt>
                                <dd className="mt-0.5 font-medium tabular-nums text-[var(--tbx-ink)]">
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

            <p className="text-xs leading-relaxed text-[var(--tbx-text-secondary)]">{t.definitions}</p>
          </div>
        )}
      </WorkspaceState>
      {data && loading && (
        <p className="mt-3 text-xs text-[var(--tbx-text-secondary)]" role="status">
          {t.refreshing}
        </p>
      )}
      {data && error && (
        <p className="mt-3 text-xs text-amber-200" role="alert">
          {error}{' '}
          <button type="button" onClick={() => void load()} className="font-medium underline">
            {t.retry}
          </button>
        </p>
      )}
    </EventWorkspace>
  );
}
