import { useMemo } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../shared/auth';
import { SidebarProvider, useSidebar } from '../../components/contexts/SidebarContext';
import { Sidebar } from '../../components/sidebar/Sidebar';
import { NavbarAdmin } from '../../components/navbar/NavbarAdmin';
import { FooterAdmin } from '../../components/footer/FooterAdmin';
import { HSeparator } from '../../components/separator/Separator';
import { adminRoutes } from '../../routes';
import '../../components/components.css';
import '../../admin/admin.css';

/** Feature flag: new --tbx-* (dark/green) admin theme.
 *  On by default; roll back with VITE_ADMIN_THEME=legacy in .env or
 *  localStorage.setItem('admin-theme', 'legacy') + reload. */
function useTbxTheme(): boolean {
  return useMemo(() => {
    if (typeof localStorage !== 'undefined') {
      const saved = localStorage.getItem('admin-theme');
      if (saved === 'tbx' || saved === 'legacy') return saved === 'tbx';
    }
    return import.meta.env.VITE_ADMIN_THEME !== 'legacy';
  }, []);
}

export function AdminLayout() {
  return (
    <SidebarProvider>
      <AdminShell />
    </SidebarProvider>
  );
}

function AdminShell() {
  const { session, logout, rateLimited, hasPermission, hasRole } = useAuth();
  const { toggleSidebar, setToggleSidebar } = useSidebar();
  const tbxTheme = useTbxTheme();
  const location = useLocation();
  const navigate = useNavigate();

  const visibleRoutes = useMemo(
    () => adminRoutes.filter((route) =>
      (!route.permissionKey || hasPermission(route.permissionKey)) &&
      (!route.roleName || hasRole(route.roleName))),
    [hasPermission, hasRole]
  );

  // activePath is derived from the URL (/admin/users → 'users') so the
  // admin sub-pages survive reloads and are deep-linkable.
  const activePath = useMemo(() => {
    const segments = location.pathname.replace(/^\/admin\/?/, '').split('/').filter(Boolean);
    return segments[0] ?? 'dashboard';
  }, [location.pathname]);

  const activeRoute = visibleRoutes.find((route) => route.path === activePath);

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
      />

      <main className="admin-main">
        <NavbarAdmin
          brandText={activeRoute?.name ?? 'Identity Admin'}
          onOpen={() => setToggleSidebar(true)}
          rightContent={
            <>
              <span className="ui-navbar-env">Env: {import.meta.env.MODE}</span>
              <div className="user-badge">
                <div className="user-avatar">
                  {session?.userName?.[0]?.toUpperCase() ??
                    session?.subject?.[0]?.toUpperCase() ??
                    'A'}
                </div>
                <div style={{ display: 'flex', flexDirection: 'column' }}>
                  <span style={{ fontWeight: 600, fontSize: '0.9rem' }}>
                    {session?.userName ?? session?.subject ?? 'Guest User'}
                  </span>
                  <span style={{ fontSize: '0.75rem', color: 'var(--text-muted)' }}>
                    Strength: {session?.authStrength ?? 'guest'}
                  </span>
                </div>
                <button
                  className="btn btn-secondary"
                  style={{ marginLeft: '1rem', padding: '0.4rem 0.8rem' }}
                  onClick={() => { void logout().then((success) => { if (success) navigate('/'); }); }}
                >
                  Logout
                </button>
              </div>
            </>
          }
        />

        {rateLimited.isRateLimited && (
          <div className="ui-rate-limit-banner">
            ⚠️ Too many requests. Rate limit active. Please try again in{' '}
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