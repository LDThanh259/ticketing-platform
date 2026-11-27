import { useState } from 'react';
import { ChevronDown } from 'lucide-react';
import { NavLink, Outlet, useLocation } from 'react-router-dom';
import { useAccountLanguage } from './AccountSettingsContext';
import './account-settings.css';

const devicesEnabled = import.meta.env.VITE_ACCOUNT_DEVICES_ENABLED === 'true';

export function AccountSettingsLayout() {
  const { pathname } = useLocation();
  const [navigationOpen, setNavigationOpen] = useState(false);
  const { messages } = useAccountLanguage();
  const nav = messages.common;
  const items = [
    { to: '/account/profile', label: nav.profile },
    { to: '/account/security', label: nav.security },
    { to: '/account/devices', label: nav.devices, soon: !devicesEnabled },
  ];

  return (
    <div className="account-settings-shell">
      <div className="account-settings-grid">
        <aside className="account-settings-sidebar">
          <button type="button" className="flex min-h-11 w-full items-center justify-between gap-3 rounded-lg border border-border px-3 text-sm font-semibold text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent lg:hidden" aria-expanded={navigationOpen} aria-controls="account-settings-navigation" onClick={() => setNavigationOpen((value) => !value)}>{messages.common.account}<ChevronDown className={`h-4 w-4 transition-transform${navigationOpen ? ' rotate-180' : ''}`} aria-hidden="true" /></button>
          <div id="account-settings-navigation" className={!navigationOpen ? 'hidden lg:block' : undefined}>
          <p className="account-settings-sidebar-title">{messages.common.account}</p>
          <nav className="account-settings-nav" aria-label={messages.common.account}>
            {items.map(({ to, label, soon }) => (
              <NavLink
                key={to}
                to={to}
                end
                onClick={() => setNavigationOpen(false)}
                className={({ isActive }) => `account-settings-nav-link${isActive ? ' is-active' : ''}`}
              >
                <span className="min-w-0 flex-1">{label}</span>
                {soon ? <span className="account-settings-nav-badge">{messages.common.comingSoon}</span> : null}
              </NavLink>
            ))}
            <NavLink
              to="/account/tickets"
              onClick={() => setNavigationOpen(false)}
              className={({ isActive }) => `account-settings-nav-link${isActive ? ' is-active' : ''}`}
            >
              <span>{messages.common.tickets}</span>
            </NavLink>
          </nav>
          </div>
        </aside>
        <div className="account-settings-content" key={pathname}>
          <Outlet />
        </div>
      </div>
    </div>
  );
}
