import type { AppRoute } from '../types';
import type { ReactNode } from 'react';
import { Brand } from './components/Brand';
import { Links } from './components/Links';
import { SidebarCard } from './components/SidebarCard';

export interface SidebarProps {
  routes: AppRoute[];
  activePath?: string;
  onNavigate: (route: AppRoute) => void;
  open?: boolean;
  onClose?: () => void;
  /** Nội dung chân rail (ví dụ phiên đăng nhập). Thay cho SidebarCard mặc định. */
  footer?: ReactNode;
}

export function Sidebar({
  routes,
  activePath,
  onNavigate,
  open = false,
  onClose,
  footer,
}: SidebarProps) {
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
        {footer ?? <SidebarCard />}
      </aside>
    </>
  );
}
