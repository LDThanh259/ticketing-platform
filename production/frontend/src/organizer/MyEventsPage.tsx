import { useMemo, useState } from 'react';
import {
  Armchair,
  Calendar,
  ChevronLeft,
  ChevronRight,
  ClipboardList,
  MapPin,
  Pencil,
  PieChart,
  Plus,
  Search,
  Users,
} from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useOrganizerEvents } from './useOrganizerEvents';
import { useAuth } from '../shared/auth';
import { LoadingState } from '../components/ui/LoadingState';
import type { EventStatusLabel, OrganizerEventDisplay } from './useOrganizerEvents';
import OrganizerLayout from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';
import ScopedMediaImage from '../shared/ScopedMediaImage';
import { catalogApi } from '../shared/catalogApi';
import { useToast } from '../components/ui/Toast';

// ============================================================
// Types
// ============================================================

export type EventTab = 'all' | EventStatusLabel;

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
  /** Callback khi click vào action trên event card */
  onManageEvent?: (event: OrganizerEventDisplay) => void;
  /** Callback khi click "Chỉnh sửa" → mở wizard edit */
  onEditEvent?: (event: OrganizerEventDisplay) => void;
  /** Callback khi click "Sơ đồ ghế" → mở map editor */
  onSetupSeats?: (event: OrganizerEventDisplay) => void;
}

/**
 * My Events page — reads auth + navigate from react-router directly.
 * "Chỉnh sửa" navigates to /edit/:id.
 */

const TABS: { key: EventTab; label: string }[] = [
  { key: 'all', label: 'Tất cả' },
  { key: 'upcoming', label: 'Sắp tới' },
  { key: 'past', label: 'Đã qua' },
  { key: 'pending', label: 'Chờ duyệt' },
  { key: 'draft', label: 'Nháp' },
];

const PAGE_SIZE = 5;

const STATUS_LABELS: Record<EventStatusLabel, string> = {
  upcoming: 'Sắp tới',
  past: 'Đã qua',
  pending: 'Chờ duyệt',
  draft: 'Nháp',
};

const QUICK_ACTIONS: { key: string; label: string; icon: typeof PieChart }[] = [
  { key: 'overview', label: 'Tổng quan', icon: PieChart },
  { key: 'members', label: 'Thành viên', icon: Users },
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
  };
  return (
    <span className={`inline-flex items-center rounded-full px-2.5 py-0.5 text-[11px] font-bold ${styles[status]}`}>
      {STATUS_LABELS[status]}
    </span>
  );
}

function EventCard({
  event,
  onManageEvent,
  onEditEvent,
  onSetupSeats,
  onSubmitEvent,
  onCancelEvent,
}: {
  event: OrganizerEventDisplay;
  onManageEvent?: (event: OrganizerEventDisplay) => void;
  onEditEvent?: (event: OrganizerEventDisplay) => void;
  onSetupSeats?: (event: OrganizerEventDisplay) => void;
  onSubmitEvent?: (event: OrganizerEventDisplay) => void;
  onCancelEvent?: (event: OrganizerEventDisplay) => void;
}) {
  const posterUrl = event.bannerMediaId;

  const handleAction = (key: string) => {
    if (key === 'edit') {
      onEditEvent?.(event);
    } else if (key === 'seats') {
      onSetupSeats?.(event);
    } else {
      onManageEvent?.(event);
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
                  <span className="block text-[#6b7280]">{event.venueAddress}</span>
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
          {QUICK_ACTIONS.map(({ key, label, icon: Icon }) => (
            <button
              key={key}
              type="button"
              onClick={() => handleAction(key)}
              className="flex flex-1 min-w-[92px] flex-col items-center gap-1 px-2 py-3 text-[11px] font-semibold text-[#9ca3af] transition hover:bg-[#383e4d] hover:text-white"
            >
              <Icon className="h-4 w-4" />
              <span>{label}</span>
            </button>
          ))}
        </div>
        {(event.status === 'draft' || event.status === 'pending' || event.status === 'upcoming') && (
          <div className="flex justify-end gap-2 border-t border-[#1f2937] px-4 py-2">
            {event.status === 'draft' && onSubmitEvent && (
              <button type="button" onClick={() => onSubmitEvent(event)} className="text-[11px] font-bold text-[#22c55e]">
                Gửi duyệt
              </button>
            )}
            {onCancelEvent && (
              <button type="button" onClick={() => onCancelEvent(event)} className="text-[11px] font-bold text-red-400">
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
  onManageEvent,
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
  const { events, loading, error, reload } = useOrganizerEvents(canRead);
  const [filters, setFilters] = useState<MyEventsFilters>({
    tab: 'upcoming',
    keyword: '',
    page: 1,
  });

  // Defaults wired to react-router when the props aren't provided
  const defaultCreate = () => navigate('/create');
  const defaultNavigateAccount = () => navigate('/admin');
  const defaultLogout = () => { void authLogout().then(() => navigate('/')); };
  const defaultEditEvent = (event: OrganizerEventDisplay) => navigate(`/edit/${event.id}`);
  // "Sơ đồ ghế" → map editor của sự kiện (trang editor tự xử lý khi event
  // online/chưa có venue bằng thông báo thân thiện)
  const defaultSetupSeats = (event: OrganizerEventDisplay) =>
    navigate(`/my-events/${event.id}/map`);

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
      toast.success('Đã gửi sự kiện và đồng bộ trạng thái từ máy chủ.');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Gửi duyệt sự kiện thất bại.');
    }
  };

  const cancelEvent = async (event: OrganizerEventDisplay) => {
    if (!window.confirm(`Hủy sự kiện “${event.title}”?`)) return;
    try {
      if (!canCancel) return;
      await catalogApi.cancelEvent(event.id, 'Organizer cancelled event.');
      await reload();
      toast.success('Đã hủy sự kiện và đồng bộ trạng thái từ máy chủ.');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Hủy sự kiện thất bại.');
    }
  };

  // Lọc
  const filtered = useMemo(() => {
    const kw = filters.keyword.trim().toLowerCase();
    return events.filter((ev) => {
      if (filters.tab !== 'all' && ev.status !== filters.tab) return false;
      if (kw && !ev.title.toLowerCase().includes(kw)) return false;
      return true;
    });
  }, [events, filters.tab, filters.keyword]);

  // Phân trang
  const totalPages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE));
  const safePage = Math.min(filters.page, totalPages);
  const pageItems = filtered.slice((safePage - 1) * PAGE_SIZE, safePage * PAGE_SIZE);

  const setTab = (tab: EventTab) => setFilters((f) => ({ ...f, tab, page: 1 }));
  const setKeyword = (keyword: string) => setFilters((f) => ({ ...f, keyword, page: 1 }));
  const setPage = (page: number) => setFilters((f) => ({ ...f, page }));

  const handleSidebarNav = (item: OrganizerNavItem) => {
    if (item === 'events') {
      // Đã ở danh sách sự kiện, reload
      reload();
      return;
    }
    onNavigate?.(item);
  };

  return (
    <OrganizerLayout
      activeItem="events"
      title={
        <div className="flex items-center gap-3">
          <h1 className="text-lg font-black text-white">Sự kiện của tôi</h1>
          {filters.tab !== 'all' && (
            <span className="hidden rounded-full bg-[#22c55e]/10 px-2.5 py-0.5 text-[11px] font-bold text-[#22c55e] sm:inline-block">
              {STATUS_LABELS[filters.tab]}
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
        {/* Search + Tabs */}
        <section>
          <form
            onSubmit={(e) => {
              e.preventDefault();
            }}
            className="flex items-stretch gap-0"
          >
            <div className="relative flex-1">
              <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-[#6b7280]" />
              <input
                type="text"
                value={filters.keyword}
                onChange={(e) => setKeyword(e.target.value)}
                placeholder="Tìm kiếm sự kiện"
                className="h-10 w-full rounded-l-lg border border-[#1f2937] bg-[#1c212b] pl-10 pr-3 text-sm text-white placeholder-[#6b7280] outline-none transition focus:border-[#22c55e]"
              />
            </div>
            <button
              type="submit"
              className="h-10 rounded-r-lg bg-white px-4 text-xs font-bold text-black transition hover:bg-gray-200"
            >
              Tìm kiếm
            </button>
          </form>

          {/* Status tabs */}
          <div className="mt-4 flex flex-wrap items-center gap-1.5">
            {TABS.map(({ key, label }) => (
              <button
                key={key}
                type="button"
                onClick={() => setTab(key)}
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

        {/* Alert banner */}
        <div className="mt-5 flex items-start gap-3 rounded-xl border border-[#eab308]/60 bg-[#eab308]/10 px-4 py-3.5">
          <span className="mt-0.5 text-base">⚠️</span>
          <p className="text-xs leading-relaxed text-[#fde68a]">
            <strong className="font-black text-[#fbbf24]">Lưu ý:</strong>{' '}
            Sự kiện đang chờ duyệt. Để đảm bảo tính bảo mật cho sự kiện của bạn, quyền truy cập
            vào trang chỉ dành cho chủ sở hữu và quản trị viên được ủy quyền.
          </p>
        </div>

        {/* Event list */}
        <section className="mt-5 space-y-4">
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
          ) : pageItems.length === 0 ? (
            <div className="rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-6 py-12 text-center">
              <p className="text-sm font-semibold text-[#9ca3af]">
                Không có sự kiện nào ở mục này
              </p>
              <button
                type="button"
                onClick={handleCreateEvent}
                className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
              >
                <Plus className="h-4 w-4" strokeWidth={3} />
                Tạo sự kiện
              </button>
            </div>
          ) : (
            pageItems.map((event) => (
              <EventCard
                key={event.id}
                event={event}
                onManageEvent={onManageEvent}
                onEditEvent={hasPermission('catalog.events.update') ? handleEditEvent : undefined}
                onSetupSeats={handleSetupSeats}
                onSubmitEvent={canPublish ? submitEvent : undefined}
                onCancelEvent={canCancel ? cancelEvent : undefined}
              />
            ))
          )}
        </section>

        {/* Pagination */}
        <Pagination page={safePage} totalPages={totalPages} onChange={setPage} />
      </div>
    </OrganizerLayout>
  );
}
