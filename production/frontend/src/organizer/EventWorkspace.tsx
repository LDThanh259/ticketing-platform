import { createContext, memo, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import {
  Armchair,
  ChartColumn,
  ChevronRight,
  ChevronsUpDown,
  ClipboardCheck,
  IdCard,
  LayoutDashboard,
  ReceiptText,
  ScanLine,
  Settings2,
  Tags,
  UserCheck,
  Wallet,
} from 'lucide-react';
import type { LucideIcon } from 'lucide-react';
import { OcButton, StateBlock } from './ui';
import OrganizerLayout from './OrganizerLayout';
import { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import type { OrganizerEventContext, OrganizerNavItem } from './OrganizerLayout';
import { Outlet } from 'react-router-dom';
import { ForbiddenPage } from '../shared/RouteStates';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { eventsListPath } from './eventsListReturn';
import { catalogApi } from '../shared/catalogApi';
import type { CatalogEventDto } from '../shared/catalogApi';
import { formatEventStart } from '../shared/eventTime';
import { EventAccessProvider, useEventCan, type EventPermissionRule } from '../shared/eventAccess';
import { LoadingState } from '../components/ui/LoadingState';

// ============================================================
// Shell dùng chung cho các màn hình gắn với MỘT sự kiện (Tầng 2).
// design/ticketing.pen → "25 · Ban tổ chức · Điều hướng 2 tầng V3": vào một sự kiện thì sidebar
// đổi hẳn sang menu của sự kiện, không còn sidebar tổ chức + dãy tab ngang cùng lúc.
// ============================================================

export type EventWorkspaceTab = 'overview' | 'orders' | 'attendees' | 'tickets' | 'promotions' | 'finance' | 'reports' | 'gates' | 'manualCheckin' | 'team' | 'settings';
type EventSection = EventWorkspaceTab | 'map';

/**
 * Mỗi mục bị route guard bằng một quyền RIÊNG (xem `App.tsx`). Hiện mục mà người dùng không mở
 * được là một cái bẫy: bấm vào thì bị chặn, tệ hơn là không thấy. Khuyến mãi chưa có tính năng nên
 * không nằm trong menu (route vẫn còn).
 */
/** `permission` là quyền tổ chức như trước; `eventPermission` mở thêm cho nhân sự được phân công vào sự kiện. */
const SECTIONS: { key: EventSection; group: EventGroup; icon: LucideIcon; label: string; permission: string | string[]; eventPermission?: string }[] = [
  { key: 'overview', group: 'main', icon: LayoutDashboard, label: 'Tổng quan sự kiện', permission: 'catalog.events.reports.read' },
  { key: 'tickets', group: 'sales', icon: Tags, label: 'Hạng vé & giá', permission: 'catalog.events.reports.read' },
  { key: 'orders', group: 'sales', icon: ReceiptText, label: 'Đơn hàng', permission: 'catalog.events.reports.read' },
  { key: 'attendees', group: 'day', icon: UserCheck, label: 'Khách tham dự', permission: 'catalog.events.attendees.read' },
  { key: 'manualCheckin', group: 'day', icon: ClipboardCheck, label: 'Check-in thủ công', permission: 'admission.checkin.manual' },
  { key: 'gates', group: 'day', icon: ScanLine, label: 'Check-in & cổng', permission: 'admission.assignment.manage', eventPermission: 'event.gates.manage' },
  { key: 'map', group: 'day', icon: Armchair, label: 'Sơ đồ chỗ ngồi', permission: 'catalog.events.create', eventPermission: 'event.maps.edit' },
  { key: 'reports', group: 'results', icon: ChartColumn, label: 'Báo cáo', permission: 'catalog.events.reports.read' },
  { key: 'finance', group: 'results', icon: Wallet, label: 'Tài chính & đối soát', permission: 'catalog.events.reports.read' },
  { key: 'settings', group: 'setup', icon: Settings2, label: 'Thông tin sự kiện', permission: 'catalog.events.update', eventPermission: 'event.update' },
  // Trang nhân sự riêng của sự kiện; flag tắt thì trang tự mở Thành viên tổ chức như cũ.
  { key: 'team', group: 'setup', icon: IdCard, label: 'Nhân sự sự kiện', permission: ['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global'], eventPermission: 'event.staff.manage' },
];

type EventGroup = 'main' | 'sales' | 'day' | 'results' | 'setup';
const GROUPS: { key: EventGroup; label?: string }[] = [
  { key: 'main' },
  { key: 'sales', label: 'Bán vé' },
  { key: 'day', label: 'Ngày diễn' },
  { key: 'results', label: 'Kết quả' },
  { key: 'setup', label: 'Thiết lập' },
];

/** Tiêu đề cho các route không có mục riêng trong menu (Khuyến mãi). */
const EXTRA_LABELS: Partial<Record<EventSection, string>> = {
  promotions: 'Khuyến mãi',
};

const SECTION_ROUTES: Record<EventWorkspaceTab, string> = {
  overview: '',
  orders: '/orders',
  attendees: '/attendees',
  tickets: '/tickets',
  promotions: '/promotions',
  finance: '/finance',
  reports: '/reports',
  gates: '/checkin',
  manualCheckin: '/manual-checkin',
  team: '/team',
  settings: '/settings',
};

const STATUS_LABELS: Record<number, { label: string; tone: string }> = {
  0: { label: 'Nháp', tone: 'var(--tbx-muted)' },
  1: { label: 'Chờ duyệt', tone: 'var(--tbx-warning)' },
  2: { label: 'Đã xuất bản', tone: 'var(--tbx-success)' },
  3: { label: 'Đã kết thúc', tone: 'var(--tbx-muted)' },
  4: { label: 'Đã hủy', tone: 'var(--tbx-danger)' },
};

function ruleOf(item: { permission: string | string[]; eventPermission?: string }): EventPermissionRule {
  return { orgPermission: item.permission, eventPermission: item.eventPermission };
}

function sectionFromLocation(pathname: string, search: string): EventSection {
  if (pathname.endsWith('/manual-checkin')) return 'manualCheckin';
  if (pathname.endsWith('/checkin') || pathname.endsWith('/gates')) return 'gates';
  if (pathname.endsWith('/attendees')) return 'attendees';
  if (pathname.endsWith('/orders') || (pathname.endsWith('/reports') && new URLSearchParams(search).get('tab') === 'orders')) return 'orders';
  if (pathname.endsWith('/tickets')) return 'tickets';
  if (pathname.endsWith('/promotions')) return 'promotions';
  if (pathname.endsWith('/finance')) return 'finance';
  if (pathname.endsWith('/team')) return 'team';
  if (pathname.endsWith('/settings')) return 'settings';
  if (pathname.endsWith('/reports')) return 'reports';
  return 'overview';
}

function sectionLabel(section: EventSection) {
  return (SECTIONS.find((item) => item.key === section)?.label ?? EXTRA_LABELS[section] ?? SECTIONS[0].label);
}

interface EventWorkspaceMetadata {
  title: string;
  subtitle?: ReactNode;
  section?: EventSection;
  setMetadata: (title: string, subtitle?: ReactNode, section?: EventSection) => void;
}

const EventWorkspaceMetadataContext = createContext<EventWorkspaceMetadata | null>(null);

const logoutToHome = () => { window.location.href = '/'; };

/** Breadcrumb trên top bar: "Sự kiện › Tên sự kiện › Mục". */
function WorkspaceBreadcrumb({ title, section, eventHref }: { title: string; section: string; eventHref: string }) {
  return (
    <nav aria-label="Breadcrumb" className="flex min-w-0 items-center gap-2 text-sm">
      <Link to="/my-events" className="shrink-0 text-[var(--tbx-muted)] transition-colors hover:text-[var(--tbx-ink)]">
        {'Sự kiện'}
      </Link>
      <ChevronRight className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />
      <Link to={eventHref} className="min-w-0 truncate text-[var(--tbx-muted)] transition-colors hover:text-[var(--tbx-ink)]">{title}</Link>
      <ChevronRight className="hidden h-4 w-4 shrink-0 text-[var(--tbx-muted)] sm:block" aria-hidden="true" />
      <span aria-current="page" className="hidden shrink-0 text-[var(--tbx-ink)] sm:inline">{section}</span>
    </nav>
  );
}

function WorkspaceHeading({ title, subtitle }: { title: string; subtitle?: ReactNode }) {
  return (
    <div className="mb-6 min-w-0">
      <h1 className="truncate text-[28px] font-bold leading-tight text-[var(--tbx-ink)]">{title}</h1>
      {subtitle && <p className="mt-1 text-sm text-[var(--tbx-muted)]">{subtitle}</p>}
    </div>
  );
}

function eventBase(pathname: string, eventId: string) {
  const orgId = pathname.match(/^\/org\/([^/]+)\//)?.[1];
  return orgId ? `/org/${orgId}/events/${eventId}` : `/my-events/${eventId}`;
}

/**
 * Thẻ sự kiện đầu sidebar: tên, giờ (theo múi giờ sự kiện), trạng thái. Một select trong suốt phủ
 * lên để đổi sang sự kiện khác mà giữ nguyên mục đang xem.
 */
/** Danh sách sự kiện cho bộ đổi sự kiện (thẻ desktop và sheet mobile dùng chung). */
function useSwitcherEvents() {
  const [events, setEvents] = useState<CatalogEventDto[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    // Danh sách để đổi sự kiện là phụ: lỗi mạng chỉ làm mất bộ đổi, thẻ vẫn hiện tên.
    // `new Promise` gom cả lỗi ném đồng bộ (chưa chọn tổ chức) thành reject để không làm sập trang.
    void new Promise<Awaited<ReturnType<typeof catalogApi.getMyEventsPaged>> | undefined>((resolve) => {
      resolve(catalogApi.getMyEventsPaged?.({ pageSize: 100, sort: 'start_desc' }, controller.signal));
    })
      .then((page) => { if (page?.items) setEvents(page.items); })
      .catch(() => undefined);
    return () => controller.abort();
  }, []);
  return events;
}

function eventStart(event: CatalogEventDto) {
  return event.shows?.[0]?.startAt ?? event.startAt;
}

function EventSwitcherCard({ eventId, title, events, onSwitch }: { eventId: string; title: string; events: CatalogEventDto[]; onSwitch: (eventId: string) => void }) {
  const current = events.find((event) => event.id === eventId);
  const status = current ? STATUS_LABELS[current.status] : undefined;
  const start = current ? eventStart(current) : undefined;
  return (
    <div className="relative flex items-center gap-3 rounded-xl border border-[var(--tbx-border)] bg-[var(--tbx-surface)] p-2.5">
      <span className="min-w-0 flex-1">
        <span className="line-clamp-2 text-[13px] font-semibold leading-snug text-[var(--tbx-ink)]">{current?.title ?? title}</span>
        {start && <span className="oc-mono mt-1 block truncate text-[11px] text-[var(--tbx-muted)]">{formatEventStart(start, current?.timeZone)}</span>}
        {status && (
          <span className="mt-1 flex items-center gap-1.5 text-[11px] text-[var(--tbx-text-secondary)]">
            <span className="h-1.5 w-1.5 shrink-0 rounded-full" style={{ background: status.tone }} aria-hidden="true" />
            {status.label}
          </span>
        )}
      </span>
      {events.length > 1 && (
        <>
          <ChevronsUpDown className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />
          <select
            aria-label={'Đổi sự kiện'}
            value={eventId}
            onChange={(changeEvent) => {
              const next = changeEvent.target.value;
              if (next && next !== eventId) onSwitch(next);
            }}
            className="absolute inset-0 h-full w-full cursor-pointer opacity-0"
          >
            {!current && <option value={eventId}>{title}</option>}
            {events.map((event) => <option key={event.id} value={event.id}>{event.title}</option>)}
          </select>
        </>
      )}
    </div>
  );
}

function useEventContext(eventId: string, title: string): { context: OrganizerEventContext; section: EventSection; visible: boolean; sectionAllowed: boolean } {
  const { can } = useEventCan();
  const location = useLocation();
  const navigate = useNavigate();
  const events = useSwitcherEvents();
  const section = sectionFromLocation(location.pathname, location.search);
  const base = eventBase(location.pathname, eventId);
  // Đổi sự kiện giữ nguyên mục đang xem (design F · "Đổi sang sự kiện khác").
  const onSwitch = (next: string) => {
    const suffix = section === 'map' ? '' : SECTION_ROUTES[section];
    navigate(`${base.slice(0, base.length - eventId.length)}${encodeURIComponent(next)}${suffix}`);
  };
  const current = events.find((event) => event.id === eventId);
  const status = current ? STATUS_LABELS[current.status] : undefined;
  const currentStart = current ? eventStart(current) : undefined;
  const groups = GROUPS.map((group) => ({
    key: group.key,
    label: group.label,
    items: SECTIONS.filter((item) => item.group === group.key && can(ruleOf(item))).map((item) => ({
      key: item.key,
      label: item.label,
      icon: item.icon,
      to: item.key === 'map' ? `/my-events/${encodeURIComponent(eventId)}/map` : `${base}${SECTION_ROUTES[item.key]}`,
      active: item.key === section,
    })),
  })).filter((group) => group.items.length > 0);
  const entry = SECTIONS.find((item) => item.key === section);
  return {
    section,
    // Route của mục bị chặn quyền thì không đặt tiêu đề mục lên trên trang báo lỗi quyền.
    sectionAllowed: can(entry ? ruleOf(entry) : { orgPermission: 'catalog.events.reports.read' }),
    visible: groups.some((group) => group.items.some((item) => item.key !== 'map')),
    context: {
      backLabel: 'Tất cả sự kiện',
      backTo: eventsListPath(),
      navLabel: 'Mục sự kiện',
      card: <EventSwitcherCard eventId={eventId} title={title} events={events} onSwitch={onSwitch} />,
      groups,
      mobile: {
        title: current?.title ?? title,
        meta: [status?.label, currentStart ? formatEventStart(currentStart, current?.timeZone) : undefined].filter(Boolean).join(' · ') || undefined,
        statusTone: status?.tone,
        events: events.map((event) => ({ id: event.id, title: event.title, meta: [formatEventStart(eventStart(event), event.timeZone), STATUS_LABELS[event.status]?.label].filter(Boolean).join(' · ') })),
        currentEventId: eventId,
        onSwitch,
      },
    },
  };
}

function WorkspaceFrame({ eventId, title, subtitle, onLogout, onNavigate, onNavigateAccount, children }: {
  eventId: string;
  title: string;
  /** Mô tả của mục; null khi trang của mục chưa gửi mô tả. */
  subtitle?: ReactNode;
  onLogout?: () => void;
  onNavigate: (item: OrganizerNavItem) => void;
  onNavigateAccount?: () => void;
  children: (state: { section: EventSection; visible: boolean }) => ReactNode;
}) {
  const location = useLocation();
  const { context, section, visible, sectionAllowed } = useEventContext(eventId, title);
  const label = sectionLabel(section);
  return (
    <OrganizerLayout
      activeItem="events"
      title={<WorkspaceBreadcrumb title={title} section={label} eventHref={eventBase(location.pathname, eventId)} />}
      onLogout={onLogout}
      onNavigate={onNavigate}
      onNavigateAccount={onNavigateAccount}
      eventContext={visible ? context : undefined}
    >
      <div className="mx-auto w-full max-w-[1200px] px-4 py-6 sm:px-8 sm:py-8">
        {sectionAllowed && <WorkspaceHeading title={label} subtitle={subtitle} />}
        {children({ section, visible })}
      </div>
    </OrganizerLayout>
  );
}

const EventWorkspaceShell = memo(function EventWorkspaceShell({
  eventId,
  onNavigate,
  onNavigateAccount,
}: {
  eventId: string;
  onNavigate: (item: OrganizerNavItem) => void;
  onNavigateAccount: () => void;
}) {
  const metadata = useContext(EventWorkspaceMetadataContext);
  const location = useLocation();
  const section = sectionFromLocation(location.pathname, location.search);
  // Mô tả chỉ hiện khi đúng là của mục đang mở — trang không gửi mô tả thì không mượn của mục trước.
  const subtitle = metadata?.section === section ? metadata.subtitle : undefined;
  return (
    <WorkspaceFrame
      eventId={eventId}
      title={metadata?.title ?? ('Đang tải sự kiện…')}
      subtitle={subtitle}
      onLogout={logoutToHome}
      onNavigate={onNavigate}
      onNavigateAccount={onNavigateAccount}
    >
      {() => <Outlet />}
    </WorkspaceFrame>
  );
});

export function EventWorkspaceLayout() {
  const { eventId = '' } = useParams();
  return (
    <EventAccessProvider eventId={eventId}>
      <EventWorkspaceLayoutInner />
    </EventAccessProvider>
  );
}

function EventWorkspaceLayoutInner() {
  const { eventId = '', orgId } = useParams();
  const navigate = useNavigate();
  const navigateRef = useRef(navigate);
  navigateRef.current = navigate;
  const { can, pending } = useEventCan();
  useLayoutEffect(() => {
    if (orgId) setCurrentOrganizationId(orgId);
  }, [orgId]);
  const [metadata, setMetadata] = useState<{ eventId: string; title: string; subtitle?: ReactNode; section?: EventSection }>({ eventId, title: 'Đang tải sự kiện…' });
  const anyAllowed = useMemo(() => SECTIONS.some((item) => item.key !== 'map' && can(ruleOf(item))), [can]);
  const onNavigate = useCallback((item: OrganizerNavItem) => {
    navigateRef.current(ORGANIZER_NAV_ROUTES[item]);
  }, []);
  const onNavigateAccount = useCallback(() => navigateRef.current('/admin'), []);
  const setWorkspaceMetadata = useCallback((title: string, subtitle?: ReactNode, section?: EventSection) => {
    setMetadata((current) => current.eventId === eventId && current.title === title && current.subtitle === subtitle && current.section === section
      ? current
      : { eventId, title, subtitle, section });
  }, [eventId]);
  const title = metadata.eventId === eventId ? metadata.title : 'Đang tải sự kiện…';
  const subtitle = metadata.eventId === eventId ? metadata.subtitle : undefined;
  const section = metadata.eventId === eventId ? metadata.section : undefined;
  const value = useMemo<EventWorkspaceMetadata>(() => ({
    title,
    subtitle,
    section,
    setMetadata: setWorkspaceMetadata,
  }), [title, subtitle, section, setWorkspaceMetadata]);

  if (!anyAllowed && pending) return <main className="page"><LoadingState label="Đang kiểm tra quyền trên sự kiện..." /></main>;
  if (!anyAllowed) return <ForbiddenPage />;

  return (
    <EventWorkspaceMetadataContext.Provider value={value}>
      <EventWorkspaceShell
        eventId={eventId}
        onNavigate={onNavigate}
        onNavigateAccount={onNavigateAccount}
      />
    </EventWorkspaceMetadataContext.Provider>
  );
}

export interface EventWorkspaceProps {
  eventId: string;
  title: string;
  activeTab: EventWorkspaceTab;
  /** Mô tả ngắn của mục (ví dụ "Người đã mua vé của sự kiện…"). */
  subtitle?: ReactNode;
  onLogout?: () => void;
  onNavigateAccount?: () => void;
  children: ReactNode;
}

export default function EventWorkspace({
  eventId,
  title,
  subtitle,
  activeTab,
  onLogout,
  onNavigateAccount,
  children,
}: EventWorkspaceProps) {
  const sharedMetadata = useContext(EventWorkspaceMetadataContext);
  const navigate = useNavigate();

  useEffect(() => {
    if (sharedMetadata && title !== 'Đang tải sự kiện…') sharedMetadata.setMetadata(title, subtitle, activeTab);
  }, [sharedMetadata, title, subtitle, activeTab]);

  if (sharedMetadata) return <>{children}</>;

  return (
    // Sidebar là menu của sự kiện này; về danh sách bằng "← Tất cả sự kiện" hoặc breadcrumb.
    <WorkspaceFrame
      eventId={eventId}
      title={title}
      subtitle={subtitle}
      onLogout={onLogout}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={onNavigateAccount}
    >
      {({ visible }) => (visible ? children : (
        // Không có quyền nào trong workspace này: nói rõ thay vì để menu rỗng và màn hình trắng.
        <StateBlock
          kind="empty"
          title={'Bạn chưa có quyền xem mục này'}
          hint={'Liên hệ quản trị viên của tổ chức để được cấp quyền xem tổng quan, khách tham dự hoặc báo cáo của sự kiện.'}
        />
      ))}
    </WorkspaceFrame>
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
  if (loading) return <StateBlock kind="loading" title={'Đang tải dữ liệu…'} />;
  if (error) {
    return (
      <StateBlock
        kind="error"
        title={error}
        action={onRetry && <OcButton size="sm" onClick={onRetry}>Thử lại</OcButton>}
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
