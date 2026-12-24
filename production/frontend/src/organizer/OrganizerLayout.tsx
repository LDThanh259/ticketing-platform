import { useCallback, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import {
  ArrowLeft,
  CalendarDays,
  Check,
  ChevronDown,
  ChevronsUpDown,
  LayoutDashboard,
  Languages,
  LogOut,
  MapPin,
  Menu,
  Plus,
  ReceiptText,
  Ticket,
  User,
  Users,
} from 'lucide-react';
import type { LucideIcon } from 'lucide-react';
import './organizer.css';
import { OcButton } from './ui';
import { apiFetch } from '../shared/apiClient.v2';
import { Link, useNavigate } from 'react-router-dom';
import { getCurrentOrganizationId, setCurrentOrganizationId } from '../shared/organizationContext';
import { useAccountDisplayName } from './useAccountDisplayName';
import { useAuth } from '../shared/auth';
import { useOrganizerLocale } from './OrganizerLocaleContext';

export type OrganizerNavItem = 'overview' | 'events' | 'venues' | 'orders' | 'tickets' | 'members' | 'reports' | 'terms';
export const ORGANIZER_NAV_ROUTES: Record<OrganizerNavItem, string> = {
  overview: '/my-events/overview',
  events: '/my-events',
  venues: '/my-events/venues',
  orders: '/my-events/orders',
  tickets: '/my-events/tickets',
  members: '/my-events/members',
  reports: '/my-events/overview',
  terms: '/my-events',
};

/** Một mục trong menu của tầng sự kiện (Tầng 2). */
export interface OrganizerContextNavItem {
  key: string;
  label: string;
  icon: LucideIcon;
  to: string;
  active: boolean;
}

/**
 * Khi có `eventContext`, sidebar đổi hẳn sang menu của MỘT sự kiện: liên kết quay về danh sách,
 * thẻ sự kiện (kèm bộ đổi sự kiện) và các nhóm mục. Không còn menu tổ chức chạy song song.
 */
export interface OrganizerEventContext {
  backLabel: string;
  backTo: string;
  card: ReactNode;
  navLabel: string;
  groups: { key: string; label?: string; items: OrganizerContextNavItem[] }[];
  /**
   * Mobile (design J2–J4): không dùng hamburger trong sự kiện. Header có "←", tên sự kiện và nút
   * đổi sự kiện; ngay dưới là ô "Chọn mục" mở bottom sheet các mục theo nhóm.
   */
  mobile: {
    title: string;
    meta?: string;
    statusTone?: string;
    events: { id: string; title: string; meta?: string }[];
    currentEventId: string;
    onSwitch: (eventId: string) => void;
  };
}

/** Bottom sheet cho mobile: kéo từ đáy, khóa bàn phím trong sheet, Esc hoặc chạm nền để đóng. */
function BottomSheet({ id, title, onClose, children }: { id: string; title: string; onClose: () => void; children: ReactNode }) {
  const sheetRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose();
      if (event.key !== 'Tab') return;
      const focusable = sheetRef.current?.querySelectorAll<HTMLElement>('a[href], button:not(:disabled)');
      if (!focusable?.length) return;
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
      else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
    };
    document.addEventListener('keydown', onKeyDown);
    window.requestAnimationFrame(() => sheetRef.current?.querySelector<HTMLElement>('[aria-current="page"], a[href], button:not(:disabled)')?.focus());
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [onClose]);
  return (
    <div className="fixed inset-0 z-50 lg:hidden">
      <button type="button" tabIndex={-1} aria-label="Đóng" onClick={onClose} className="absolute inset-0 bg-black/60" />
      <div ref={sheetRef} id={id} role="dialog" aria-modal="true" aria-label={title} className="absolute inset-x-0 bottom-0 max-h-[85vh] overflow-y-auto rounded-t-[20px] border-t border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-4 pb-6 pt-2">
        <div className="flex justify-center pb-2" aria-hidden="true"><span className="h-1 w-10 rounded-full bg-[var(--tbx-border-strong)]" /></div>
        <p className="pb-1 text-base font-semibold text-[var(--tbx-ink)]">{title}</p>
        {children}
      </div>
    </div>
  );
}

export interface OrganizerLayoutProps {
  /** Mục đang active trong sidebar */
  activeItem: OrganizerNavItem;
  /** Nội dung bên trái header (tiêu đề trang / tên sự kiện) */
  title: ReactNode;
  /** Khu vực giữa header (vd: step tabs của wizard) */
  headerCenter?: ReactNode;
  /** Khu vực hành động bên phải header. Mặc định: nút "Tạo sự kiện" */
  headerActions?: ReactNode;
  onCreateEvent?: () => void;
  /** Điều hướng sidebar: click "Sự kiện của tôi" → danh sách sự kiện */
  onNavigate?: (item: OrganizerNavItem) => void;
  onNavigateAccount?: () => void;
  onLogout?: () => void;
  children: ReactNode;
  /** Ẩn sidebar tổng bên trái (dành riêng cho chế độ Studio / Map Editor) */
  hideSidebar?: boolean;
  /** Đang ở trong một sự kiện: sidebar hiện menu của sự kiện thay cho menu tổ chức. */
  eventContext?: OrganizerEventContext;
}

// ============================================================
// Left Sidebar — Organizer Center
// ============================================================

/**
 * Mục chưa có màn hình/API thì KHÔNG render nút bấm chết. `to` là đường đi mặc định khi
 * parent không truyền `onNavigate`; mục không có cả hai thì hiện `disabled` kèm `note` —
 * tốt hơn một nút im lặng không phản hồi.
 */
const NAV_ITEMS: { key: OrganizerNavItem; icon: typeof LayoutDashboard; to?: string }[] = [
  { key: 'overview', icon: LayoutDashboard, to: ORGANIZER_NAV_ROUTES.overview },
  { key: 'events', icon: CalendarDays, to: ORGANIZER_NAV_ROUTES.events },
  { key: 'orders', icon: ReceiptText, to: ORGANIZER_NAV_ROUTES.orders },
  { key: 'tickets', icon: Ticket, to: ORGANIZER_NAV_ROUTES.tickets },
  { key: 'venues', icon: MapPin, to: ORGANIZER_NAV_ROUTES.venues },
  { key: 'members', icon: Users, to: ORGANIZER_NAV_ROUTES.members },
];

/** Tầng tổ chức: việc của nhiều sự kiện, chia nhóm để không trùng tên với menu trong sự kiện. */
const NAV_GROUPS: { key: string; label?: { vi: string; en: string }; items: OrganizerNavItem[] }[] = [
  { key: 'main', items: ['overview', 'events'] },
  { key: 'sales', label: { vi: 'Bán hàng · mọi sự kiện', en: 'Sales · all events' }, items: ['orders', 'tickets'] },
  { key: 'shared', label: { vi: 'Tài nguyên dùng chung', en: 'Shared resources' }, items: ['venues', 'members'] },
];

const navItemClass = (active: boolean) => `flex h-9 w-full items-center gap-2.5 rounded-lg px-2.5 text-left text-sm transition-colors ${active
  ? 'oc-selected font-medium text-[var(--tbx-ink)]'
  : 'text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface)] hover:text-[var(--tbx-ink)]'
} disabled:cursor-not-allowed disabled:opacity-40`;

function NavGroupLabel({ children }: { children: ReactNode }) {
  return <p className="px-2.5 pb-1.5 pt-4 text-[11px] font-semibold uppercase tracking-[0.06em] text-[var(--tbx-muted)]">{children}</p>;
}

function OrganizerSidebar({
  activeItem,
  onNavigate,
  locale,
  setLocale,
  mobile = false,
  onMobileNavigate,
  footer,
  eventContext,
}: {
  eventContext?: OrganizerEventContext;
  activeItem: OrganizerNavItem;
  onNavigate?: (item: OrganizerNavItem) => void;
  locale: 'vi' | 'en';
  setLocale: (locale: 'vi' | 'en') => void;
  mobile?: boolean;
  onMobileNavigate?: () => void;
  footer?: ReactNode;
}) {
  const [organizations, setOrganizations] = useState<{ id: string; displayName: string }[]>([]);
  const navigate = useNavigate();
  const [organizationId, setOrganizationId] = useState(getCurrentOrganizationId() ?? '');
  const { hasPermission } = useAuth();
  useEffect(() => {
    let active = true;
    void apiFetch<{ id: string; displayName: string }[]>('/api/v1/identity/my-organizations')
      .then((items) => {
        if (!active) return;
        setOrganizations(items);
        const current = getCurrentOrganizationId();
        const selected = items.find((item) => item.id === current)?.id ?? items[0]?.id;
        if (selected) {
          setOrganizationId(selected);
          if (selected !== current) setCurrentOrganizationId(selected);
        }
      })
      .catch(() => {
        // The optional organization selector can remain hidden on network failure.
      });
    return () => { active = false; };
  }, []);
  const available = NAV_ITEMS.filter((item) =>
    item.key === 'events' || item.key === activeItem ||
    (item.key === 'venues' && hasPermission('catalog.events.read.own')) ||
    (item.key === 'overview' && hasPermission('catalog.events.reports.read')) ||
    (item.key === 'orders' && hasPermission('catalog.events.reports.read')) ||
    (item.key === 'tickets' && hasPermission('catalog.events.attendees.read')) ||
    (item.key === 'members' && (
      hasPermission('identity.users.read.org') ||
      hasPermission('identity.roles.manage.org') ||
      hasPermission('identity.organizations.read.global') ||
      hasPermission('identity.organizations.manage.global')
    )),
  );
  const labels: Record<OrganizerNavItem, string> = locale === 'en'
    ? { overview: 'Overview', events: 'Events', venues: 'Venues & maps', orders: 'Orders', tickets: 'Ticket lookup', members: 'Members & roles', reports: 'Reports', terms: 'Organizer terms' }
    : { overview: 'Tổng quan', events: 'Sự kiện', venues: 'Địa điểm & sơ đồ', orders: 'Đơn hàng', tickets: 'Tra cứu vé', members: 'Thành viên & quyền', reports: 'Báo cáo', terms: 'Điều khoản' };
  const notes: Partial<Record<OrganizerNavItem, string>> = {};
  const displayOrganizationName = (displayName: string) => {
    const value = displayName.trim();
    if (!value || /^org[_-]?legalname$/i.test(value)) return locale === 'en' ? 'Organization' : 'Ban tổ chức';
    return value;
  };

  const currentOrganization = organizations.find((organization) => organization.id === organizationId);
  const organizationName = currentOrganization ? displayOrganizationName(currentOrganization.displayName || '') : (locale === 'en' ? 'Organization' : 'Ban tổ chức');
  const initials = organizationName.split(/\s+/).filter(Boolean).slice(0, 2).map((word) => word[0]?.toUpperCase()).join('') || 'TB';

  return (
    <aside className={`${mobile ? 'flex h-full w-72' : 'hidden w-[248px] lg:flex'} shrink-0 flex-col border-r border-[var(--tbx-border)] bg-[var(--tbx-bg)]`}>
      <div className="flex items-center gap-2.5 px-4 pb-3 pt-5">
        <span className="grid h-8 w-8 place-items-center rounded-lg bg-[var(--tbx-accent)] text-sm font-medium text-[var(--tbx-on-accent)]" aria-hidden="true">tb</span>
        <span className="text-[15px] font-medium text-[var(--tbx-ink)]">{locale === 'en' ? 'Organizer Center' : 'Trung tâm ban tổ chức'}</span>
      </div>

      {eventContext ? (
        <>
          <div className="px-4 pb-2">
            <Link to={eventContext.backTo} onClick={() => onMobileNavigate?.()} className="inline-flex max-w-full items-center gap-2 text-[13px] text-[var(--tbx-text-secondary)] transition-colors hover:text-[var(--tbx-ink)]">
              <ArrowLeft className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
              <span className="truncate">{eventContext.backLabel}</span>
            </Link>
          </div>
          <div className="px-3 pb-2">{eventContext.card}</div>
          <nav aria-label={eventContext.navLabel} className="min-h-0 flex-1 overflow-y-auto px-3 pb-2">
            {eventContext.groups.map((group) => (
              <div key={group.key} className="space-y-1">
                {group.label && <NavGroupLabel>{group.label}</NavGroupLabel>}
                {group.items.map((item) => (
                  <Link
                    key={item.key}
                    to={item.to}
                    onClick={() => onMobileNavigate?.()}
                    aria-current={item.active ? 'page' : undefined}
                    className={navItemClass(item.active)}
                  >
                    <item.icon className={`h-4 w-4 shrink-0 ${item.active ? 'text-[var(--tbx-ink)]' : 'text-[var(--tbx-muted)]'}`} strokeWidth={1.75} aria-hidden="true" />
                    {item.label}
                  </Link>
                ))}
              </div>
            ))}
          </nav>
        </>
      ) : (
        <>
      {/* Tổ chức đang thao tác: thẻ hiển thị, native select phủ lên để giữ bàn phím và trình đọc màn hình. */}
      <div className="px-3 pb-2">
        <div className="relative flex items-center gap-3 rounded-xl border border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-3 py-2.5">
          <span className="grid h-8 w-8 shrink-0 place-items-center rounded-lg bg-[var(--tbx-surface-muted)] text-xs font-medium text-[var(--tbx-ink)]" aria-hidden="true">{initials}</span>
          <span className="min-w-0 flex-1">
            <span className="block truncate text-sm font-medium text-[var(--tbx-ink)]">{organizationName}</span>
            <span className="block truncate text-xs text-[var(--tbx-muted)]">{locale === 'en' ? 'Current organization' : 'Tổ chức đang thao tác'}</span>
          </span>
          <ChevronsUpDown className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />
          {organizations.length > 0 && (
            <select aria-label={locale === 'en' ? 'Organization' : 'Tổ chức'} value={organizationId} onChange={(event) => {
              const nextOrganizationId = event.target.value;
              setOrganizationId(nextOrganizationId);
              setCurrentOrganizationId(nextOrganizationId);
              if (nextOrganizationId !== organizationId && window.location.pathname.startsWith('/org/')) navigate('/my-events');
            }} className="absolute inset-0 h-full w-full cursor-pointer opacity-0">
              {organizations.map((organization) => <option key={organization.id} value={organization.id}>{displayOrganizationName(organization.displayName || '')}</option>)}
            </select>
          )}
        </div>
      </div>

      <nav aria-label={locale === 'en' ? 'Organizer' : 'Ban tổ chức'} className="min-h-0 flex-1 overflow-y-auto px-3 pb-2">
        {NAV_GROUPS.map((group) => {
          const items = available.filter((item) => group.items.includes(item.key));
          if (items.length === 0) return null;
          return (
            <div key={group.key} className="space-y-1">
              {group.label && <NavGroupLabel>{group.label[locale]}</NavGroupLabel>}
              {items.map((item) => {
                // Không có onNavigate VÀ không có đường đi mặc định ⇒ không đi đâu được. Hiện
                // disabled + lý do, tuyệt đối không render một nút bấm không phản hồi.
                const go = onNavigate || item.to
                  ? () => {
                    if (onNavigate) onNavigate(item.key);
                    else if (item.key === 'members' && item.to?.startsWith('/admin')) navigate(`${item.to}?orgId=${encodeURIComponent(organizationId)}`);
                    else navigate(item.to!);
                  }
                  : undefined;
                const active = activeItem === item.key;
                return (
                  <button
                    key={item.key}
                    type="button"
                    onClick={() => { go?.(); onMobileNavigate?.(); }}
                    disabled={!go}
                    title={go ? notes[item.key] : (notes[item.key] ?? (locale === 'en' ? 'No page available yet' : 'Chưa có màn hình cho mục này'))}
                    aria-current={active ? 'page' : undefined}
                    className={navItemClass(active)}
                  >
                    <item.icon className={`h-4 w-4 shrink-0 ${active ? 'text-[var(--tbx-ink)]' : 'text-[var(--tbx-muted)]'}`} strokeWidth={1.75} aria-hidden="true" />
                    {labels[item.key]}
                  </button>
                );
              })}
            </div>
          );
        })}
      </nav>
        </>
      )}

      <div className="border-t border-[var(--tbx-border)] px-3 py-3">
        <label className="relative flex h-9 items-center gap-2.5 rounded-lg px-2.5 text-sm text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface)]">
          <Languages className="h-4 w-4 text-[var(--tbx-muted)]" strokeWidth={1.75} aria-hidden="true" />
          <span className="sr-only">{locale === 'en' ? 'Language' : 'Ngôn ngữ'}</span>
          <select
            id={mobile ? 'organizer-language-mobile' : 'organizer-language'}
            aria-label={locale === 'en' ? 'Language' : 'Ngôn ngữ'}
            value={locale}
            onChange={(event) => setLocale(event.target.value as 'vi' | 'en')}
            className="min-w-0 flex-1 cursor-pointer appearance-none bg-transparent text-sm text-[var(--tbx-text-secondary)] outline-none [&>option]:bg-[var(--tbx-surface)]"
          >
            <option value="vi">Tiếng Việt</option>
            <option value="en">English</option>
          </select>
        </label>
        {footer}
      </div>
    </aside>
  );
}

// ============================================================
// Account dropdown (avatar) — lấy đúng thông tin từ session
// ============================================================

function AccountMenu({
  userName,
  locale,
  onNavigateAccount,
  onLogout,
}: {
  userName?: string;
  locale: 'vi' | 'en';
  onNavigateAccount?: () => void;
  onLogout?: () => void;
}) {
  const [open, setOpen] = useState(false);
  const label = userName?.trim() || (locale === 'en' ? 'Account' : 'Tài khoản');
  const initial = label.slice(0, 1).toUpperCase();
  const itemClass = 'flex h-9 w-full items-center gap-2.5 rounded-lg px-2.5 text-left text-sm text-[var(--tbx-ink)] transition-colors hover:bg-[var(--tbx-surface-muted)]';

  return (
    <div className="relative mt-1">
      <button
        type="button"
        aria-label={locale === 'en' ? 'Account' : 'Tài khoản'}
        aria-expanded={open}
        onClick={() => setOpen((v) => !v)}
        className="flex w-full items-center gap-2.5 rounded-lg px-2 py-2 text-left transition-colors hover:bg-[var(--tbx-surface)]"
      >
        <span className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-[var(--tbx-warning)] text-xs font-medium text-[#1a1406]" aria-hidden="true">{initial}</span>
        <span className="min-w-0 truncate text-sm font-medium text-[var(--tbx-ink)]">{label}</span>
      </button>

      {open && (
        <div className="absolute bottom-12 left-0 z-50 w-full rounded-xl border border-[var(--tbx-border-strong)] bg-[var(--tbx-surface-elevated)] p-1 shadow-[0_8px_24px_rgba(0,0,0,0.4)]">
          <button type="button" onClick={() => { setOpen(false); onNavigateAccount?.(); }} className={itemClass}>
            <User className="h-4 w-4 text-[var(--tbx-muted)]" aria-hidden="true" />
            {locale === 'en' ? 'My account' : 'Tài khoản của tôi'}
          </button>
          <button type="button" onClick={() => { setOpen(false); onLogout?.(); }} className={itemClass}>
            <LogOut className="h-4 w-4 text-[var(--tbx-muted)]" aria-hidden="true" />
            {locale === 'en' ? 'Sign out' : 'Đăng xuất'}
          </button>
        </div>
      )}
    </div>
  );
}

// ============================================================
// OrganizerLayout — shell dùng chung (sidebar + header)
// ============================================================

export default function OrganizerLayout({
  activeItem,
  title,
  headerCenter,
  headerActions,
  onCreateEvent,
  onNavigate,
  onNavigateAccount,
  onLogout,
  children,
  hideSidebar = false,
  eventContext,
}: OrganizerLayoutProps) {
  // displayName từ /api/v1/account/profile, fallback userName → email → "Tài khoản".
  // Không dùng session.subject (user id) làm tên hiển thị.
  const userName = useAccountDisplayName();
  const { locale, setLocale } = useOrganizerLocale();
  const [mobileOpen, setMobileOpen] = useState(false);
  const menuButtonRef = useRef<HTMLButtonElement>(null);
  const [sheet, setSheet] = useState<'sections' | 'events' | null>(null);
  const closeSheet = useCallback(() => setSheet(null), []);
  const closeMobileMenu = useCallback(() => {
    setMobileOpen(false);
    window.requestAnimationFrame(() => menuButtonRef.current?.focus());
  }, []);

  // Arc components read their theme from <html>, same as the admin layout.
  useEffect(() => {
    const root = document.documentElement;
    const previousTheme = root.getAttribute('data-theme');
    const previousAccent = root.getAttribute('data-accent');
    root.setAttribute('data-theme', 'dark');
    root.setAttribute('data-accent', 'green');
    return () => {
      if (previousTheme === null) root.removeAttribute('data-theme');
      else root.setAttribute('data-theme', previousTheme);
      if (previousAccent === null) root.removeAttribute('data-accent');
      else root.setAttribute('data-accent', previousAccent);
    };
  }, []);

  useEffect(() => {
    if (!mobileOpen) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        closeMobileMenu();
        return;
      }
      if (event.key !== 'Tab') return;
      const dialog = document.getElementById('organizer-mobile-nav');
      const focusable = dialog?.querySelectorAll<HTMLElement>('button:not(:disabled), select:not(:disabled), a[href], [tabindex="0"]');
      if (!focusable?.length) return;
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    };
    document.addEventListener('keydown', onKeyDown);
    window.requestAnimationFrame(() => document.querySelector<HTMLButtonElement>('#organizer-mobile-nav button:not(:disabled)')?.focus());
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [mobileOpen, closeMobileMenu]);

  const account = (
    <AccountMenu userName={userName} locale={locale} onNavigateAccount={onNavigateAccount} onLogout={onLogout} />
  );

  return (
    <div className="oc flex h-screen overflow-hidden">
      {!hideSidebar && (
        <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} footer={account} eventContext={eventContext} />
      )}
      {!hideSidebar && mobileOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <button type="button" aria-label={locale === 'en' ? 'Close menu' : 'Đóng menu'} onClick={closeMobileMenu} className="absolute inset-0 bg-black/70" />
          <div id="organizer-mobile-nav" role="dialog" aria-modal="true" aria-label={locale === 'en' ? 'Organizer navigation' : 'Điều hướng ban tổ chức'} className="absolute inset-y-0 left-0">
            <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} mobile onMobileNavigate={closeMobileMenu} footer={account} eventContext={eventContext} />
          </div>
        </div>
      )}

      <div className="flex min-w-0 flex-1 flex-col overflow-hidden">
        <header className="flex h-16 shrink-0 items-center justify-between gap-3 border-b border-[var(--tbx-border)] px-4 sm:px-8">
          {!hideSidebar && eventContext && (
            // Mobile trong một sự kiện: "←" về danh sách, tên sự kiện và nút đổi sự kiện thay cho hamburger.
            <div className="flex min-w-0 flex-1 items-center gap-1 lg:hidden">
              <Link to={eventContext.backTo} aria-label={eventContext.backLabel} className="grid h-10 w-10 shrink-0 place-items-center rounded-lg text-[var(--tbx-ink)] hover:bg-[var(--tbx-surface)]">
                <ArrowLeft className="h-5 w-5" aria-hidden="true" />
              </Link>
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-semibold text-[var(--tbx-ink)]">{eventContext.mobile.title}</p>
                {eventContext.mobile.meta && (
                  <p className="flex items-center gap-1.5 truncate text-[11px] text-[var(--tbx-muted)]">
                    {eventContext.mobile.statusTone && <span className="h-1.5 w-1.5 shrink-0 rounded-full" style={{ background: eventContext.mobile.statusTone }} aria-hidden="true" />}
                    <span className="truncate">{eventContext.mobile.meta}</span>
                  </p>
                )}
              </div>
              {eventContext.mobile.events.length > 1 && (
                <button type="button" aria-label={locale === 'en' ? 'Switch event' : 'Đổi sự kiện'} aria-haspopup="dialog" aria-expanded={sheet === 'events'} onClick={() => setSheet('events')} className="grid h-10 w-10 shrink-0 place-items-center rounded-lg text-[var(--tbx-muted)] hover:bg-[var(--tbx-surface)]">
                  <ChevronsUpDown className="h-[18px] w-[18px]" aria-hidden="true" />
                </button>
              )}
            </div>
          )}
          <div className={`min-w-0 flex-1 items-center gap-2 ${!hideSidebar && eventContext ? 'hidden lg:flex' : 'flex'}`}>
            {!hideSidebar && !eventContext && (
              <button ref={menuButtonRef} type="button" aria-label={locale === 'en' ? 'Open menu' : 'Mở menu'} aria-expanded={mobileOpen} aria-controls="organizer-mobile-nav" onClick={() => setMobileOpen(true)} className="grid h-9 w-9 shrink-0 place-items-center rounded-lg border border-[var(--tbx-border)] text-[var(--tbx-ink)] lg:hidden">
                <Menu className="h-4 w-4" aria-hidden="true" />
              </button>
            )}
            <div className="min-w-0 flex-1 text-sm">{title}</div>
          </div>

          {headerCenter && (
            <div className="hidden flex-1 justify-center md:flex">{headerCenter}</div>
          )}

          {/* KHÔNG đặt overflow ở đây: vùng overflow cắt mọi menu xổ xuống bên trong. */}
          <div className="flex shrink-0 items-center justify-end gap-2.5">
            {headerActions ?? (
              onCreateEvent && (
                <OcButton variant="primary" size="sm" onClick={onCreateEvent}>
                  {locale === 'en' ? 'Create event' : 'Tạo sự kiện'}
                  <Plus className="h-4 w-4" aria-hidden="true" />
                </OcButton>
              )
            )}
            {hideSidebar && account}
          </div>
        </header>

        <main className="flex-1 overflow-y-auto">
          {!hideSidebar && eventContext && (() => {
            const current = eventContext.groups.flatMap((group) => group.items).find((item) => item.active);
            const count = eventContext.groups.reduce((total, group) => total + group.items.length, 0);
            const CurrentIcon = current?.icon ?? LayoutDashboard;
            return (
              <div className="px-4 pt-3 lg:hidden">
                <button type="button" aria-haspopup="dialog" aria-expanded={sheet === 'sections'} onClick={() => setSheet('sections')} className="flex h-11 w-full items-center gap-2.5 rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-3 text-left">
                  <CurrentIcon className="h-4 w-4 shrink-0 text-[var(--tbx-ink)]" strokeWidth={1.75} aria-hidden="true" />
                  <span className="min-w-0 flex-1 truncate text-sm font-semibold text-[var(--tbx-ink)]">{current?.label ?? eventContext.navLabel}</span>
                  <span className="text-xs text-[var(--tbx-muted)]">{count} {locale === 'en' ? 'sections' : 'mục'}</span>
                  <ChevronDown className="h-4 w-4 shrink-0 text-[var(--tbx-muted)]" aria-hidden="true" />
                </button>
              </div>
            );
          })()}
          {children}
        </main>
        {!hideSidebar && eventContext && sheet === 'sections' && (
          <BottomSheet id="organizer-event-sections" title={locale === 'en' ? 'Go to a section' : 'Chuyển mục trong sự kiện'} onClose={closeSheet}>
            <nav aria-label={eventContext.navLabel}>
              {eventContext.groups.map((group) => (
                <div key={group.key} className="space-y-0.5">
                  {group.label && <NavGroupLabel>{group.label}</NavGroupLabel>}
                  {group.items.map((item) => (
                    <Link key={item.key} to={item.to} onClick={closeSheet} aria-current={item.active ? 'page' : undefined} className={`${navItemClass(item.active)} h-11 text-[15px]`}>
                      <item.icon className={`h-[18px] w-[18px] shrink-0 ${item.active ? 'text-[var(--tbx-ink)]' : 'text-[var(--tbx-muted)]'}`} strokeWidth={1.75} aria-hidden="true" />
                      <span className="flex-1">{item.label}</span>
                      {item.active && <Check className="h-4 w-4 text-[var(--tbx-accent)]" aria-hidden="true" />}
                    </Link>
                  ))}
                </div>
              ))}
            </nav>
            <div className="mt-4 border-t border-[var(--tbx-border)] pt-3">{account}</div>
          </BottomSheet>
        )}
        {!hideSidebar && eventContext && sheet === 'events' && (
          <BottomSheet id="organizer-event-switcher" title={locale === 'en' ? 'Switch event' : 'Đổi sự kiện'} onClose={closeSheet}>
            <p className="pb-3 text-xs text-[var(--tbx-muted)]">
              {locale === 'en' ? 'You stay on the same section.' : 'Giữ nguyên mục đang xem.'}
            </p>
            <ul className="space-y-1.5">
              {eventContext.mobile.events.map((event) => {
                const active = event.id === eventContext.mobile.currentEventId;
                return (
                  <li key={event.id}>
                    <button type="button" aria-current={active ? 'true' : undefined} onClick={() => { closeSheet(); if (!active) eventContext.mobile.onSwitch(event.id); }} className={`flex w-full items-center gap-3 rounded-[10px] border border-[var(--tbx-border)] p-2.5 text-left ${active ? 'bg-[var(--tbx-surface-elevated)]' : 'hover:bg-[var(--tbx-surface-elevated)]'}`}>
                      <span className="min-w-0 flex-1">
                        <span className="block truncate text-[13px] font-semibold text-[var(--tbx-ink)]">{event.title}</span>
                        {event.meta && <span className="oc-mono block truncate text-[11px] text-[var(--tbx-muted)]">{event.meta}</span>}
                      </span>
                      {active && <Check className="h-4 w-4 shrink-0 text-[var(--tbx-accent)]" aria-hidden="true" />}
                    </button>
                  </li>
                );
              })}
            </ul>
            <Link to={eventContext.backTo} onClick={closeSheet} className="mt-3 flex h-10 items-center justify-center gap-2 text-[13px] font-medium text-[var(--tbx-text-secondary)] hover:text-[var(--tbx-ink)]">
              <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
              {eventContext.backLabel}
            </Link>
          </BottomSheet>
        )}
      </div>
    </div>
  );
}
