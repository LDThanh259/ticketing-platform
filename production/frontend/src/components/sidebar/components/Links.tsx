import type { AppRoute } from '../../types';
import { routeIcon } from '../routeIcons';

export interface LinksProps {
  routes: AppRoute[];
  activePath?: string;
  onNavigate: (route: AppRoute) => void;
  /** Badge đếm số việc chờ trên một mục (ví dụ số sự kiện chờ duyệt). */
  badgeFor?: (route: AppRoute) => string | null | undefined;
}

type GroupedRoute = { group?: string; routes: AppRoute[] };

/** Gom route theo nhóm và thứ tự điều hướng hiển thị của thiết kế admin. */
function groupRoutes(routes: AppRoute[]): GroupedRoute[] {
  const buckets = new Map<string, AppRoute[]>();
  const order: string[] = [];
  for (const route of routes) {
    const key = (route as AppRoute & { group?: string }).group ?? '';
    if (!buckets.has(key)) {
      buckets.set(key, []);
      order.push(key);
    }
    buckets.get(key)!.push(route);
  }
  const groupOrder = ['Tổng quan', 'Tài chính', 'Danh tính', 'Thông báo', 'Hệ thống'];
  const routeOrder = new Map(
    [
      'dashboard',
      'event-review',
      'orders',
      'payment-review',
      'payouts',
      'fee-policies',
      'users',
      'roles',
      'permissions',
      'organizations',
      'orgs',
      'notifications',
      'notification-config',
      'notification-preferences',
      'device-tokens',
      'outbox',
      'audit',
      'profile',
    ].map((path, index) => [path, index])
  );
  return order
    .map((key) => ({
      group: key || undefined,
      routes: [...buckets.get(key)!].sort(
        (a, b) =>
          (routeOrder.get(a.path) ?? Number.MAX_SAFE_INTEGER) -
          (routeOrder.get(b.path) ?? Number.MAX_SAFE_INTEGER)
      ),
    }))
    .sort((a, b) => groupOrder.indexOf(a.group ?? '') - groupOrder.indexOf(b.group ?? ''));
}

export function Links({ routes, activePath, onNavigate, badgeFor }: LinksProps) {
  return (
    <nav className="nav-group" aria-label="Điều hướng chính">
      {groupRoutes(routes).map((bucket, bucketIndex) => (
        <div key={bucket.group ?? `__ungrouped_${bucketIndex}`}>
          {bucket.group && (
            <div className={bucketIndex === 0 ? 't-nav-grp' : 't-nav-grp t-nav-sec'}>
              <span className="t-lab">{bucket.group}</span>
            </div>
          )}
          {bucket.routes.map((route) => {
            const Icon = routeIcon(route.icon);
            const badge = badgeFor?.(route);
            return (
              <button
                type="button"
                key={route.path}
                className="nav-item"
                aria-current={activePath === route.path ? 'page' : undefined}
                onClick={() => onNavigate(route)}
              >
                <span aria-hidden="true">
                  <Icon className="t-ic" />
                </span>
                <span className="t-nav-t">{route.name}</span>
                {badge ? <span className="t-nav-badge t-num">{badge}</span> : <span />}
              </button>
            );
          })}
        </div>
      ))}
    </nav>
  );
}
