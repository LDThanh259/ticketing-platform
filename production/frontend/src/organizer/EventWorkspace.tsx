import { createContext, memo, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { ChevronLeft } from 'lucide-react';
import OrganizerLayout from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';
import { useAuth } from '../shared/auth';
import { Outlet } from 'react-router-dom';
import { ForbiddenPage } from '../shared/RouteStates';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { useOrganizerLocale } from './OrganizerLocaleContext';

// ============================================================
// Shell dùng chung cho các màn hình gắn với MỘT sự kiện
// (Tổng quan / Thành viên / Báo cáo). Giữ nguyên OrganizerLayout, chỉ thêm
// đường quay lại danh sách + thanh chuyển mục, để điều hướng luôn đoán được.
// ============================================================

export type EventWorkspaceTab = 'overview' | 'orders' | 'attendees' | 'tickets' | 'promotions' | 'finance' | 'reports' | 'gates' | 'team' | 'settings';

/**
 * Mỗi tab bị route guard bằng một quyền RIÊNG (xem `App.tsx`): Tổng quan và Báo cáo cần
 * `catalog.events.reports.read`, Thành viên cần `catalog.events.attendees.read`. Hiện tab
 * mà người dùng không mở được là một cái bẫy: bấm vào thì bị chặn, tệ hơn là không thấy.
 */
const TABS: { key: EventWorkspaceTab; label: { vi: string; en: string }; permission: string }[] = [
  { key: 'overview', label: { vi: 'Tổng quan', en: 'Overview' }, permission: 'catalog.events.reports.read' },
  { key: 'orders', label: { vi: 'Đơn hàng', en: 'Orders' }, permission: 'catalog.events.reports.read' },
  { key: 'attendees', label: { vi: 'Khách tham dự', en: 'Attendees' }, permission: 'catalog.events.attendees.read' },
  { key: 'tickets', label: { vi: 'Vé & giá', en: 'Tickets & pricing' }, permission: 'catalog.events.reports.read' },
  { key: 'promotions', label: { vi: 'Khuyến mãi', en: 'Promotions' }, permission: 'catalog.events.reports.read' },
  { key: 'finance', label: { vi: 'Tài chính', en: 'Finance' }, permission: 'catalog.events.reports.read' },
  { key: 'gates', label: { vi: 'Check-in', en: 'Check-in' }, permission: 'admission.assignment.manage' },
  { key: 'reports', label: { vi: 'Báo cáo', en: 'Reports' }, permission: 'catalog.events.reports.read' },
  { key: 'team', label: { vi: 'Thành viên', en: 'Team' }, permission: 'catalog.events.reports.read' },
  { key: 'settings', label: { vi: 'Cài đặt', en: 'Settings' }, permission: 'catalog.events.update' },
];

const TAB_ROUTES: Record<EventWorkspaceTab, string> = {
  overview: '',
  orders: '/orders',
  attendees: '/attendees',
  tickets: '/tickets',
  promotions: '/promotions',
  finance: '/finance',
  reports: '/reports',
  gates: '/checkin',
  team: '/team',
  settings: '/settings',
};

interface EventWorkspaceMetadata {
  title: string;
  subtitle?: ReactNode;
  setMetadata: (title: string, subtitle?: ReactNode) => void;
}

const EventWorkspaceMetadataContext = createContext<EventWorkspaceMetadata | null>(null);

const logoutToHome = () => { window.location.href = '/'; };

function EventWorkspaceEventTitle() {
  const metadata = useContext(EventWorkspaceMetadataContext);
  const { locale } = useOrganizerLocale();
  return (
    <div className="flex min-w-0 items-center gap-3">
      <Link to="/my-events" aria-label={locale === 'en' ? 'Back to events' : 'Về danh sách sự kiện'} title={locale === 'en' ? 'Back to events' : 'Về danh sách sự kiện'} className="grid h-9 w-9 shrink-0 place-items-center rounded-lg border border-[#1f2937] text-[#9ca3af] transition hover:border-[#22c55e] hover:text-white">
        <ChevronLeft className="h-4 w-4" />
      </Link>
      <div className="min-w-0">
        <h1 className="truncate text-lg font-black text-white">{metadata?.title ?? (locale === 'en' ? 'Loading event…' : 'Đang tải sự kiện…')}</h1>
        {metadata?.subtitle && <p className="truncate text-xs text-[#9ca3af]">{metadata.subtitle}</p>}
      </div>
    </div>
  );
}

const EventWorkspaceShell = memo(function EventWorkspaceShell({
  eventId,
  tabs,
  onNavigate,
  onNavigateAccount,
}: {
  eventId: string;
  tabs: typeof TABS;
  onNavigate: (item: OrganizerNavItem) => void;
  onNavigateAccount: () => void;
}) {
  return (
    <OrganizerLayout
      activeItem="events"
      title={<EventWorkspaceEventTitle />}
      onLogout={logoutToHome}
      onNavigate={onNavigate}
      onNavigateAccount={onNavigateAccount}
    >
      <div className="w-full px-5 py-6 sm:px-7">
        <EventWorkspaceTabs eventId={eventId} tabs={tabs} />
        <Outlet />
      </div>
    </OrganizerLayout>
  );
});

export function EventWorkspaceLayout() {
  const { eventId = '', orgId } = useParams();
  const navigate = useNavigate();
  const navigateRef = useRef(navigate);
  navigateRef.current = navigate;
  const { hasPermission } = useAuth();
  useLayoutEffect(() => {
    if (orgId) setCurrentOrganizationId(orgId);
  }, [orgId]);
  const [metadata, setMetadata] = useState<{ eventId: string; title: string; subtitle?: ReactNode }>({ eventId, title: 'Đang tải sự kiện…' });
  const tabs = useMemo(() => TABS.filter((tab) => hasPermission(tab.permission)), [hasPermission]);
  const onNavigate = useCallback((item: OrganizerNavItem) => {
    navigateRef.current(item === 'overview' ? '/my-events/overview' : '/my-events');
  }, []);
  const onNavigateAccount = useCallback(() => navigateRef.current('/admin'), []);
  const setWorkspaceMetadata = useCallback((title: string, subtitle?: ReactNode) => {
    setMetadata((current) => current.eventId === eventId && current.title === title && current.subtitle === subtitle
      ? current
      : { eventId, title, subtitle });
  }, [eventId]);
  const { locale } = useOrganizerLocale();
  const title = metadata.eventId === eventId ? metadata.title : locale === 'en' ? 'Loading event…' : 'Đang tải sự kiện…';
  const subtitle = metadata.eventId === eventId ? metadata.subtitle : undefined;
  const value = useMemo<EventWorkspaceMetadata>(() => ({
    title,
    subtitle,
    setMetadata: setWorkspaceMetadata,
  }), [title, subtitle, setWorkspaceMetadata]);

  if (tabs.length === 0) return <ForbiddenPage />;

  return (
    <EventWorkspaceMetadataContext.Provider value={value}>
      <EventWorkspaceShell
        eventId={eventId}
        tabs={tabs}
        onNavigate={onNavigate}
        onNavigateAccount={onNavigateAccount}
      />
    </EventWorkspaceMetadataContext.Provider>
  );
}

function EventWorkspaceTabs({ eventId, tabs }: { eventId: string; tabs: typeof TABS }) {
  const location = useLocation();
  const { locale } = useOrganizerLocale();
  const activeTab = location.pathname.endsWith('/checkin') || location.pathname.endsWith('/gates')
    ? 'gates'
    : location.pathname.endsWith('/attendees')
    ? 'attendees'
    : location.pathname.endsWith('/orders') || (location.pathname.endsWith('/reports') && new URLSearchParams(location.search).get('tab') === 'orders')
      ? 'orders'
    : location.pathname.endsWith('/tickets')
      ? 'tickets'
    : location.pathname.endsWith('/promotions')
      ? 'promotions'
    : location.pathname.endsWith('/finance')
      ? 'finance'
    : location.pathname.endsWith('/team')
      ? 'team'
    : location.pathname.endsWith('/settings')
      ? 'settings'
    : location.pathname.endsWith('/reports')
      ? 'reports'
      : 'overview';

  return (
    <nav aria-label={locale === 'en' ? 'Event sections' : 'Mục sự kiện'} className="mb-6 flex min-w-0 gap-1.5 overflow-x-auto border-b border-[#1f2937] pb-3">
      {tabs.map((tab) => {
        const orgId = location.pathname.match(/^\/org\/([^/]+)\//)?.[1];
        const base = orgId ? `/org/${orgId}/events/${eventId}` : `/my-events/${eventId}`;
        const to = `${base}${TAB_ROUTES[tab.key]}`;
        const active = tab.key === activeTab;
        return (
          <Link
            key={tab.key}
            to={to}
            aria-current={active ? 'page' : undefined}
            className={`rounded-lg px-3.5 py-2 text-xs font-bold transition ${active ? 'bg-[#22c55e] text-black' : 'bg-[#1c212b] text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'}`}
          >
            {tab.label[locale]}
          </Link>
        );
      })}
    </nav>
  );
}

export interface EventWorkspaceProps {
  eventId: string;
  title: string;
  activeTab: EventWorkspaceTab;
  /** Nhãn phụ (ví dụ "Từ 01/01/2026 đến 31/12/2026"). */
  subtitle?: ReactNode;
  onLogout?: () => void;
  onNavigateAccount?: () => void;
  children: ReactNode;
}

export default function EventWorkspace({
  eventId,
  title,
  activeTab,
  subtitle,
  onLogout,
  onNavigateAccount,
  children,
}: EventWorkspaceProps) {
  const sharedMetadata = useContext(EventWorkspaceMetadataContext);
  const { orgId } = useParams();
  const base = orgId ? `/org/${orgId}/events/${eventId}` : `/my-events/${eventId}`;
  const navigate = useNavigate();
  const { hasPermission } = useAuth();
  const { locale } = useOrganizerLocale();
  const tabs = TABS.filter((tab) => hasPermission(tab.permission));

  useEffect(() => {
    if (sharedMetadata && title !== 'Đang tải sự kiện…') sharedMetadata.setMetadata(title, subtitle);
  }, [sharedMetadata, title, subtitle]);

  if (sharedMetadata) return <>{children}</>;

  return (
    // Sidebar tô sáng "Sự kiện của tôi", KHÔNG phải "Quản lý báo cáo": ta đang ở trong
    // MỘT sự kiện thuộc danh sách, còn báo cáo chỉ là một tab cấp hai bên dưới. Đánh
    // dấu "reports" ở cả ba tab khiến sidebar và tab trong trang chỉ về hai hướng khác
    // nhau.
    <OrganizerLayout
      activeItem="events"
      title={
        <div className="flex min-w-0 items-center gap-3">
          <Link
            to="/my-events"
            aria-label="Về danh sách sự kiện"
            title="Về danh sách sự kiện"
            className="grid h-9 w-9 shrink-0 place-items-center rounded-lg border border-[#1f2937] text-[#9ca3af] transition hover:border-[#22c55e] hover:text-white"
          >
            <ChevronLeft className="h-4 w-4" />
          </Link>
          <div className="min-w-0">
            <h1 className="truncate text-lg font-black text-white">{title}</h1>
            {subtitle && <p className="truncate text-xs text-[#9ca3af]">{subtitle}</p>}
          </div>
        </div>
      }
      headerActions={undefined}
      onLogout={onLogout}
      onNavigate={(item) => navigate(item === 'overview' ? '/my-events/overview' : '/my-events')}
      onNavigateAccount={onNavigateAccount}
    >
      <div className="w-full px-5 py-6 sm:px-7">
        {tabs.length === 0 ? (
          // Không có quyền nào trong workspace này: nói rõ thay vì để thanh tab rỗng rác
          // và một màn hình trắng dưới đó.
          <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] px-6 py-10 text-center">
            <p className="text-sm font-semibold text-white">{locale === 'en' ? 'You do not have access to this section.' : 'Bạn chưa có quyền xem mục này'}</p>
            <p className="mt-1.5 text-xs text-[#9ca3af]">
              {locale === 'en'
                ? 'Contact your organization admin to request access to event overview, attendees, or reports.'
                : 'Liên hệ quản trị viên của tổ chức để được cấp quyền xem tổng quan, khách tham dự hoặc báo cáo của sự kiện.'}
            </p>
          </div>
        ) : (
          <>
            <nav aria-label={locale === 'en' ? 'Event sections' : 'Mục sự kiện'} className="mb-6 flex min-w-0 gap-1.5 overflow-x-auto border-b border-[#1f2937] pb-3">
              {tabs.map((tab) => {
                const to = `${base}${TAB_ROUTES[tab.key]}`;
                const active = tab.key === activeTab;
                return (
                  <Link
                    key={tab.key}
                    to={to}
                    aria-current={active ? 'page' : undefined}
                    className={`rounded-lg px-3.5 py-2 text-xs font-bold transition ${
                      active
                        ? 'bg-[#22c55e] text-black'
                        : 'bg-[#1c212b] text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
                    }`}
                  >
                    {tab.label[locale]}
                  </Link>
                );
              })}
            </nav>
            {children}
          </>
        )}
      </div>
    </OrganizerLayout>
  );
}

/** Trạng thái tải / lỗi / rỗng dùng chung — mọi màn hình đều phải có, không để trắng trơn. */
export function WorkspaceState({
  loading,
  error,
  isEmpty,
  emptyTitle,
  emptyHint,
  onRetry,
  children,
}: {
  loading: boolean;
  error: string | null;
  isEmpty: boolean;
  emptyTitle: string;
  emptyHint?: string;
  onRetry?: () => void;
  children: ReactNode;
}) {
  const { locale } = useOrganizerLocale();
  if (loading) {
    return (
      <div aria-busy="true" aria-live="polite" className="rounded-xl border border-[#1f2937] bg-[#1c212b] px-6 py-12 text-center">
        <p className="text-sm text-[#cbd5e1]">{locale === 'en' ? 'Loading data…' : 'Đang tải dữ liệu…'}</p>
      </div>
    );
  }
  if (error) {
    return (
      <div className="rounded-xl border border-red-500/30 bg-red-500/10 px-6 py-8 text-center">
        <p className="text-sm font-semibold text-red-400">{error}</p>
        {onRetry && (
          <button
            type="button"
            onClick={onRetry}
            className="mt-4 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
          >
            {locale === 'en' ? 'Try again' : 'Thử lại'}
          </button>
        )}
      </div>
    );
  }
  if (isEmpty) {
    return (
      <div className="rounded-xl border border-dashed border-[#1f2937] bg-[#1c212b] px-6 py-12 text-center">
        <p className="text-sm font-semibold text-[#9ca3af]">{emptyTitle}</p>
        {emptyHint && <p className="mt-1.5 text-xs text-[#9ca3af]">{emptyHint}</p>}
      </div>
    );
  }
  return <>{children}</>;
}

/** Phân trang dùng chung — chỉ hiện khi server còn trang. */
export function WorkspacePagination({
  page,
  totalPages,
  totalCount,
  unit,
  onChange,
}: {
  page: number;
  totalPages: number;
  totalCount: number;
  unit: string;
  onChange: (page: number) => void;
}) {
  return (
    <div className="mt-5 flex flex-wrap items-center justify-between gap-3">
      <p className="text-xs text-[#9ca3af]" aria-live="polite">
        {totalCount.toLocaleString('vi-VN')} {unit}
      </p>
      {totalPages > 1 && (
        <div className="flex items-center gap-2">
          <button
            type="button"
            aria-label="Trang trước"
            disabled={page <= 1}
            onClick={() => onChange(page - 1)}
            className="h-9 rounded-lg border border-[#1f2937] px-3 text-xs font-bold text-[#9ca3af] transition hover:bg-[#1c212b] hover:text-white disabled:pointer-events-none disabled:opacity-40"
          >
            Trước
          </button>
          <span className="text-xs text-[#9ca3af]">
            Trang {page} / {totalPages}
          </span>
          <button
            type="button"
            aria-label="Trang sau"
            disabled={page >= totalPages}
            onClick={() => onChange(page + 1)}
            className="h-9 rounded-lg border border-[#1f2937] px-3 text-xs font-bold text-[#9ca3af] transition hover:bg-[#1c212b] hover:text-white disabled:pointer-events-none disabled:opacity-40"
          >
            Sau
          </button>
        </div>
      )}
    </div>
  );
}
