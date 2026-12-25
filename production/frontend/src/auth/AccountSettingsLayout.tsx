import { Suspense, useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Clock3, LogOut, MonitorSmartphone, ShieldCheck, Ticket, UserRound, type LucideIcon } from 'lucide-react';
import { useAuth } from '../shared/auth';
import { bookingApi } from '../shared/bookingApi';
import { LoadingState } from '../components/ui/LoadingState';
import { useAccountLanguage } from './AccountSettingsContext';
import './account-settings.css';

const devicesEnabled = import.meta.env.VITE_ACCOUNT_DEVICES_ENABLED === 'true';

type NavItem = { to: string; label: string; icon: LucideIcon; meta?: string; end?: boolean };

const UUID = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;

/** Tên hiển thị của phiên; nghe sự kiện đổi tên từ trang Hồ sơ để sidebar cập nhật ngay. */
function useAccountIdentity() {
  const { session } = useAuth();
  const [renamed, setRenamed] = useState('');
  useEffect(() => {
    const onUpdated = (event: Event) => {
      const name = (event as CustomEvent<{ displayName?: string | null }>).detail?.displayName?.trim();
      if (name) setRenamed(name);
    };
    window.addEventListener('ticketing:account-profile-updated', onUpdated);
    return () => window.removeEventListener('ticketing:account-profile-updated', onUpdated);
  }, []);
  const raw = renamed || session?.userName?.trim() || '';
  const name = raw && !UUID.test(raw) ? raw : '';
  const email = session?.email?.trim() || '';
  const source = name || email;
  const initials = source.split(/[\s@._-]+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join('').toUpperCase() || 'T';
  return { name, email, initials };
}

/** Số lượt còn giữ chỗ, làm mới khi đổi mục tài khoản. Lỗi thì ẩn số, không chặn điều hướng. */
function usePendingCount(section: string): number | null {
  const [count, setCount] = useState<number | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    bookingApi
      .listPendingCheckouts(controller.signal)
      .then((result) => {
        if (controller.signal.aborted) return;
        const serverNow = Date.parse(result.serverTime);
        setCount(result.items.filter((item) => item.status !== 'Expired' && Date.parse(item.expiresAt) > serverNow).length);
      })
      .catch(() => {
        if (!controller.signal.aborted) setCount(null);
      });
    return () => controller.abort();
  }, [section]);
  return count;
}

export function AccountSettingsLayout() {
  const { pathname } = useLocation();
  const { messages } = useAccountLanguage();
  const nav = messages.common;
  const section = pathname.split('/')[2] ?? '';
  const pendingCount = usePendingCount(section);
  const identity = useAccountIdentity();
  const { logout } = useAuth();
  const navigate = useNavigate();
  const signOut = () => { void logout().then((ok) => { if (ok) navigate('/'); }); };
  const groups: { label: string; items: NavItem[] }[] = [
    {
      label: nav.purchases,
      items: [
        { to: '/account/tickets', label: nav.tickets, icon: Ticket },
        { to: '/account/pending', label: nav.pending, icon: Clock3, end: true, meta: pendingCount ? String(pendingCount) : undefined },
      ],
    },
    {
      label: nav.accountGroup,
      items: [
        { to: '/account/profile', label: nav.profile, icon: UserRound, end: true },
        { to: '/account/security', label: nav.security, icon: ShieldCheck, end: true },
        { to: '/account/devices', label: nav.devices, icon: MonitorSmartphone, end: true, meta: devicesEnabled ? undefined : nav.comingSoon },
      ],
    },
  ];

  return (
    <div className="account-settings-shell">
      <div className="account-settings-grid">
        <aside className="account-settings-sidebar">
          <div className="account-settings-identity">
            <span className="account-settings-avatar" aria-hidden="true">{identity.initials}</span>
            <span className="account-settings-identity-copy">
              <strong>{identity.name || identity.email || nav.account}</strong>
              {identity.name && identity.email ? <span>{identity.email}</span> : null}
            </span>
          </div>
          <nav className="account-settings-nav" aria-label={nav.account}>
            {groups.map((group) => (
              <div className="account-settings-nav-group" key={group.label}>
                <p className="account-settings-nav-heading">{group.label}</p>
                {group.items.map(({ to, label, icon: Icon, meta, end }) => (
                  <NavLink
                    key={to}
                    to={to}
                    end={end}
                    className={({ isActive }) => `account-settings-nav-link${isActive ? ' is-active' : ''}`}
                  >
                    <Icon className="account-settings-nav-icon" aria-hidden="true" />
                    <span className="account-settings-nav-label">{label}</span>
                    {meta ? <span className="account-settings-nav-meta">{meta}</span> : null}
                  </NavLink>
                ))}
              </div>
            ))}
          </nav>
          <button type="button" className="account-settings-signout" onClick={signOut}>
            <LogOut className="account-settings-nav-icon" aria-hidden="true" />
            {nav.signOut}
          </button>
        </aside>
        {/* Suspense riêng cho nội dung: trang con tải lười không còn thay cả sidebar bằng màn chờ.
            Khóa theo mục (tickets, profile…) để đổi vé trong cùng mục không tải lại danh sách. */}
        <div className="account-settings-content" key={section}>
          <Suspense fallback={<LoadingState />}>
            <Outlet />
          </Suspense>
        </div>
      </div>
    </div>
  );
}
