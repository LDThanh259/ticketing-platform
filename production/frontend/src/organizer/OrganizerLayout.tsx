import { useCallback, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import {
  CalendarDays,
  ChevronsUpDown,
  LayoutDashboard,
  Languages,
  LogOut,
  MapPin,
  Menu,
  Plus,
  ReceiptText,
  ScanLine,
  User,
  Users,
} from 'lucide-react';
import './organizer.css';
import { OcButton } from './ui';
import { apiFetch } from '../shared/apiClient.v2';
import { useNavigate } from 'react-router-dom';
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
  { key: 'tickets', icon: ScanLine, to: ORGANIZER_NAV_ROUTES.tickets },
  { key: 'venues', icon: MapPin, to: ORGANIZER_NAV_ROUTES.venues },
  { key: 'members', icon: Users, to: ORGANIZER_NAV_ROUTES.members },
];

function OrganizerSidebar({
  activeItem,
  onNavigate,
  locale,
  setLocale,
  mobile = false,
  onMobileNavigate,
  footer,
}: {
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
    ? { overview: 'Overview', events: 'Events', venues: 'Venues', orders: 'Orders', tickets: 'Tickets & check-in', members: 'Members', reports: 'Reports', terms: 'Organizer terms' }
    : { overview: 'Tổng quan', events: 'Sự kiện', venues: 'Địa điểm', orders: 'Đơn hàng', tickets: 'Vé & check-in', members: 'Thành viên', reports: 'Báo cáo', terms: 'Điều khoản' };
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

      <nav aria-label={locale === 'en' ? 'Organizer' : 'Ban tổ chức'} className="min-h-0 flex-1 space-y-1 overflow-y-auto px-3 py-2">
        {available.map((item) => {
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
              className={`flex h-9 w-full items-center gap-2.5 rounded-lg px-2.5 text-left text-sm transition-colors ${active
                  ? 'oc-selected font-medium text-[var(--tbx-ink)]'
                  : 'text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface)] hover:text-[var(--tbx-ink)]'
                } disabled:cursor-not-allowed disabled:opacity-40`}
            >
              <item.icon className={`h-4 w-4 shrink-0 ${active ? 'text-[var(--tbx-ink)]' : 'text-[var(--tbx-muted)]'}`} strokeWidth={1.75} aria-hidden="true" />
              {labels[item.key]}
            </button>
          );
        })}
      </nav>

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
}: OrganizerLayoutProps) {
  // displayName từ /api/v1/account/profile, fallback userName → email → "Tài khoản".
  // Không dùng session.subject (user id) làm tên hiển thị.
  const userName = useAccountDisplayName();
  const { locale, setLocale } = useOrganizerLocale();
  const [mobileOpen, setMobileOpen] = useState(false);
  const menuButtonRef = useRef<HTMLButtonElement>(null);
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
        <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} footer={account} />
      )}
      {!hideSidebar && mobileOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <button type="button" aria-label={locale === 'en' ? 'Close menu' : 'Đóng menu'} onClick={closeMobileMenu} className="absolute inset-0 bg-black/70" />
          <div id="organizer-mobile-nav" role="dialog" aria-modal="true" aria-label={locale === 'en' ? 'Organizer navigation' : 'Điều hướng ban tổ chức'} className="absolute inset-y-0 left-0">
            <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} mobile onMobileNavigate={closeMobileMenu} footer={account} />
          </div>
        </div>
      )}

      <div className="flex min-w-0 flex-1 flex-col overflow-hidden">
        <header className="flex h-16 shrink-0 items-center justify-between gap-3 border-b border-[var(--tbx-border)] px-4 sm:px-8">
          <div className="flex min-w-0 flex-1 items-center gap-2">
            {!hideSidebar && (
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

        <main className="flex-1 overflow-y-auto">{children}</main>
      </div>
    </div>
  );
}
