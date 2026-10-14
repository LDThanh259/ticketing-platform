import { NavLink, Outlet, useLocation } from 'react-router-dom';
import { LockKeyhole, MonitorSmartphone, UserRound } from 'lucide-react';
import { useAccountLanguage } from './AccountSettingsContext';
import './account-settings.css';

const devicesEnabled = import.meta.env.VITE_ACCOUNT_DEVICES_ENABLED === 'true';

export function AccountSettingsLayout() {
  const { pathname } = useLocation();
  const { locale, setLocale, messages } = useAccountLanguage();
  const nav = messages.common;
  const items = [
    { to: '/account/profile', label: nav.profile, icon: UserRound },
    { to: '/account/security', label: nav.security, icon: LockKeyhole },
    { to: '/account/devices', label: nav.devices, icon: MonitorSmartphone, soon: !devicesEnabled },
  ];

  return (
    <div className={`account-settings-shell${pathname.startsWith('/account/tickets') ? ' account-settings-shell--tickets' : ''}`}>
      <div className="account-settings-language" aria-label={messages.layout.language}>
        <span>{messages.layout.language}</span>
        <button type="button" aria-pressed={locale === 'vi'} onClick={() => setLocale('vi')}>{messages.layout.vietnamese}</button>
        <span aria-hidden="true">/</span>
        <button type="button" aria-pressed={locale === 'en'} onClick={() => setLocale('en')}>{messages.layout.english}</button>
      </div>
      <div className="account-settings-grid">
        <aside className="account-settings-sidebar">
          <p className="account-settings-sidebar-title">{messages.common.account}</p>
          <nav className="account-settings-nav" aria-label={messages.common.account}>
            {items.map(({ to, label, icon: Icon, soon }) => (
              <NavLink
                key={to}
                to={to}
                end
                className={({ isActive }) => `account-settings-nav-link${isActive ? ' is-active' : ''}`}
              >
                <Icon aria-hidden="true" className="h-[18px] w-[18px] shrink-0" />
                <span className="min-w-0 flex-1">{label}</span>
                {soon ? <span className="account-settings-nav-badge">{messages.common.comingSoon}</span> : null}
              </NavLink>
            ))}
            <NavLink
              to="/account/tickets"
              className={({ isActive }) => `account-settings-nav-link${isActive ? ' is-active' : ''}`}
            >
              <span>{messages.common.tickets}</span>
            </NavLink>
          </nav>
        </aside>
        <div className="account-settings-content" key={pathname}>
          <Outlet />
        </div>
      </div>
    </div>
  );
}
