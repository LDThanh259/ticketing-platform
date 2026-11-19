import { useState } from 'react';
import {
  Armchair,
  Calendar,
  ChevronLeft,
  ChevronRight,
  ClipboardList,
  Copy,
  MapPin,
  Pencil,
  PieChart,
  Plus,
  Search,
  Ticket,
} from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useOrganizerEvents } from './useOrganizerEvents';
import type { EventStatusLabel, OrganizerEventDisplay } from './useOrganizerEvents';
import { useAuth } from '../shared/auth';
import { LoadingState } from '../components/ui/LoadingState';
import type { OrganizerEventStatusFilter } from '../shared/catalogApi';
import OrganizerLayout from './OrganizerLayout';
import { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import { catalogApi } from '../shared/catalogApi';
import { objectApi } from '../shared/objectApi';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';

// ============================================================
// Types
// ============================================================

export type EventTab = OrganizerEventStatusFilter;

export interface MyEventsFilters {
  tab: EventTab;
  keyword: string;
  page: number;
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
  { key: 'upcoming', label: 'Sắp tới' },
  { key: 'all', label: 'Tất cả' },
  { key: 'past', label: 'Đã qua' },
  { key: 'pending', label: 'Chờ duyệt' },
  { key: 'draft', label: 'Nháp' },
  // Trạng thái riêng: sự kiện đã hủy không phải "đã qua" (xem useOrganizerEvents.mapStatus).
  { key: 'cancelled', label: 'Đã hủy' },
];

const PAGE_SIZE = 5;

const STATUS_LABELS: Record<EventStatusLabel, string> = {
  upcoming: 'Sắp tới',
  past: 'Đã qua',
  pending: 'Chờ duyệt',
  draft: 'Nháp',
  cancelled: 'Đã hủy',
};

/** Quick action mở đúng mục quản lý và truyền filter sự kiện đang chọn. */
const QUICK_ACTION_ROUTES: Record<string, (eventId: string) => string> = {
  overview: (eventId) => `/my-events/overview?eventId=${encodeURIComponent(eventId)}`,
  tickets: (eventId) => `/my-events/tickets?eventId=${encodeURIComponent(eventId)}`,
  orders: (eventId) => `/my-events/orders?eventId=${encodeURIComponent(eventId)}`,
  reports: (eventId) => `/my-events/overview?eventId=${encodeURIComponent(eventId)}`,
};

const QUICK_ACTIONS: { key: string; label: string; icon: typeof PieChart }[] = [
  { key: 'overview', label: 'Tổng quan', icon: PieChart },
  { key: 'tickets', label: 'Vé & check-in', icon: Ticket },
  { key: 'orders', label: 'Đơn hàng', icon: ClipboardList },
  { key: 'seats', label: 'Sơ đồ ghế', icon: Armchair },
  { key: 'edit', label: 'Chỉnh sửa', icon: Pencil },
];

// ============================================================
// Helpers
// ============================================================

function formatEventDate(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const weekday = d.toLocaleDateString('vi-VN', { weekday: 'long' });
  const day = d.getDate();
  const month = d.toLocaleDateString('vi-VN', { month: 'long' });
  const year = d.getFullYear();
  const time = d.toLocaleTimeString('vi-VN', { hour: '2-digit', minute: '2-digit', hour12: false });
  return `${time}, ${weekday}, ${day} tháng ${String(month).replace(/^tháng\s+/i, '')} ${year}`;
}

// ============================================================
// Sub-components
// ============================================================

function StatusPill({ status }: { status: EventStatusLabel }) {
  const styles: Record<EventStatusLabel, string> = {
    upcoming: 'bg-[#22c55e]/10 text-[#22c55e]',
    past: 'bg-[#6b7280]/10 text-[#9ca3af]',
    pending: 'bg-[#f59e0b]/10 text-[#f59e0b]',
    draft: 'bg-[#3b82f6]/10 text-[#3b82f6]',
    cancelled: 'bg-[#ef4444]/10 text-[#f87171]',
  };
  return (
    <span className={`inline-flex items-center rounded-full px-2.5 py-0.5 text-[11px] font-bold ${styles[status]}`}>
      {STATUS_LABELS[status]}
    </span>
  );
}

function EventCard({
  event,
  onEditEvent,
  onSetupSeats,
  onSubmitEvent,
  onCancelEvent,
  onDuplicateEvent,
  duplicating,
  onQuickAction,
  canReadAttendees,
  canReadReports,
  canEdit,
}: {
  event: OrganizerEventDisplay;
  onEditEvent?: (event: OrganizerEventDisplay) => void;
  onSetupSeats?: (event: OrganizerEventDisplay) => void;
  onSubmitEvent?: (event: OrganizerEventDisplay) => void;
  onCancelEvent?: (event: OrganizerEventDisplay) => void;
  onDuplicateEvent?: (event: OrganizerEventDisplay) => void;
  duplicating: boolean;
  /** Điều hướng tới đúng mục quản lý, đã lọc theo sự kiện đang chọn. */
  onQuickAction: (event: OrganizerEventDisplay, key: string) => void;
  canReadAttendees: boolean;
  canReadReports: boolean;
  canEdit: boolean;
}) {
  const posterUrl = event.bannerMediaId;

  // Quyền quyết định nút nào có việc để làm. Nút không có quyền thì không render — thay vì
  // render rồi bấm không phản hồi.
  // "Chỉnh sửa" chỉ có nghĩa khi event còn sửa được: Draft (sửa toàn bộ) hoặc PendingReview
  // (chỉ sửa capacity/liên kết sơ đồ). Event đã phát hành / đã qua / đã hủy mở ra chỉ là
  // form khoá toàn bộ, nên ẩn hẳn thay vì dẫn người dùng vào ngõ cụt.
  const allowed = (key: string) => {
    if (key === 'edit') {
      return canEdit && (event.status === 'draft' || event.status === 'pending');
    }
    if (key === 'tickets') return canReadAttendees;
    if (key === 'overview' || key === 'orders') return canReadReports;
    return true;
  };

  const handleAction = (key: string) => {
    if (key === 'edit') {
      onEditEvent?.(event);
    } else if (key === 'seats') {
      onSetupSeats?.(event);
    } else {
      onQuickAction(event, key);
    }
  };

  return (
    <article className="overflow-hidden rounded-xl bg-[#2d323f] shadow-sm">
      <div className="flex flex-col gap-4 p-4 sm:flex-row">
        {/* Poster */}
        <div className="aspect-video w-full shrink-0 overflow-hidden rounded-lg bg-[#1c212b] sm:w-44">
          {posterUrl ? (
            <ScopedMediaImage
              mediaId={posterUrl}
              alt={event.title}
              className="h-full w-full object-cover"
            />
          ) : (
            <div className="flex h-full w-full items-center justify-center text-[32px]">🎟️</div>
          )}
        </div>

        {/* Info */}
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-2">
            <h3 className="text-[15px] font-bold text-white">{event.title}</h3>
            <StatusPill status={event.status} />
            {event.mode === 1 && (
              <span className="rounded-full bg-[#3b82f6]/10 px-2 py-0.5 text-[11px] font-bold text-[#60a5fa]">
                Online
              </span>
            )}
          </div>

          <div className="mt-2.5 flex items-center gap-1.5 text-xs text-[#22c55e]">
            <Calendar className="h-3.5 w-3.5 shrink-0" />
            <span className="font-medium">{formatEventDate(event.startAt)}</span>
          </div>

          <div className="mt-1.5 flex items-start gap-1.5 text-xs text-[#9ca3af]">
            <MapPin className="mt-0.5 h-3.5 w-3.5 shrink-0" />
            {event.venueName ? (
              <span className="leading-snug">
                <span className="font-semibold text-[#d1d5db]">{event.venueName}</span>
                {event.venueAddress && (
                  <span className="block text-[#9ca3af]">{event.venueAddress}</span>
                )}
              </span>
            ) : (
              <span className="font-medium">
                {event.mode === 1 ? 'Sự kiện trực tuyến (Online)' : 'Địa điểm sẽ cập nhật'}
              </span>
            )}
          </div>
        </div>
      </div>

      {/* Quick actions */}
      <div className="border-t border-[#1f2937]">
        <div className="flex flex-wrap items-stretch justify-center">
          {QUICK_ACTIONS.filter(({ key }) => allowed(key)).map(({ key, label, icon: Icon }) => (
            <button
              key={key}
              type="button"
              onClick={() => handleAction(key)}
              className="flex-1 min-w-[92px] flex-col items-center gap-1 px-2 py-3 text-[11px] font-semibold text-[#9ca3af] transition hover:bg-[#383e4d] hover:text-white"
            >
              <Icon className="h-4 w-4" />
              <span>{label}</span>
            </button>
          ))}
        </div>
        {(event.status === 'draft' || event.status === 'pending' || event.status === 'upcoming' || onDuplicateEvent) && (
          <div className="flex justify-end gap-2 border-t border-[#1f2937] px-4 py-2">
            {onDuplicateEvent && (
              <button
                type="button"
                onClick={() => onDuplicateEvent(event)}
                disabled={duplicating}
                aria-label={`Nhân bản ${event.title}`}
                className="inline-flex min-h-10 items-center gap-1.5 rounded-lg px-3 text-xs font-bold text-[#d1d5db] transition hover:bg-[#383e4d] hover:text-white disabled:cursor-wait disabled:opacity-60"
              >
                <Copy className="h-4 w-4" aria-hidden="true" />
                {duplicating ? 'Đang tạo bản sao…' : 'Nhân bản'}
              </button>
            )}
            {event.status === 'draft' && onSubmitEvent && (
              <button type="button" onClick={() => onSubmitEvent(event)} className="min-h-10 px-3 text-xs font-bold text-[#22c55e]">
                Gửi duyệt
              </button>
            )}
            {onCancelEvent && (
              <button type="button" onClick={() => onCancelEvent(event)} className="min-h-10 px-3 text-xs font-bold text-red-400">
                Hủy sự kiện
              </button>
            )}
          </div>
        )}
      </div>
    </article>
  );
}

function Pagination({
  page,
  totalPages,
  onChange,
}: {
  page: number;
  totalPages: number;
  onChange: (page: number) => void;
}) {
  if (totalPages <= 1) return null;
  return (
    <div className="flex items-center justify-end gap-1 pt-5">
      <button
        type="button"
        aria-label="Trang trước"
        disabled={page <= 1}
        onClick={() => onChange(page - 1)}
        className="grid h-8 w-8 place-items-center rounded-md border border-[#1f2937] text-[#9ca3af] transition hover:bg-[#1f2937] hover:text-white disabled:opacity-40 disabled:pointer-events-none"
      >
        <ChevronLeft className="h-4 w-4" />
      </button>
      {Array.from({ length: totalPages }, (_, i) => i + 1).map((p) => (
        <button
          key={p}
          type="button"
          onClick={() => onChange(p)}
          aria-current={p === page ? 'page' : undefined}
          className={`h-8 w-8 rounded-md text-xs font-bold transition ${
            p === page
              ? 'bg-[#22c55e] text-black'
              : 'border border-[#1f2937] text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
          }`}
        >
          {p}
        </button>
      ))}
      <button
        type="button"
        aria-label="Trang sau"
        disabled={page >= totalPages}
        onClick={() => onChange(page + 1)}
        className="grid h-8 w-8 place-items-center rounded-md border border-[#1f2937] text-[#9ca3af] transition hover:bg-[#1f2937] hover:text-white disabled:opacity-40 disabled:pointer-events-none"
      >
        <ChevronRight className="h-4 w-4" />
      </button>
    </div>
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
  const confirm = useConfirm();
  const { logout: authLogout, hasPermission } = useAuth();
  const toast = useToast();
  const canRead = hasPermission('catalog.events.read.own');
  const canCreate = hasPermission('catalog.events.create');
  const canPublish = hasPermission('catalog.events.publish');
  const canCancel = hasPermission('catalog.events.cancel');
  const canUpdate = hasPermission('catalog.events.update');
  const canReadReports = hasPermission('catalog.events.reports.read');
  const canReadAttendees = hasPermission('catalog.events.attendees.read');
  const [filters, setFilters] = useState<MyEventsFilters>({
    tab: 'all',
    keyword: '',
    page: 1,
  });
  const [duplicatingEventId, setDuplicatingEventId] = useState<string | null>(null);

  // Lọc/phân trang gửi lên server; `page` luôn được ép về 1 khi đổi tab hoặc từ khóa.
  const {
    events,
    totalCount,
    pageNumber,
    totalPages,
    loading,
    error,
    reload,
  } = useOrganizerEvents({
    enabled: canRead,
    status: filters.tab,
    keyword: filters.keyword,
    page: filters.page,
    pageSize: PAGE_SIZE,
  });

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

  // Mỗi quick action mở mục quản lý toàn cục với filter eventId đang chọn.
  const handleQuickAction = (event: OrganizerEventDisplay, key: string) => {
    navigate(QUICK_ACTION_ROUTES[key]?.(event.id) ?? '/my-events');
  };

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

  const cancelEvent = async (event: OrganizerEventDisplay) => {
    if (!(await confirm({
      title: 'Hủy sự kiện?',
      description: `Bạn có chắc chắn muốn hủy sự kiện “${event.title}”?`,
      confirmLabel: 'Hủy sự kiện',
      tone: 'danger',
    }))) return;
    try {
      if (!canCancel) return;
      await catalogApi.cancelEvent(event.id, 'Organizer cancelled event.');
      await reload();
      toast.success('Đã hủy sự kiện và đồng bộ trạng thái từ máy chủ.');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Hủy sự kiện thất bại.');
    }
  };

  const setTab = (tab: EventTab) => setFilters((f) => ({ ...f, tab, page: 1 }));
  const setKeyword = (keyword: string) => setFilters((f) => ({ ...f, keyword, page: 1 }));
  const setPage = (page: number) => setFilters((f) => ({ ...f, page }));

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
      title={
        <div className="flex items-center gap-3">
          <h1 className="text-lg font-black text-white">Sự kiện của tôi</h1>
          {filters.tab !== 'all' && (
            <span className="hidden rounded-full bg-[#22c55e]/10 px-2.5 py-0.5 text-[11px] font-bold text-[#22c55e] sm:inline-block">
              {STATUS_LABELS[filters.tab as EventStatusLabel]}
            </span>
          )}
        </div>
      }
      onCreateEvent={canCreate ? handleCreateEvent : undefined}
      onNavigate={handleSidebarNav}
      onNavigateAccount={handleNavigateAccount}
      onLogout={handleLogout}
    >
      <div className="mx-auto max-w-4xl px-5 py-6 sm:px-7">
        {/* Search + Tabs. Lọc chạy ngay khi gõ (debounce 350ms). Không có nút "Tìm kiếm":
            một nút submit chỉ preventDefault là nút bấm không phản hồi — đúng thứ ta
            không muốn có trên sản phẩm này. */}
          <section>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-[#9ca3af]" />
              <label htmlFor="organizer-event-search" className="sr-only">Tìm kiếm sự kiện</label>
              <input
                id="organizer-event-search"
                type="search"
                value={filters.keyword}
                onChange={(e) => setKeyword(e.target.value)}
                placeholder="Tìm theo tên sự kiện — lọc ngay khi bạn nhập"
                className="h-10 w-full rounded-lg border border-[#1f2937] bg-[#1c212b] pl-10 pr-3 text-sm text-white placeholder-[#9ca3af] outline-none transition focus:border-[#22c55e]"
              />
            </div>

          {/* Status tabs */}
          <div className="mt-4 flex flex-wrap items-center gap-1.5">
            {TABS.map(({ key, label }) => (
              <button
                key={key}
                type="button"
                onClick={() => setTab(key)}
                aria-pressed={filters.tab === key}
                className={`rounded-full px-3.5 py-1.5 text-xs font-bold transition ${
                  filters.tab === key
                    ? 'bg-[#22c55e] text-black'
                    : 'bg-[#1c212b] text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
                }`}
              >
                {label}
              </button>
            ))}
          </div>
        </section>

        {/* Cảnh báo duyệt — CHỈ hiện khi trang hiện tại thực sự có sự kiện chờ duyệt.
            Trước đây banner hiện vô điều kiện, nên khi đang xem tab "Sắp tới" người dùng
            thấy cảnh báo về sự kiện không hề xuất hiện trong danh sách — đọc xong tưởng
            mình đang bị chặn. Đếm trên chính các dòng server đã trả về, không suy đoán. */}
        {!loading && !error && events.some((event) => event.status === 'pending') && (
          <div className="mt-5 flex items-start gap-3 rounded-xl border border-[#eab308]/60 bg-[#eab308]/10 px-4 py-3.5">
            <span className="mt-0.5 text-base" aria-hidden="true">⚠️</span>
            <p className="text-xs leading-relaxed text-[#fde68a]">
              <strong className="font-black text-[#fbbf24]">Lưu ý:</strong>{' '}
              {pendingCount} sự kiện trong danh sách này đang chờ duyệt — chúng chưa hiển thị
              công khai. Quyền truy cập chỉ dành cho chủ sở hữu và quản trị viên được ủy
              quyền.
            </p>
          </div>
        )}

        {/* Tổng số kết quả — đếm ở server, không phải độ dài mảng client. */}
        <p className="mt-5 text-xs text-[#9ca3af]" aria-live="polite">
          {loading ? 'Đang tải…' : `${totalCount.toLocaleString('vi-VN')} sự kiện`}
        </p>

        {/* Event list */}
        <section className="mt-3 space-y-4">
          {loading ? (
            <LoadingState label="Đang tải sự kiện..." />
          ) : error ? (
            <div className="rounded-xl border border-red-500/30 bg-red-500/10 px-6 py-8 text-center">
              <p className="text-sm font-semibold text-red-400">{error}</p>
              <button
                type="button"
                onClick={reload}
                className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
              >
                Thử lại
              </button>
            </div>
          ) : events.length === 0 ? (
            <div className="rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-6 py-12 text-center">
              <p className="text-sm font-semibold text-[#9ca3af]">
                Không có sự kiện nào ở mục này
              </p>
              {canCreate && (
                <button
                  type="button"
                  onClick={handleCreateEvent}
                  className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
                >
                  <Plus className="h-4 w-4" strokeWidth={3} />
                  Tạo sự kiện
                </button>
              )}
            </div>
          ) : (
            events.map((event) => (
              <EventCard
                key={event.id}
                event={event}
                onEditEvent={canUpdate ? handleEditEvent : undefined}
                onSetupSeats={handleSetupSeats}
                onSubmitEvent={canPublish ? submitEvent : undefined}
                onCancelEvent={canCancel ? cancelEvent : undefined}
                onDuplicateEvent={canCreate ? duplicateEvent : undefined}
                duplicating={duplicatingEventId === event.id}
                onQuickAction={handleQuickAction}
                canReadAttendees={canReadAttendees}
                canReadReports={canReadReports}
                canEdit={canUpdate}
              />
            ))
          )}
        </section>

        {/* Phân trang theo totalPages của server */}
        <Pagination page={pageNumber} totalPages={totalPages} onChange={setPage} />
      </div>
    </OrganizerLayout>
  );
}
