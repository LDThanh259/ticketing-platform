import type { AppRoute } from '../../types';

export interface LinksProps {
  routes: AppRoute[];
  activePath?: string;
  onNavigate: (route: AppRoute) => void;
}

export function Links({ routes, activePath, onNavigate }: LinksProps) {
  return (
    <nav className="nav-group">
      {routes.map((route) => (
        <button
          type="button"
          key={route.path}
          className={['nav-item', activePath === route.path ? 'active' : '']
            .filter(Boolean)
            .join(' ')}
          onClick={() => onNavigate(route)}
        >
          <span aria-hidden="true">{route.icon}</span>
          {route.name}
        </button>
      ))}
    </nav>
  );
}
