import { createContext, memo, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { ChevronRight } from 'lucide-react';
import { OcButton, StateBlock, UnderlineTabs } from './ui';
import OrganizerLayout from './OrganizerLayout';
import { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import type { OrganizerNavItem } from './OrganizerLayout';
import { useAuth } from '../shared/auth';
import { Outlet } from 'react-router-dom';
import { ForbiddenPage } from '../shared/RouteStates';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { useOrganizerLocale } from './OrganizerLocaleContext';

// ============================================================
// Shell dùng chung cho các màn hình gắn với MỘT sự kiện.
// ============================================================

export type EventWorkspaceTab = 'overview' | 'orders' | 'attendees' | 'tickets' | 'promotions' | 'finance' | 'reports' | 'gates' | 'team' | 'settings';

/**
 * Mỗi tab bị route guard bằng một quyền RIÊNG (xem `App.tsx`): Tổng quan và Báo cáo cần
 * `catalog.events.reports.read`, Thành viên cần quyền đọc hoặc quản lý thành viên tổ chức. Hiện tab
 * mà người dùng không mở được là một cái bẫy: bấm vào thì bị chặn, tệ hơn là không thấy.
 */
const TABS: { key: EventWorkspaceTab; label: { vi: string; en: string }; permission: string | string[] }[] = [
  { key: 'overview', label: { vi: 'Tổng quan', en: 'Overview' }, permission: 'catalog.events.reports.read' },
  { key: 'orders', label: { vi: 'Đơn hàng', en: 'Orders' }, permission: 'catalog.events.reports.read' },
  { key: 'attendees', label: { vi: 'Khách tham dự', en: 'Attendees' }, permission: 'catalog.events.attendees.read' },
  { key: 'tickets', label: { vi: 'Vé & giá', en: 'Tickets & pricing' }, permission: 'catalog.events.reports.read' },
  { key: 'promotions', label: { vi: 'Khuyến mãi', en: 'Promotions' }, permission: 'catalog.events.reports.read' },
  { key: 'finance', label: { vi: 'Tài chính', en: 'Finance' }, permission: 'catalog.events.reports.read' },
  { key: 'gates', label: { vi: 'Check-in', en: 'Check-in' }, permission: 'admission.assignment.manage' },
  { key: 'reports', label: { vi: 'Báo cáo', en: 'Reports' }, permission: 'catalog.events.reports.read' },
  { key: 'team', label: { vi: 'Thành viên', en: 'Team' }, permission: ['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global'] },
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

/** Breadcrumb trên top bar: "Sự kiện › Tên sự kiện". Tên đầy đủ nằm ở tiêu đề trang. */
function WorkspaceBreadcrumb({ title }: { title: string }) {
  const { locale } = useOrganizerLocale();
  return (
    <nav aria-label="Breadcrumb" className="flex min-w-0 items-center gap-2 text-sm">
      <Link to="/my-events" className="shrink-0 text-[var(--tbx-muted)] transition-colors hover:text-[var(--tbx-ink)]">
        {locale === 'en' ? 'Events' : 'Sự kiện'}
      </Link>
      <ChevronRight className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />
      <span aria-current="page" className="truncate text-[var(--tbx-ink)]">{title}</span>
    </nav>
  );
}

function WorkspaceHeading({ title, subtitle }: { title: string; subtitle?: ReactNode }) {
  return (
    <div className="mb-5 min-w-0">
      <h1 className="truncate text-[28px] font-medium leading-tight text-[var(--tbx-ink)]">{title}</h1>
      {subtitle && <p className="mt-1 truncate text-sm text-[var(--tbx-muted)]">{subtitle}</p>}
    </div>
  );
}

function EventWorkspaceEventTitle() {
  const metadata = useContext(EventWorkspaceMetadataContext);
  const { locale } = useOrganizerLocale();
  return <WorkspaceBreadcrumb title={metadata?.title ?? (locale === 'en' ? 'Loading event…' : 'Đang tải sự kiện…')} />;
}

function EventWorkspaceEventHeading() {
  const metadata = useContext(EventWorkspaceMetadataContext);
  const { locale } = useOrganizerLocale();
  return <WorkspaceHeading title={metadata?.title ?? (locale === 'en' ? 'Loading event…' : 'Đang tải sự kiện…')} subtitle={metadata?.subtitle} />;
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
      <div className="mx-auto w-full max-w-[1200px] px-4 py-6 sm:px-8 sm:py-8">
        <EventWorkspaceEventHeading />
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
  const tabs = useMemo(() => TABS.filter((tab) => (Array.isArray(tab.permission) ? tab.permission.some(hasPermission) : hasPermission(tab.permission))), [hasPermission]);
  const onNavigate = useCallback((item: OrganizerNavItem) => {
    navigateRef.current(ORGANIZER_NAV_ROUTES[item]);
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

  const orgId = location.pathname.match(/^\/org\/([^/]+)\//)?.[1];
  const base = orgId ? `/org/${orgId}/events/${eventId}` : `/my-events/${eventId}`;
  return (
    <div className="mb-6">
      <UnderlineTabs
        label={locale === 'en' ? 'Event sections' : 'Mục sự kiện'}
        active={activeTab}
        items={tabs.map((tab) => ({ key: tab.key, label: tab.label[locale], to: `${base}${TAB_ROUTES[tab.key]}` }))}
      />
    </div>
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
  subtitle,
  onLogout,
  onNavigateAccount,
  children,
}: EventWorkspaceProps) {
  const sharedMetadata = useContext(EventWorkspaceMetadataContext);
  const navigate = useNavigate();
  const { hasPermission } = useAuth();
  const { locale } = useOrganizerLocale();
  const tabs = TABS.filter((tab) => (Array.isArray(tab.permission) ? tab.permission.some(hasPermission) : hasPermission(tab.permission)));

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
      title={<WorkspaceBreadcrumb title={title} />}
      headerActions={undefined}
      onLogout={onLogout}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={onNavigateAccount}
    >
      <div className="mx-auto w-full max-w-[1200px] px-4 py-6 sm:px-8 sm:py-8">
        <WorkspaceHeading title={title} subtitle={subtitle} />
        {tabs.length === 0 ? (
          // Không có quyền nào trong workspace này: nói rõ thay vì để thanh tab rỗng rác
          // và một màn hình trắng dưới đó.
          <StateBlock
            kind="empty"
            title={locale === 'en' ? 'You do not have access to this section.' : 'Bạn chưa có quyền xem mục này'}
            hint={locale === 'en'
              ? 'Contact your organization admin to request access to event overview, attendees, or reports.'
              : 'Liên hệ quản trị viên của tổ chức để được cấp quyền xem tổng quan, khách tham dự hoặc báo cáo của sự kiện.'}
          />
        ) : (
          <>
            <EventWorkspaceTabs eventId={eventId} tabs={tabs} />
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
  if (loading) return <StateBlock kind="loading" title={locale === 'en' ? 'Loading data…' : 'Đang tải dữ liệu…'} />;
  if (error) {
    return (
      <StateBlock
        kind="error"
        title={error}
        action={onRetry && <OcButton size="sm" onClick={onRetry}>{locale === 'en' ? 'Try again' : 'Thử lại'}</OcButton>}
      />
    );
  }
  if (isEmpty) return <StateBlock kind="empty" title={emptyTitle} hint={emptyHint} />;
  return <>{children}</>;
}

/** Phân trang dùng chung — chỉ hiện khi server còn trang. */
export function WorkspacePagination({
  page,
  totalPages,
  totalCount,
  unit,
  pageSize,
  onChange,
}: {
  page: number;
  totalPages: number;
  totalCount: number;
  unit: string;
  /** Có pageSize thì hiện khoảng đang xem ("1–5 / 37 sự kiện") thay vì chỉ tổng. */
  pageSize?: number;
  onChange: (page: number) => void;
}) {
  const from = pageSize ? Math.min(totalCount, (page - 1) * pageSize + 1) : 0;
  const to = pageSize ? Math.min(totalCount, page * pageSize) : 0;
  const stepClass = 'h-8 rounded-lg border border-[var(--tbx-border)] px-3 text-xs text-[var(--tbx-text-secondary)] transition-colors hover:bg-[var(--tbx-surface-elevated)] hover:text-[var(--tbx-ink)] disabled:pointer-events-none disabled:opacity-40';
  return (
    <div className="mt-5 flex flex-wrap items-center justify-between gap-3">
      <p className="text-xs text-[var(--tbx-muted)]" aria-live="polite">
        {pageSize
          ? <>Hiển thị <span className="oc-mono">{from}–{to}</span> / <span className="oc-mono">{totalCount.toLocaleString('vi-VN')}</span> {unit}</>
          : <>{totalCount.toLocaleString('vi-VN')} {unit}</>}
      </p>
      {totalPages > 1 && (
        <div className="flex items-center gap-2">
          <button type="button" aria-label="Trang trước" disabled={page <= 1} onClick={() => onChange(page - 1)} className={stepClass}>
            Trước
          </button>
          <span className="oc-mono text-xs text-[var(--tbx-muted)]">{page} / {totalPages}</span>
          <button type="button" aria-label="Trang sau" disabled={page >= totalPages} onClick={() => onChange(page + 1)} className={stepClass}>
            Sau
          </button>
        </div>
      )}
    </div>
  );
}
