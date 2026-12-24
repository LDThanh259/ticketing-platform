import { useEffect, useState } from 'react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import { MonitorSmartphone, ShieldCheck, Ticket, Timer, UserRound, type LucideIcon } from 'lucide-react';
import { bookingApi } from '../shared/bookingApi';
import { useAccountLanguage } from './AccountSettingsContext';
import './account-settings.css';

const devicesEnabled = import.meta.env.VITE_ACCOUNT_DEVICES_ENABLED === 'true';

type NavItem = { to: string; label: string; icon: LucideIcon; meta?: string; end?: boolean };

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
  const pendingCount = usePendingCount(pathname.split('/')[2] ?? '');
  const groups: { label: string; items: NavItem[] }[] = [
    {
      label: nav.purchases,
      items: [
        { to: '/account/tickets', label: nav.tickets, icon: Ticket },
        { to: '/account/pending', label: nav.pending, icon: Timer, end: true, meta: pendingCount ? String(pendingCount) : undefined },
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
        </aside>
        <div className="account-settings-content" key={pathname}>
          <Outlet />
        </div>
      </div>
    </div>
  );
}
