import { useEffect, useMemo, useState } from 'react';
import { formatEventStart, zoneLabel } from '../shared/eventTime';
import {
  Armchair,
  Ban,
  Copy,
  ExternalLink,
  Pencil,
  Plus,
  Send,
} from 'lucide-react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { rememberEventsListSearch } from './eventsListReturn';
import { useOrganizerEvents } from './useOrganizerEvents';
import type { EventStatusLabel, OrganizerEventDisplay } from './useOrganizerEvents';
import { useAuth } from '../shared/auth';
import type { OrganizerEventFacets, OrganizerEventSort, OrganizerEventStatusFilter, VenueDto } from '../shared/catalogApi';
import OrganizerLayout from './OrganizerLayout';
import { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import { catalogApi } from '../shared/catalogApi';
import { objectApi } from '../shared/objectApi';
import { useToast } from '../components/ui/Toast';
import { Dialog, DialogContent } from '../components/arc/dialog/dialog';
import { Textarea } from '../components/arc/textarea/textarea';
import { Checkbox } from '../components/arc/checkbox/checkbox';
import { ApiError } from '../shared/apiTypes';
import type { BadgeTone } from '../components/arc/badge/badge';
import { WorkspacePagination } from './EventWorkspace';
import { OcButton, PageHeader, PrefixSelect, RowMenu, SearchField, StateBlock, StatusBadge, UnderlineTabs } from './ui';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerCancelPreview, OrganizerPortfolioEvent } from '../shared/organizerApi';
import { formatCompactAmount, formatMinor, fromMinor } from '../shared/money';

// ============================================================
// Types
// ============================================================

export type EventTab = OrganizerEventStatusFilter;

export interface MyEventsFilters {
  tab: EventTab;
  keyword: string;
  page: number;
  /** Khoảng thời gian diễn: một trong TIME_RANGES. */
  time: TimeRange;
  /** Id địa điểm; rỗng = mọi địa điểm. */
  venue: string;
  sort: SortKey;
}

type TimeRange = 'all' | 'next7' | 'next30' | 'month' | 'past30';
type SortKey = OrganizerEventSort;

const TIME_RANGES: { key: TimeRange; label: string }[] = [
  { key: 'all', label: 'Mọi thời điểm' },
  { key: 'next7', label: '7 ngày tới' },
  { key: 'next30', label: '30 ngày tới' },
  { key: 'month', label: 'Tháng này' },
  { key: 'past30', label: '30 ngày qua' },
];

const SORTS: { key: SortKey; label: string }[] = [
  { key: 'created_desc', label: 'Mới tạo gần đây' },
  { key: 'start_asc', label: 'Ngày diễn sớm nhất' },
  { key: 'start_desc', label: 'Ngày diễn muộn nhất' },
  { key: 'title_asc', label: 'Tên A–Z' },
];

/** Khoảng [from, to) theo giờ máy người xem, gửi lên server dạng ISO UTC. */
function timeRangeBounds(range: TimeRange, now = new Date()): { from?: string; to?: string } {
  const day = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const addDays = (date: Date, days: number) => new Date(date.getFullYear(), date.getMonth(), date.getDate() + days);
  switch (range) {
    case 'next7': return { from: now.toISOString(), to: addDays(day, 8).toISOString() };
    case 'next30': return { from: now.toISOString(), to: addDays(day, 31).toISOString() };
    case 'month': return { from: new Date(now.getFullYear(), now.getMonth(), 1).toISOString(), to: new Date(now.getFullYear(), now.getMonth() + 1, 1).toISOString() };
    case 'past30': return { from: addDays(day, -30).toISOString(), to: now.toISOString() };
    default: return {};
  }
}

/** Khóa tab → khóa facet của server (onsale → onSale). */
function facetCount(facets: OrganizerEventFacets | null | undefined, key: EventTab): number | undefined {
  if (!facets) return undefined;
  if (key === 'onsale') return facets.onSale;
  if (key === 'live') return facets.live;
  return facets[key as keyof OrganizerEventFacets];
}

export interface MyEventsPageProps {
  onCreateEvent?: () => void;
  onNavigate?: (item: OrganizerNavItem) => void;
  onNavigateAccount?: () => void;
  onLogout?: () => void;
  /** Callback khi click "Chỉnh sửa" → mở wizard edit */
  onEditEvent?: (event: OrganizerEventDisplay) => void;
  /** Callback khi click "Sơ đồ ghế" → mở map editor */
  onSetupSeats?: (event: OrganizerEventDisplay) => void;
}

/**
 * My Events page — reads auth + navigate from react-router directly.
 * "Chỉnh sửa" navigates to /edit/:id.
 *
 * Lọc và phân trang chạy ở SERVER (`GET /api/catalog/events/mine?status=&q=&page=`): trang này
 * không tải toàn bộ sự kiện về rồi tự lọc, nên `totalCount` hiển thị là số thật của server.
 */

const TABS: { key: EventTab; label: string }[] = [
  { key: 'all', label: 'Tất cả' },
  { key: 'onsale', label: 'Đang mở bán' },
  { key: 'live', label: 'Đang diễn' },
  { key: 'past', label: 'Đã qua' },
  { key: 'pending', label: 'Chờ duyệt' },
  { key: 'draft', label: 'Nháp' },
  // Trạng thái riêng: sự kiện đã hủy không phải "đã qua" (xem useOrganizerEvents.mapStatus).
  { key: 'cancelled', label: 'Đã hủy' },
];

const PAGE_SIZE = 5;

const STATUS_LABELS: Record<EventStatusLabel, string> = {
  upcoming: 'Đang mở bán',
  live: 'Đang diễn',
  past: 'Đã qua',
  pending: 'Chờ duyệt',
  draft: 'Nháp',
  cancelled: 'Đã hủy',
};

// ============================================================
// Helpers
// ============================================================

const STATUS_TONES: Record<EventStatusLabel, BadgeTone> = {
  upcoming: 'success',
  live: 'info',
  past: 'neutral',
  pending: 'warning',
  draft: 'info',
  cancelled: 'danger',
};


// ============================================================
// Sub-components
// ============================================================

/** Vé đã phát hành / sức chứa, kèm doanh thu thuần. Số lấy từ `/mine/metrics`, không ước lượng. */
function SalesCell({ metrics }: { metrics?: OrganizerPortfolioEvent }) {
  if (!metrics) return <p className="col-start-2 text-[13px] text-[var(--tbx-muted)] md:col-start-auto md:text-right" aria-label="Chưa có số liệu bán">—</p>;
  const capacity = metrics.capacity ?? 0;
  const ratio = capacity > 0 ? Math.min(1, metrics.ticketsIssued / capacity) : 0;
  return (
    <div className="col-start-2 min-w-0 md:col-start-auto md:text-right">
      <p className="oc-mono text-[13px] text-[var(--tbx-ink)]">
        {metrics.ticketsIssued.toLocaleString('vi-VN')}
        <span className="text-[var(--tbx-muted)]"> / {capacity > 0 ? capacity.toLocaleString('vi-VN') : '—'}</span>
      </p>
      <div className="mt-1.5 h-1 w-full overflow-hidden rounded-full bg-[var(--tbx-surface-muted)] md:ml-auto md:w-36" aria-hidden="true">
        <div className="h-full rounded-full bg-[var(--tbx-accent)]" style={{ width: `${Math.round(ratio * 100)}%` }} />
      </div>
    </div>
  );
}

/** Doanh thu ròng (sau hoàn) của sự kiện, cột riêng như design A. */
function RevenueCell({ metrics }: { metrics?: OrganizerPortfolioEvent }) {
  if (!metrics) return <p className="hidden text-right text-[13px] text-[var(--tbx-muted)] md:block" aria-label="Chưa có doanh thu">—</p>;
  const locale = metrics.currency === 'VND' ? 'vi-VN' : 'en-US';
  return (
    <p className="oc-mono col-start-2 text-[13px] text-[var(--tbx-ink)] md:col-start-auto md:text-right">
      <span className="text-[var(--tbx-muted)] md:hidden">Doanh thu ròng: </span>
      {formatCompactAmount(fromMinor(metrics.netRevenueMinor, metrics.currency), metrics.currency, locale)}
    </p>
  );
}

function EventRow({
  event,
  onEditEvent,
  onSetupSeats,
  onSubmitEvent,
  onCancelEvent,
  onDuplicateEvent,
  duplicating,
  eventHref,
  canEdit,
  metrics,
}: {
  event: OrganizerEventDisplay;
  /** undefined = đang tải hoặc không có quyền báo cáo; ô hiện gạch ngang thay vì số giả. */
  metrics?: OrganizerPortfolioEvent;
  onEditEvent?: (event: OrganizerEventDisplay) => void;
  onSetupSeats?: (event: OrganizerEventDisplay) => void;
  onSubmitEvent?: (event: OrganizerEventDisplay) => void;
  onCancelEvent?: (event: OrganizerEventDisplay) => void;
  onDuplicateEvent?: (event: OrganizerEventDisplay) => void;
  duplicating: boolean;
  /** Mục đầu tiên của sự kiện mà người dùng được mở; không có quyền mục nào thì tên không là liên kết. */
  eventHref?: string;
  canEdit: boolean;
}) {
  // "Chỉnh sửa" chỉ có nghĩa khi event còn sửa được: Draft (sửa toàn bộ) hoặc PendingReview
  // (chỉ sửa capacity/liên kết sơ đồ). Event đã phát hành / đã qua / đã hủy mở ra chỉ là
  // form khoá toàn bộ, nên ẩn hẳn thay vì dẫn người dùng vào ngõ cụt.
  const editable = canEdit && (event.status === 'draft' || event.status === 'pending');
  const isPublic = event.status === 'upcoming' || event.status === 'live' || event.status === 'past';
  const cancellable = event.status !== 'cancelled' && event.status !== 'past';
  // Design A: các thao tác gom vào menu "⋮". Vào quản lý một sự kiện thì bấm tên sự kiện —
  // không còn nút tắt nhảy sang trang cấp tổ chức đã lọc sẵn.
  const menuItems = [
    ...(editable && onEditEvent ? [{ key: 'edit', label: 'Chỉnh sửa sự kiện', icon: <Pencil className="h-4 w-4" />, onSelect: () => onEditEvent(event) }] : []),
    ...(onSetupSeats && event.mode !== 1 ? [{ key: 'seats', label: 'Sơ đồ chỗ ngồi', icon: <Armchair className="h-4 w-4" />, onSelect: () => onSetupSeats(event) }] : []),
    ...(isPublic ? [{ key: 'public', label: 'Xem trang công khai', icon: <ExternalLink className="h-4 w-4" />, onSelect: () => { window.open(`/event/${encodeURIComponent(event.id)}`, '_blank', 'noopener'); } }] : []),
    ...(onDuplicateEvent ? [{ key: 'duplicate', label: duplicating ? 'Đang tạo bản sao…' : 'Nhân bản', icon: <Copy className="h-4 w-4" />, disabled: duplicating, onSelect: () => onDuplicateEvent(event) }] : []),
    ...(event.status === 'draft' && onSubmitEvent ? [{ key: 'submit', label: 'Gửi duyệt', icon: <Send className="h-4 w-4" />, onSelect: () => onSubmitEvent(event) }] : []),
    ...(cancellable && onCancelEvent ? [{ key: 'cancel', label: 'Hủy sự kiện', icon: <Ban className="h-4 w-4" />, danger: true, onSelect: () => onCancelEvent(event) }] : []),
  ];

  return (
    <li className="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-4 gap-y-3 border-t border-[var(--tbx-border)] px-4 py-3 first:border-t-0 transition-colors hover:bg-[var(--tbx-surface-elevated)] md:grid-cols-[64px_minmax(0,1fr)_180px_130px_160px_120px_40px]">
      <div className="h-10 w-16 overflow-hidden rounded-md bg-[var(--tbx-surface-muted)]">
        {event.bannerMediaId && <ScopedMediaImage mediaId={event.bannerMediaId} alt="" className="h-full w-full object-cover" />}
      </div>

      <div className="min-w-0">
        <h3 className="truncate text-sm font-semibold text-[var(--tbx-ink)]" title={event.title}>
          {eventHref ? <Link to={eventHref} className="hover:underline focus-visible:underline">{event.title}</Link> : event.title}
        </h3>
        <p className="mt-0.5 truncate text-xs text-[var(--tbx-muted)]">
          {event.venueName
            ? [event.venueName, event.venueAddress].filter(Boolean).join(' · ')
            : event.mode === 1 ? 'Sự kiện trực tuyến' : 'Địa điểm sẽ cập nhật'}
        </p>
      </div>

      <div className="col-start-2 md:col-start-auto">
        <p className="oc-mono text-[13px] text-[var(--tbx-ink)]">{formatEventStart(event.startAt, event.timeZone)}</p>
        <p className="mt-0.5 text-xs text-[var(--tbx-muted)]">{Math.max(event.shows?.length ?? 0, 1)} suất{event.timeZone ? ` · ${zoneLabel(event.timeZone, event.startAt)}` : ''}</p>
      </div>

      <div className="col-start-2 md:col-start-auto">
        <StatusBadge tone={STATUS_TONES[event.status]}>{STATUS_LABELS[event.status]}</StatusBadge>
      </div>

      <SalesCell metrics={metrics} />
      <RevenueCell metrics={metrics} />

      <div className="col-span-2 flex items-center justify-end md:col-span-1">
        <RowMenu label={`Thao tác khác cho ${event.title}`} items={menuItems} />
      </div>
    </li>
  );
}

export interface CancelEventOptions {
  notifyBuyers: boolean;
  expectedUpdatedAt?: string;
}

/**
 * Hủy sự kiện có xem trước: tải số đơn đã trả, vé đã phát hành và tổng tiền sẽ hoàn từ server
 * trước khi cho bấm hủy. Gửi kèm `version` của số liệu đó; nếu sự kiện đổi trong lúc người dùng
 * đọc (409), số liệu được tải lại thay vì hủy trên thông tin cũ.
 */
function CancelEventDialog({ event, onClose, onConfirm }: {
  event: OrganizerEventDisplay | null;
  onClose: () => void;
  onConfirm: (event: OrganizerEventDisplay, reason: string, options: CancelEventOptions) => Promise<'done' | 'stale' | 'failed'>;
}) {
  const [reason, setReason] = useState('');
  const [notifyBuyers, setNotifyBuyers] = useState(true);
  const [busy, setBusy] = useState(false);
  const [preview, setPreview] = useState<OrganizerCancelPreview | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [staleNotice, setStaleNotice] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const trimmed = reason.trim();
  const eventId = event?.id;

  useEffect(() => {
    if (!eventId) return;
    const controller = new AbortController();
    setPreview(null);
    setPreviewError(null);
    organizerApi.getCancelPreview(eventId, controller.signal)
      .then(setPreview)
      .catch((err: unknown) => {
        if (!controller.signal.aborted) setPreviewError(err instanceof Error ? err.message : 'Không tải được số liệu trước khi hủy.');
      });
    return () => controller.abort();
  }, [eventId, reloadKey]);

  const reset = () => { setReason(''); setNotifyBuyers(true); setStaleNotice(false); };
  const close = () => { if (busy) return; reset(); onClose(); };
  const locale = preview?.currency === 'VND' ? 'vi-VN' : 'en-US';
  const ready = preview !== null && preview.canCancel;

  return (
    <Dialog open={event !== null} onOpenChange={(open) => { if (!open) close(); }}>
      <DialogContent title="Hủy sự kiện?" description={event ? `“${event.title}” sẽ ngừng bán ngay. Thao tác này không hoàn tác được.` : undefined}>
        <form
          className="mt-4 space-y-4"
          onSubmit={async (formEvent) => {
            formEvent.preventDefault();
            if (!event || !ready || trimmed.length < 5) return;
            setBusy(true);
            try {
              const result = await onConfirm(event, trimmed, { notifyBuyers, expectedUpdatedAt: preview.version });
              if (result === 'done') reset();
              if (result === 'stale') { setStaleNotice(true); setReloadKey((key) => key + 1); }
            } finally { setBusy(false); }
          }}
        >
          <section aria-label="Tác động khi hủy" className="rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] p-3">
            {previewError ? (
              <div className="flex items-center justify-between gap-3 text-[13px] text-[var(--tbx-danger)]">
                <span>{previewError}</span>
                <OcButton type="button" size="sm" variant="secondary" onClick={() => setReloadKey((key) => key + 1)}>Thử lại</OcButton>
              </div>
            ) : !preview ? (
              <p className="text-[13px] text-[var(--tbx-muted)]">Đang tính số đơn và tiền hoàn…</p>
            ) : (
              <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-[13px]">
                <dt className="text-[var(--tbx-muted)]">Đơn đã thanh toán</dt>
                <dd className="oc-mono text-right text-[var(--tbx-ink)]">{preview.paidOrders.toLocaleString('vi-VN')}</dd>
                <dt className="text-[var(--tbx-muted)]">Vé đã phát hành</dt>
                <dd className="oc-mono text-right text-[var(--tbx-ink)]">{preview.ticketsIssued.toLocaleString('vi-VN')}</dd>
                <dt className="text-[var(--tbx-muted)]">Tiền sẽ hoàn cho người mua</dt>
                <dd className="oc-mono text-right text-[var(--tbx-ink)]">{formatMinor(preview.refundTotalMinor, preview.currency, locale)}</dd>
                {preview.pendingPaymentOrders > 0 && (
                  <p className="col-span-2 text-xs text-[var(--tbx-text-secondary)]">
                    {preview.pendingPaymentOrders.toLocaleString('vi-VN')} đơn đang chờ thanh toán; nếu khách vẫn trả sau khi hủy, khoản đó được hoàn tự động.
                  </p>
                )}
              </dl>
            )}
            {preview && !preview.canCancel && <p className="mt-2 text-[13px] text-[var(--tbx-danger)]">Sự kiện ở trạng thái này không hủy được nữa.</p>}
          </section>
          {staleNotice && (
            <p role="status" className="text-[13px] text-[var(--tbx-warning)]">Sự kiện vừa thay đổi. Số liệu đã được tải lại, hãy kiểm tra rồi xác nhận lần nữa.</p>
          )}
          <Textarea label="Lý do hủy" description="Gửi trong thư cho người mua và lưu vào nhật ký. Tối thiểu 5 ký tự." value={reason} onChange={(e) => setReason(e.target.value)} rows={3} maxLength={1000} required />
          <Checkbox
            label="Gửi email báo hủy cho người mua"
            description="Bỏ chọn nếu bạn tự thông báo. Hoàn tiền vẫn chạy dù không gửi thư."
            checked={notifyBuyers}
            onCheckedChange={(value) => setNotifyBuyers(value === true)}
          />
          <div className="flex justify-end gap-2">
            <OcButton type="button" variant="ghost" onClick={close} disabled={busy}>Giữ sự kiện</OcButton>
            <OcButton type="submit" variant="danger" loading={busy} disabled={!ready || trimmed.length < 5}>Hủy sự kiện</OcButton>
          </div>
        </form>
      </DialogContent>
    </Dialog>
  );
}

// ============================================================
// Main Page
// ============================================================

export default function MyEventsPage({
  onCreateEvent,
  onNavigate,
  onNavigateAccount,
  onLogout,
  onEditEvent,
  onSetupSeats,
}: MyEventsPageProps) {
  const navigate = useNavigate();
  const { logout: authLogout, hasPermission } = useAuth();
  const toast = useToast();
  const canRead = hasPermission('catalog.events.read.own');
  const canCreate = hasPermission('catalog.events.create');
  const canPublish = hasPermission('catalog.events.publish');
  const canCancel = hasPermission('catalog.events.cancel');
  const canUpdate = hasPermission('catalog.events.update');
  const canReadReports = hasPermission('catalog.events.reports.read');
  const canReadAttendees = hasPermission('catalog.events.attendees.read');
  // Bộ lọc nằm trên URL để quay lại từ một sự kiện vẫn đúng danh sách đang xem.
  const [searchParams, setSearchParams] = useSearchParams();
  const [filters, setFilters] = useState<MyEventsFilters>(() => {
    const tab = searchParams.get('tab');
    const page = Number(searchParams.get('page'));
    const time = searchParams.get('time');
    const sort = searchParams.get('sort');
    return {
      tab: TABS.some((item) => item.key === tab) ? tab as EventTab : 'all',
      keyword: searchParams.get('q') ?? '',
      page: Number.isInteger(page) && page > 1 ? page : 1,
      time: TIME_RANGES.some((item) => item.key === time) ? time as TimeRange : 'all',
      venue: searchParams.get('venue') ?? '',
      sort: SORTS.some((item) => item.key === sort) ? sort as SortKey : 'created_desc',
    };
  });
  useEffect(() => {
    const next = new URLSearchParams();
    if (filters.tab !== 'all') next.set('tab', filters.tab);
    if (filters.keyword) next.set('q', filters.keyword);
    if (filters.time !== 'all') next.set('time', filters.time);
    if (filters.venue) next.set('venue', filters.venue);
    if (filters.sort !== 'created_desc') next.set('sort', filters.sort);
    if (filters.page > 1) next.set('page', String(filters.page));
    const search = next.toString();
    rememberEventsListSearch(search ? `?${search}` : '');
    setSearchParams(next, { replace: true });
  }, [filters, setSearchParams]);
  const [duplicatingEventId, setDuplicatingEventId] = useState<string | null>(null);
  const [cancelTarget, setCancelTarget] = useState<OrganizerEventDisplay | null>(null);
  // Địa điểm cho bộ lọc: chỉ các địa điểm của tổ chức; lỗi tải chỉ ẩn bộ lọc này.
  const [venues, setVenues] = useState<VenueDto[]>([]);
  useEffect(() => {
    if (!canRead) return;
    const controller = new AbortController();
    void Promise.resolve()
      .then(() => catalogApi.getMyVenues?.(controller.signal))
      .then((items) => { if (!controller.signal.aborted && Array.isArray(items)) setVenues(items); })
      .catch(() => undefined);
    return () => controller.abort();
  }, [canRead]);
  // Ghim mốc "bây giờ" theo lựa chọn để không tạo request mới ở mỗi lần render.
  const bounds = useMemo(() => timeRangeBounds(filters.time), [filters.time]);

  // Lọc/phân trang gửi lên server; `page` luôn được ép về 1 khi đổi tab hoặc từ khóa.
  const {
    events,
    totalCount,
    pageNumber,
    totalPages,
    loading,
    error,
    reload,
    facets,
  } = useOrganizerEvents({
    enabled: canRead,
    status: filters.tab,
    keyword: filters.keyword,
    page: filters.page,
    pageSize: PAGE_SIZE,
    includeFacets: true,
    from: bounds.from,
    to: bounds.to,
    venueId: filters.venue || undefined,
    sort: filters.sort === 'created_desc' ? undefined : filters.sort,
  });

  // Chỉ số bán của đúng các dòng đang hiện; thiếu quyền báo cáo thì không gọi và cột hiện "—".
  const [metrics, setMetrics] = useState<Map<string, OrganizerPortfolioEvent>>(new Map());
  const eventIdsKey = events.map((event) => event.id).join(',');
  useEffect(() => {
    if (!canReadReports || !eventIdsKey) { setMetrics(new Map()); return; }
    const controller = new AbortController();
    organizerApi.getEventMetrics(eventIdsKey.split(','), controller.signal)
      .then((rows) => setMetrics(new Map(rows.map((row) => [row.eventId, row]))))
      .catch(() => { if (!controller.signal.aborted) setMetrics(new Map()); });
    return () => controller.abort();
  }, [canReadReports, eventIdsKey]);

  // Đếm trên chính trang đang hiện — banner phải mô tả được thứ người dùng nhìn thấy.
  const pendingCount = events.filter((event) => event.status === 'pending').length;

  // Defaults wired to react-router when the props aren't provided
  const defaultCreate = () => navigate('/create');
  const defaultNavigateAccount = () => navigate('/admin');
  const defaultLogout = () => { void authLogout().then(() => navigate('/')); };
  const defaultEditEvent = (event: OrganizerEventDisplay) => navigate(`/edit/${event.id}`);
  // "Sơ đồ ghế" → map editor của sự kiện (trang editor tự xử lý khi event
  // online/chưa có venue bằng thông báo thân thiện)
  const defaultSetupSeats = (event: OrganizerEventDisplay) =>
    navigate(`/my-events/${event.id}/map`);

  // Bấm tên sự kiện mở mục đầu tiên người dùng được xem trong sự kiện đó (Tầng 2).
  const eventHref = (event: OrganizerEventDisplay) => canReadReports
    ? `/my-events/${encodeURIComponent(event.id)}`
    : canReadAttendees ? `/my-events/${encodeURIComponent(event.id)}/attendees` : undefined;

  const handleCreateEvent = onCreateEvent ?? defaultCreate;
  const handleNavigateAccount = onNavigateAccount ?? defaultNavigateAccount;
  const handleLogout = onLogout ?? defaultLogout;
  const handleEditEvent = onEditEvent ?? defaultEditEvent;
  const handleSetupSeats = onSetupSeats ?? defaultSetupSeats;

  const submitEvent = async (event: OrganizerEventDisplay) => {
    try {
      if (!canPublish) return;
      await catalogApi.submitEvent(event.id);
      await reload();
      toast.success('Đã gửi sự kiện, đang chờ quản trị viên phê duyệt.');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Gửi duyệt sự kiện thất bại.');
    }
  };

  const duplicateEvent = async (event: OrganizerEventDisplay) => {
    if (!canCreate || duplicatingEventId) return;
    setDuplicatingEventId(event.id);
    try {
      const duplicate = await objectApi.duplicate('events', event.id);
      toast.success('Đã tạo bản nháp. Hãy chọn lại banner, logo ban tổ chức và ảnh hạng vé nếu cần.');
      navigate(`/edit/${duplicate.id}`);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Nhân bản sự kiện thất bại.');
    } finally {
      setDuplicatingEventId(null);
    }
  };

  const cancelEvent = async (event: OrganizerEventDisplay, reason: string, options: CancelEventOptions) => {
    if (!canCancel) return 'failed' as const;
    try {
      await catalogApi.cancelEvent(event.id, reason, options);
      setCancelTarget(null);
      await reload();
      toast.success(options.notifyBuyers
        ? 'Đã hủy sự kiện. Người mua sẽ nhận email và được hoàn tiền.'
        : 'Đã hủy sự kiện. Hoàn tiền đang chạy; không gửi email cho người mua.');
      return 'done' as const;
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) return 'stale' as const;
      toast.error(err instanceof Error ? err.message : 'Hủy sự kiện thất bại.');
      return 'failed' as const;
    }
  };

  const setTab = (tab: EventTab) => setFilters((f) => ({ ...f, tab, page: 1 }));
  const setKeyword = (keyword: string) => setFilters((f) => ({ ...f, keyword, page: 1 }));
  const setPage = (page: number) => setFilters((f) => ({ ...f, page }));
  const setFilter = (patch: Partial<MyEventsFilters>) => setFilters((f) => ({ ...f, ...patch, page: 1 }));

  const handleSidebarNav = (item: OrganizerNavItem) => {
    if (item === 'events') {
      // Đã ở danh sách sự kiện, reload
      void reload();
      return;
    }
    if (item === 'overview') {
      navigate('/my-events/overview');
      return;
    }
    if (onNavigate) onNavigate(item);
    else navigate(ORGANIZER_NAV_ROUTES[item]);
  };

  return (
    <OrganizerLayout
      activeItem="events"
      title={<span className="font-medium text-[var(--tbx-ink)]">Sự kiện</span>}
      onCreateEvent={canCreate ? handleCreateEvent : undefined}
      onNavigate={handleSidebarNav}
      onNavigateAccount={handleNavigateAccount}
      onLogout={handleLogout}
    >
      <div className="mx-auto max-w-[1200px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader
          title="Sự kiện"
          description={<span aria-live="polite">{loading ? 'Đang tải…' : [
            `${(facets?.all ?? totalCount).toLocaleString('vi-VN')} sự kiện`,
            facets?.onSale ? `${facets.onSale.toLocaleString('vi-VN')} đang mở bán` : null,
            facets?.live ? `${facets.live.toLocaleString('vi-VN')} đang diễn` : null,
            facets?.pending ? `${facets.pending.toLocaleString('vi-VN')} chờ duyệt` : null,
          ].filter(Boolean).join(' · ')}</span>}
        />

        <UnderlineTabs
          label="Lọc theo trạng thái"
          active={filters.tab}
          items={TABS.map(({ key, label }) => ({ key, label, count: facetCount(facets, key), onSelect: () => setTab(key) }))}
        />

        {/* Lọc chạy ngay khi gõ (debounce 350ms). Không có nút "Tìm kiếm": một nút submit
            chỉ preventDefault là nút bấm không phản hồi. */}
        <div className="flex flex-wrap items-center gap-2.5">
          <SearchField
            label="Tìm kiếm sự kiện"
            id="organizer-event-search"
            value={filters.keyword}
            onChange={(e) => setKeyword(e.target.value)}
            placeholder="Tên sự kiện, lọc ngay khi bạn nhập"
            className="w-full sm:w-80"
          />
          <PrefixSelect prefix="Thời gian" aria-label="Lọc theo thời gian diễn" value={filters.time} onChange={(e) => setFilter({ time: e.target.value as TimeRange })}>
            {TIME_RANGES.map((item) => <option key={item.key} value={item.key}>{item.label}</option>)}
          </PrefixSelect>
          {venues.length > 0 && (
            <PrefixSelect prefix="Địa điểm" aria-label="Lọc theo địa điểm" value={filters.venue} onChange={(e) => setFilter({ venue: e.target.value })}>
              <option value="">Tất cả</option>
              {venues.map((venue) => <option key={venue.id} value={venue.id}>{venue.name}</option>)}
            </PrefixSelect>
          )}
          <PrefixSelect prefix="Sắp xếp" aria-label="Sắp xếp sự kiện" value={filters.sort} onChange={(e) => setFilter({ sort: e.target.value as SortKey })} className="sm:ml-auto">
            {SORTS.map((item) => <option key={item.key} value={item.key}>{item.label}</option>)}
          </PrefixSelect>
        </div>

        {/* Cảnh báo duyệt — CHỈ hiện khi trang hiện tại thực sự có sự kiện chờ duyệt.
            Đếm trên chính các dòng server đã trả về, không suy đoán. */}
        {!loading && !error && pendingCount > 0 && (
          <p className="rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-4 py-3 text-[13px] text-[var(--tbx-text-secondary)]">
            <span className="mr-2 inline-block h-1.5 w-1.5 rounded-full bg-[var(--tbx-warning)] align-middle" aria-hidden="true" />
            {pendingCount} sự kiện trong danh sách này đang chờ duyệt và chưa hiển thị công khai.
          </p>
        )}

        {loading ? (
          <StateBlock kind="loading" title="Đang tải sự kiện…" />
        ) : error ? (
          <StateBlock kind="error" title={error} action={<OcButton size="sm" onClick={reload}>Thử lại</OcButton>} />
        ) : events.length === 0 ? (
          <StateBlock
            kind="empty"
            title={filters.keyword ? `Không có sự kiện khớp “${filters.keyword}”` : 'Chưa có sự kiện ở mục này'}
            action={canCreate && !filters.keyword ? (
              <OcButton variant="primary" size="sm" onClick={handleCreateEvent}>Tạo sự kiện<Plus className="h-4 w-4" aria-hidden="true" /></OcButton>
            ) : undefined}
          />
        ) : (
          <div className="oc-panel overflow-hidden">
            <div className="hidden h-10 items-center gap-x-4 border-b border-[var(--tbx-border)] bg-[var(--tbx-surface-elevated)] px-4 text-[13px] text-[var(--tbx-muted)] md:grid md:grid-cols-[64px_minmax(0,1fr)_180px_130px_160px_120px_40px]" aria-hidden="true">
              <span />
              <span>Sự kiện</span>
              <span>Thời gian (giờ sự kiện)</span>
              <span>Trạng thái</span>
              <span className="text-right">Vé đã bán</span>
              <span className="text-right">Doanh thu ròng</span>
              <span />
            </div>
            <ul aria-label="Danh sách sự kiện">
              {events.map((event) => (
                <EventRow
                  key={event.id}
                  event={event}
                  onEditEvent={canUpdate ? handleEditEvent : undefined}
                  onSetupSeats={handleSetupSeats}
                  onSubmitEvent={canPublish ? submitEvent : undefined}
                  onCancelEvent={canCancel ? setCancelTarget : undefined}
                  onDuplicateEvent={canCreate ? duplicateEvent : undefined}
                  duplicating={duplicatingEventId === event.id}
                  eventHref={eventHref(event)}
                  canEdit={canUpdate}
                  metrics={metrics.get(event.id)}
                />
              ))}
            </ul>
          </div>
        )}

        {/* Phân trang theo totalPages của server; ẩn khi chỉ có một trang. */}
        {!loading && !error && totalPages > 1 && (
          <WorkspacePagination page={pageNumber} totalPages={totalPages} totalCount={totalCount} unit="sự kiện" pageSize={PAGE_SIZE} onChange={setPage} />
        )}
      </div>

      <CancelEventDialog event={cancelTarget} onClose={() => setCancelTarget(null)} onConfirm={cancelEvent} />
    </OrganizerLayout>
  );
}
