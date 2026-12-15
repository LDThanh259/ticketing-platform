import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Bell, ChevronDown, ExternalLink, LogOut, Menu, Search, Ticket, X } from 'lucide-react';
import { useAuth } from '../../shared/auth';
import { useAccountDisplayName } from '../../organizer/useAccountDisplayName';
import { adminRoutes, ADMIN_NAV_GROUPS } from '../../routes';
import { routeIcon } from '../../components/sidebar/routeIcons';
import { Modal } from '../../admin/ui';

type Route = (typeof adminRoutes)[number];
const navigationOrder = [
  'dashboard',
  'event-review',
  'imports',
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
];

export function WorkspaceNavigation({
  routes,
  activePath,
  mobile = false,
  onNavigate,
}: {
  routes: Route[];
  activePath: string;
  mobile?: boolean;
  onNavigate?: () => void;
}) {
  return (
    <nav className="ws-navigation" aria-label="Quản trị">
      {ADMIN_NAV_GROUPS.map((group) => {
        const items = routes
          .filter((route) => route.group === group)
          .sort((a, b) => navigationOrder.indexOf(a.path) - navigationOrder.indexOf(b.path));
        if (!items.length) return null;
        const links = (
          <ul>
            {items.map((route) => {
              const Icon = routeIcon(route.icon);
              return (
                <li key={route.path}>
                  <Link
                    to={`/admin/${route.path}`}
                    aria-current={activePath === route.path ? 'page' : undefined}
                    onClick={onNavigate}
                  >
                    <Icon size={18} aria-hidden="true" />
                    <span>{route.name}</span>
                  </Link>
                </li>
              );
            })}
          </ul>
        );
        return mobile ? (
          <details
            key={`${activePath}-${group}`}
            open={items.some((route) => route.path === activePath)}
          >
            <summary>
              <ChevronDown size={16} aria-hidden="true" />
              <span>{group}</span>
              <small>{items.length} mục</small>
            </summary>
            {links}
          </details>
        ) : (
          <div className="ws-nav-group" key={group}>
            <p>{group}</p>
            {links}
          </div>
        );
      })}
    </nav>
  );
}

export function WorkspaceDrawer({
  open,
  onClose,
  routes,
  activePath,
  account,
}: {
  open: boolean;
  onClose: () => void;
  routes: Route[];
  activePath: string;
  account: React.ReactNode;
}) {
  const ref = useRef<HTMLDialogElement>(null);
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    if (open && !dialog.open) dialog.showModal();
    if (!open && dialog.open) dialog.close();
  }, [open]);
  useEffect(() => {
    const desktop = window.matchMedia('(min-width: 1024px)');
    const change = () => {
      if (desktop.matches) closeRef.current();
    };
    desktop.addEventListener('change', change);
    return () => desktop.removeEventListener('change', change);
  }, []);
  const current = routes.find((route) => route.path === activePath);
  return (
    <dialog
      ref={ref}
      id="workspace-drawer"
      className="ws-drawer"
      aria-label="Điều hướng quản trị"
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) onClose();
      }}
      onClick={(event) => {
        if (event.target !== event.currentTarget) return;
        const box = event.currentTarget.getBoundingClientRect();
        if (event.clientX > box.right || event.clientX < box.left) onClose();
      }}
    >
      <div className="ws-drawer-heading">
        <strong>Quản trị hệ thống</strong>
        <button
          type="button"
          className="ws-icon-button"
          onClick={onClose}
          autoFocus
          aria-label="Đóng menu"
        >
          <X size={20} />
        </button>
      </div>
      <p className="ws-current-page">Đang xem: {current?.name ?? 'Quản trị'}</p>
      <WorkspaceNavigation routes={routes} activePath={activePath} mobile onNavigate={onClose} />
      {account}
    </dialog>
  );
}

export function WorkspaceShell() {
  const { session, logout, rateLimited, hasPermission, hasRole } = useAuth();
  const displayName = useAccountDisplayName();
  const location = useLocation();
  const navigate = useNavigate();
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [signingOut, setSigningOut] = useState(false);
  const routes = useMemo(
    () =>
      adminRoutes.filter(
        (route) =>
          (route.permissionKey
            ? hasPermission(route.permissionKey)
            : !route.permissionKeys?.length || route.permissionKeys.some(hasPermission)) &&
          (!route.roleName || hasRole(route.roleName))
      ),
    [hasPermission, hasRole]
  );
  const activePath = location.pathname.replace(/^\/admin\/?/, '').split('/')[0] || 'dashboard';
  const active = routes.find((route) => route.path === activePath);
  const avatar = displayName
    .split(/\s+/)
    .slice(0, 2)
    .map((word) => word[0])
    .join('')
    .toUpperCase();
  useEffect(() => {
    document.title = `${active?.name ?? 'Quản trị'} · Ticketbox`;
    setDrawerOpen(false);
    setSearchOpen(false);
  }, [location.pathname, active?.name]);
  // Arc UI chỉ bật dark + accent xanh lá trong khu admin; rời admin thì gỡ
  // để không đổi giao diện public (dialog/select portal đọc token ở :root).
  useEffect(() => {
    const root = document.documentElement;
    root.dataset.theme = 'dark';
    root.dataset.accent = 'green';
    return () => {
      delete root.dataset.theme;
      delete root.dataset.accent;
    };
  }, []);
  useEffect(() => {
    const shortcut = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setSearchOpen(true);
      }
    };
    window.addEventListener('keydown', shortcut);
    return () => window.removeEventListener('keydown', shortcut);
  }, []);
  const account = (
    <div className="ws-account">
      <div className="ws-account-identity">
        <span className="ws-avatar" aria-hidden="true">
          {avatar || 'A'}
        </span>
        <span>
          <strong>{displayName}</strong>
          <small>{session?.isMfa ? 'Đã xác thực hai lớp' : 'Phiên đăng nhập'}</small>
        </span>
      </div>
      <button
        type="button"
        onClick={() => {
          if (signingOut) return;
          setSigningOut(true);
          void logout()
            .then((success) => {
              if (success) navigate('/');
            })
            .finally(() => setSigningOut(false));
        }}
        disabled={signingOut}
      >
        <LogOut size={16} aria-hidden="true" />
        {signingOut ? 'Đang đăng xuất…' : 'Đăng xuất'}
      </button>
    </div>
  );
  return (
    <div className="admin-layout admin-theme-workspace">
      <a className="ws-skip" href="#workspace-content">
        Đến nội dung chính
      </a>
      <aside className="ws-sidebar">
        <Link to="/admin" className="ws-brand">
          <Ticket size={25} aria-hidden="true" />
          <span>ticketbox</span>
        </Link>
        <p className="ws-workspace-label">Không gian quản trị</p>
        <WorkspaceNavigation routes={routes} activePath={activePath} />
        {account}
      </aside>
      <WorkspaceDrawer
        open={drawerOpen}
        onClose={() => setDrawerOpen(false)}
        routes={routes}
        activePath={activePath}
        account={account}
      />
      <div className="ws-main">
        <header className="ws-toolbar">
          <button
            className="ws-icon-button ws-menu-button"
            type="button"
            onClick={() => setDrawerOpen(true)}
            aria-label="Mở menu"
            aria-controls="workspace-drawer"
            aria-expanded={drawerOpen}
          >
            <Menu size={21} />
          </button>
          <span className="ws-toolbar-title">Không gian quản trị</span>
          <button
            className="ws-search"
            type="button"
            onClick={() => {
              setQuery('');
              setSearchOpen(true);
            }}
          >
            <Search size={16} aria-hidden="true" />
            <span>Tìm trang quản trị</span>
            <kbd>Ctrl K</kbd>
          </button>
          <div className="ws-toolbar-actions">
            <Link className="ws-site-link" to="/">
              <ExternalLink size={15} aria-hidden="true" />
              Về trang người dùng
            </Link>
            {routes.some((route) => route.path === 'notifications') && (
              <Link className="ws-icon-button" to="/admin/notifications" aria-label="Thông báo">
                <Bell size={18} />
              </Link>
            )}
            {routes.some((route) => route.path === 'profile') ? (
              <Link className="ws-avatar" to="/admin/profile" aria-label="Hồ sơ">
                {avatar || 'A'}
              </Link>
            ) : (
              <span className="ws-avatar" aria-hidden="true">
                {avatar || 'A'}
              </span>
            )}
          </div>
        </header>
        <main id="workspace-content" className="admin-content" tabIndex={-1}>
          <p className="ws-breadcrumb">
            {active?.group ?? 'Quản trị'} <span aria-hidden="true">/</span>{' '}
            {active?.name ?? 'Quản trị'}
          </p>
          {rateLimited.isRateLimited && (
            <p className="ui-rate-limit-banner" role="alert">
              Quá nhiều yêu cầu. Vui lòng thử lại sau {rateLimited.retryAfterSeconds ?? 60} giây.
            </p>
          )}
          <Outlet />
          <footer className="ws-footer">Ticketbox · Quản trị hệ thống</footer>
        </main>
      </div>
      <Modal
        open={searchOpen}
        onClose={() => setSearchOpen(false)}
        title="Tìm trang quản trị"
        size="md"
        initialFocus="#workspace-route-search"
      >
        <label className="form-label" htmlFor="workspace-route-search">
          Tên trang
        </label>
        <input
          id="workspace-route-search"
          className="form-input"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
        />
        <ul className="ws-route-results">
          {routes
            .filter((route) =>
              route.name.toLocaleLowerCase('vi').includes(query.toLocaleLowerCase('vi'))
            )
            .map((route) => (
              <li key={route.path}>
                <Link to={`/admin/${route.path}`} onClick={() => setSearchOpen(false)}>
                  {route.name}
                  <small>{route.group}</small>
                </Link>
              </li>
            ))}
        </ul>
      </Modal>
    </div>
  );
}
