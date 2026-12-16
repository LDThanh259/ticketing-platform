import { useEffect, useMemo } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../shared/auth';
import { SidebarProvider, useSidebar } from '../../components/contexts/SidebarContext';
import { Sidebar } from '../../components/sidebar/Sidebar';
import { NavbarAdmin } from '../../components/navbar/NavbarAdmin';
import { FooterAdmin } from '../../components/footer/FooterAdmin';
import { HSeparator } from '../../components/separator/Separator';
import { UI_ICONS } from '../../components/sidebar/routeIcons';
import { adminRoutes } from '../../routes';
import { useAccountDisplayName } from '../../organizer/useAccountDisplayName';
import { AdminButton } from '../../admin/ui/arc';
import '../../components/components.css';
import '../../admin/admin.css';
import '../../admin/tbx-admin.css';
// Nạp sau cùng: các component dùng chung (admin/ui) ghi đè có chủ đích
// (modal size, .btn-sm, khung xương bảng).
import '../../admin/ui/ui.css';
import { WorkspaceShell } from './WorkspaceShell';
import '../../admin/workspace-admin.css';

/** Workspace is the default Admin theme; keep explicit tbx/legacy rollback. */
export function useAdminTheme(): 'workspace' | 'tbx' | 'legacy' {
  return useMemo(() => {
    try {
      const saved = localStorage.getItem('admin-theme');
      if (saved === 'workspace' || saved === 'tbx' || saved === 'legacy') return saved;
    } catch {
      /* Storage may be disabled by the browser. */
    }
    const configured = import.meta.env.VITE_ADMIN_THEME;
    return configured === 'legacy' || configured === 'tbx' ? configured : 'workspace';
  }, []);
}

function initials(...parts: (string | null | undefined)[]): string {
  const letters = parts
    .filter((part): part is string => Boolean(part))
    .map((part) => part.trim().charAt(0).toUpperCase())
    .filter(Boolean);
  return letters.slice(0, 2).join('') || 'A';
}

export function AdminLayout() {
  const theme = useAdminTheme();
  useEffect(() => {
    // Use Arc's built-in themes on the portal host as well as the page.
    const root = document.documentElement;
    const previousTheme = root.getAttribute('data-theme');
    const previousAccent = root.getAttribute('data-accent');
    root.setAttribute('data-theme', theme === 'workspace' ? 'light' : 'dark');
    root.setAttribute('data-accent', 'green');
    return () => {
      if (previousTheme === null) root.removeAttribute('data-theme');
      else root.setAttribute('data-theme', previousTheme);
      if (previousAccent === null) root.removeAttribute('data-accent');
      else root.setAttribute('data-accent', previousAccent);
    };
  }, [theme]);
  if (theme === 'workspace') return <WorkspaceShell />;
  return (
    <SidebarProvider>
      <AdminShell />
    </SidebarProvider>
  );
}

function AdminShell() {
  const { session, logout, rateLimited, hasPermission, hasRole } = useAuth();
  const displayName = useAccountDisplayName();
  const { toggleSidebar, setToggleSidebar } = useSidebar();
  const tbxTheme = useAdminTheme() === 'tbx';
  const location = useLocation();
  const navigate = useNavigate();

  const visibleRoutes = useMemo(
    () =>
      adminRoutes.filter(
        (route) =>
          // `permissionKey` (một mã) thắng `permissionKeys` (bất kỳ) nếu cả hai cùng có.
          (route.permissionKey
            ? hasPermission(route.permissionKey)
            : (route.permissionKeys?.length ?? 0) === 0 ||
              route.permissionKeys!.some((key) => hasPermission(key))) &&
          (!route.roleName || hasRole(route.roleName))
      ),
    [hasPermission, hasRole]
  );

  // activePath is derived from the URL (/admin/users → 'users') so the
  // admin sub-pages survive reloads and are deep-linkable.
  const activePath = useMemo(() => {
    const segments = location.pathname
      .replace(/^\/admin\/?/, '')
      .split('/')
      .filter(Boolean);
    return segments[0] ?? 'dashboard';
  }, [location.pathname]);

  const activeRoute = visibleRoutes.find((route) => route.path === activePath);

  const avatarText = initials(displayName);

  return (
    <div className={['admin-layout', tbxTheme ? 'admin-theme-tbx' : ''].filter(Boolean).join(' ')}>
      <Sidebar
        routes={visibleRoutes}
        activePath={activeRoute?.path}
        onNavigate={(route) => {
          navigate(`/admin/${route.path}`);
          setToggleSidebar(false);
        }}
        open={toggleSidebar}
        onClose={() => setToggleSidebar(false)}
        footer={
          <div className="admin-sidebar-card t-rail-f">
            <div className="t-lab" style={{ marginBottom: 6 }}>
              Phiên đăng nhập
            </div>
            <div className="t-rail-user">
              <span className="t-rail-avatar" aria-hidden="true">
                {avatarText}
              </span>
              <span className="t-nav-t">
                <span className="t-rail-name">{displayName}</span>
                <span className="t-rail-role">{session?.authStrength ?? 'guest'}</span>
              </span>
            </div>
          </div>
        }
      />

      <main className="admin-main">
        <NavbarAdmin
          brandText={activeRoute?.name ?? 'Identity Admin'}
          onOpen={() => setToggleSidebar(true)}
          searchPlaceholder="Tìm sự kiện, quyền, hành động…"
          rightContent={
            <>
              <span className="ui-navbar-env">Env: {import.meta.env.MODE}</span>
              <div className="user-badge t-user-badge">
                <div className="user-avatar" aria-hidden="true">
                  {avatarText}
                </div>
                <div className="t-user-name">
                  {displayName}
                  <span>Strength: {session?.authStrength ?? 'guest'}</span>
                </div>
                <AdminButton
                  variant="secondary"
                  size="sm"
                  type="button"
                  onClick={() => {
                    void logout().then((success) => {
                      if (success) navigate('/');
                    });
                  }}
                >
                  <UI_ICONS.logout className="t-ic t-ic-s" aria-hidden="true" />
                  Logout
                </AdminButton>
              </div>
            </>
          }
        />

        {rateLimited.isRateLimited && (
          <div className="ui-rate-limit-banner">
            Too many requests. Rate limit active. Please try again in{' '}
            {rateLimited.retryAfterSeconds ?? 60}s.
          </div>
        )}

        <div className="admin-content">
          <Outlet />
          <HSeparator style={{ margin: '1.5rem 0 0' }} />
          <FooterAdmin />
        </div>
      </main>
    </div>
  );
}
