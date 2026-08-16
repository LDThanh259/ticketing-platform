import type { AppRoute } from '../types';
import { Brand } from './components/Brand';
import { Links } from './components/Links';
import { SidebarCard } from './components/SidebarCard';

export interface SidebarProps {
  routes: AppRoute[];
  activePath?: string;
  onNavigate: (route: AppRoute) => void;
  open?: boolean;
  onClose?: () => void;
}

export function Sidebar({ routes, activePath, onNavigate, open = false, onClose }: SidebarProps) {
  return (
    <>
      {open ? <div className="ui-sidebar-backdrop" onClick={onClose} aria-hidden="true" /> : null}
      <aside
        className={['admin-sidebar ui-sidebar', open ? 'ui-sidebar-open' : '']
          .filter(Boolean)
          .join(' ')}
      >
        <Brand />
        <Links routes={routes} activePath={activePath} onNavigate={onNavigate} />
        <SidebarCard />
      </aside>
    </>
  );
}
