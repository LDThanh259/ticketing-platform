import { useCallback, useEffect, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import {
  ChevronDown,
  ClipboardList,
  LayoutDashboard,
  LogOut,
  MapPin,
  Menu,
  PieChart,
  Plus,
  Ticket,
  User,
  Users,
} from 'lucide-react';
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
  members: '/admin/orgs',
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
const NAV_ITEMS: { key: OrganizerNavItem; icon: typeof PieChart; to?: string }[] = [
  { key: 'overview', icon: LayoutDashboard, to: ORGANIZER_NAV_ROUTES.overview },
  { key: 'events', icon: PieChart, to: ORGANIZER_NAV_ROUTES.events },
  { key: 'venues', icon: MapPin, to: ORGANIZER_NAV_ROUTES.venues },
  { key: 'orders', icon: ClipboardList, to: ORGANIZER_NAV_ROUTES.orders },
  { key: 'tickets', icon: Ticket, to: ORGANIZER_NAV_ROUTES.tickets },
  { key: 'members', icon: Users, to: ORGANIZER_NAV_ROUTES.members },
];

function OrganizerSidebar({
  activeItem,
  onNavigate,
  locale,
  setLocale,
  mobile = false,
  onMobileNavigate,
}: {
  activeItem: OrganizerNavItem;
  onNavigate?: (item: OrganizerNavItem) => void;
  locale: 'vi' | 'en';
  setLocale: (locale: 'vi' | 'en') => void;
  mobile?: boolean;
  onMobileNavigate?: () => void;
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
    ? { overview: 'Overview', events: 'My events', venues: 'Venues', orders: 'Orders', tickets: 'Tickets & check-in', members: 'Organization members', reports: 'Reports', terms: 'Organizer terms' }
    : { overview: 'Tổng quan', events: 'Sự kiện của tôi', venues: 'Địa điểm', orders: 'Đơn hàng', tickets: 'Vé & check-in', members: 'Thành viên tổ chức', reports: 'Báo cáo', terms: 'Điều khoản' };
  const notes: Partial<Record<OrganizerNavItem, string>> = {};
  const displayOrganizationName = (displayName: string) => {
    const value = displayName.trim();
    if (!value || /^org[_-]?legalname$/i.test(value)) return locale === 'en' ? 'Organization' : 'Ban tổ chức';
    return value;
  };

  return (
    <aside className={`${mobile ? 'flex h-full w-72' : 'hidden w-60 lg:flex'} shrink-0 flex-col border-r border-[#1f2937] bg-[#111419]`}>
      {/* Header: logo + dropdown */}
      <div className="flex items-center justify-between border-b border-[#1f2937] px-5 py-5">
        <div className="flex items-center gap-2.5">
          <div className="grid h-8 w-8 place-items-center rounded-lg bg-[#22c55e] text-sm font-black text-black">
            tb
          </div>
          <span className="text-sm font-black uppercase tracking-wide text-white">
            Organizer Center
          </span>
        </div>
        {organizations.length > 0 ? (
          <select aria-label={locale === 'en' ? 'Organization' : 'Tổ chức'} value={organizationId} onChange={(event) => {
            const nextOrganizationId = event.target.value;
            setOrganizationId(nextOrganizationId);
            setCurrentOrganizationId(nextOrganizationId);
            if (nextOrganizationId !== organizationId && window.location.pathname.startsWith('/org/')) navigate('/my-events');
          }} className="max-w-36 rounded bg-[#1c212b] px-2 py-1.5 text-xs text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]">
            {organizations.map((organization) => <option key={organization.id} value={organization.id}>{displayOrganizationName(organization.displayName || '')}</option>)}
          </select>
        ) : <ChevronDown className="h-4 w-4 text-[#9ca3af]" />}
      </div>

      {/* Menu — chỉ mục có nơi để đi */}
      <nav className="min-h-0 flex-1 space-y-1 overflow-y-auto px-3 py-4">
        {available.map((item) => {
          // Không có onNavigate VÀ không có đường đi mặc định ⇒ không đi đâu được. Hiện
          // disabled + lý do, tuyệt đối không render một nút bấm không phản hồi.
          const go = onNavigate || item.to
            ? () => {
              if (onNavigate) onNavigate(item.key);
              else if (item.key === 'members') navigate(`${item.to}?orgId=${encodeURIComponent(organizationId)}`);
              else navigate(item.to!);
            }
            : undefined;
          return (
            <button
              key={item.key}
              type="button"
              onClick={() => { go?.(); onMobileNavigate?.(); }}
              disabled={!go}
              title={go ? notes[item.key] : (notes[item.key] ?? (locale === 'en' ? 'No page available yet' : 'Chưa có màn hình cho mục này'))}
              aria-current={activeItem === item.key ? 'page' : undefined}
              className={`flex w-full items-center gap-3 rounded-lg px-3 py-2.5 text-left text-[13px] font-semibold transition ${activeItem === item.key
                  ? 'bg-[#22c55e]/10 text-[#22c55e]'
                  : 'text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
                } disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:bg-transparent`}
            >
              <item.icon className="h-4 w-4 shrink-0" />
              {labels[item.key]}
            </button>
          );
        })}
      </nav>

      {/* Footer: language selector */}
      <div className="border-t border-[#1f2937] px-5 py-4">
        <div className="flex items-center justify-between gap-3 text-xs text-[#9ca3af]">
          <label htmlFor="organizer-language">{locale === 'en' ? 'Language' : 'Ngôn ngữ'}</label>
          <select
            id="organizer-language"
            value={locale}
            onChange={(event) => setLocale(event.target.value as 'vi' | 'en')}
            className="rounded-md border border-[#374151] bg-[#1f2937] px-2.5 py-1.5 text-xs font-semibold text-white outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e]"
          >
            <option value="vi">Tiếng Việt</option>
            <option value="en">English</option>
          </select>
        </div>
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

  return (
    <div className="relative">
      <button
        type="button"
        aria-label={locale === 'en' ? 'Account' : 'Tài khoản'}
        onClick={() => setOpen((v) => !v)}
        className="flex h-9 items-center gap-2 rounded-full border border-[#1f2937] bg-[#1c212b] py-1 pl-1 pr-2.5 transition hover:border-[#22c55e]"
      >
        <span className="grid h-7 w-7 place-items-center rounded-full bg-gradient-to-br from-amber-400 to-orange-500 text-[11px] font-black text-white">
          {initial}
        </span>
        <span className="hidden max-w-28 truncate text-xs font-semibold text-white sm:block">
          {label}
        </span>
      </button>

      {open && (
        <div className="absolute right-0 top-12 z-50 w-56 overflow-hidden rounded-lg bg-[#1c212b] py-2 shadow-2xl ring-1 ring-[#2d323f]">
          <div className="border-b border-[#2d323f] px-4 py-2.5">
            <p className="truncate text-xs font-bold text-white">{label}</p>
            <p className="mt-0.5 text-xs text-[#9ca3af]">{locale === 'en' ? 'Signed in' : 'Đã đăng nhập'}</p>
          </div>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              onNavigateAccount?.();
            }}
            className="flex w-full items-center gap-3 px-4 py-2.5 text-left text-sm text-[#d1d5db] transition hover:bg-[#2d323f] hover:text-white"
          >
            <User className="h-4 w-4 text-[#9ca3af]" />
            {locale === 'en' ? 'My account' : 'Tài khoản của tôi'}
          </button>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              onLogout?.();
            }}
            className="flex w-full items-center gap-3 px-4 py-2.5 text-left text-sm text-[#d1d5db] transition hover:bg-[#2d323f] hover:text-white"
          >
            <LogOut className="h-4 w-4 text-[#9ca3af]" />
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

  return (
    <div className="flex h-screen overflow-hidden bg-[#111419] text-white">
      {/* ── LEFT SIDEBAR ── */}
      {!hideSidebar && (
        <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} />
      )}
      {!hideSidebar && mobileOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <button type="button" aria-label={locale === 'en' ? 'Close menu' : 'Đóng menu'} onClick={closeMobileMenu} className="absolute inset-0 bg-black/70" />
          <div id="organizer-mobile-nav" role="dialog" aria-modal="true" aria-label={locale === 'en' ? 'Organizer navigation' : 'Điều hướng ban tổ chức'} className="absolute inset-y-0 left-0 shadow-2xl">
            <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} locale={locale} setLocale={setLocale} mobile onMobileNavigate={closeMobileMenu} />
          </div>
        </div>
      )}

      {/* ── MAIN COLUMN ── */}
      <div className="flex min-w-0 flex-1 flex-col overflow-hidden">
        {/* Top bar */}
        <header className="flex h-16 shrink-0 items-center justify-between gap-3 border-b border-[#1f2937] bg-[#111419] px-5 sm:px-7">
          <div className="flex min-w-0 flex-1 items-center gap-2">
            {!hideSidebar && (
              <button ref={menuButtonRef} type="button" aria-label={locale === 'en' ? 'Open menu' : 'Mở menu'} aria-expanded={mobileOpen} aria-controls="organizer-mobile-nav" onClick={() => setMobileOpen(true)} className="grid h-9 w-9 shrink-0 place-items-center rounded-lg border border-[#374151] text-[#e5e7eb] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#22c55e] lg:hidden">
                <Menu className="h-4 w-4" aria-hidden="true" />
              </button>
            )}
            <div className="min-w-0 flex-1">{title}</div>
          </div>

          {headerCenter && (
            <div className="hidden flex-1 justify-center md:flex">{headerCenter}</div>
          )}

          {/* KHÔNG đặt overflow ở đây. CSS không cho một vùng vừa `visible` vừa `hidden`:
              `overflow-x-auto` ngầm biến overflow-y thành `auto`, và vùng đó trở thành
              containing block cắt mọi menu xổ xuống bên trong — tức là dropdown tài
              khoản bị khuất và sinh scrollbar. Tiêu đề bên trái đã có `truncate`, nên
              tràn ngang đã được xử lý sẵn ở đó. */}
          <div className="flex shrink-0 items-center justify-end gap-2.5">
            {headerActions ?? (
              onCreateEvent && (
                <button
                  type="button"
                  onClick={onCreateEvent}
                  className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
                >
                  <Plus className="h-4 w-4" strokeWidth={3} />
                  {locale === 'en' ? 'Create event' : 'Tạo sự kiện'}
                </button>
              )
            )}
            <AccountMenu
              userName={userName}
              locale={locale}
              onNavigateAccount={onNavigateAccount}
              onLogout={onLogout}
            />
          </div>
        </header>

        {/* Scrollable content */}
        <main className="flex-1 overflow-y-auto">{children}</main>
      </div>
    </div>
  );
}
