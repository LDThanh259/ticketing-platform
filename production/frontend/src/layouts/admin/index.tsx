import { useMemo } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { Bell, CircleUserRound } from 'lucide-react';
import { useAuth } from '../../shared/auth';
import { SidebarProvider, useSidebar } from '../../components/contexts/SidebarContext';
import { Sidebar } from '../../components/sidebar/Sidebar';
import { NavbarAdmin } from '../../components/navbar/NavbarAdmin';
import { FooterAdmin } from '../../components/footer/FooterAdmin';
import { adminRoutes } from '../../routes';
import { useAccountDisplayName } from '../../organizer/useAccountDisplayName';
import '../../components/components.css';
import '../../admin/admin.css';
import '../../admin/tbx-admin.css';
// Nạp sau cùng: các component dùng chung (admin/ui) ghi đè có chủ đích
// (modal size, .btn-sm, khung xương bảng).
import '../../admin/ui/ui.css';
import '../../admin/pen-admin.css';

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

function initials(...parts: (string | null | undefined)[]): string {
  const letters = parts
    .filter((part): part is string => Boolean(part))
    .map((part) => part.trim().charAt(0).toUpperCase())
    .filter(Boolean);
  return letters.slice(0, 2).join('') || 'A';
}

export function AdminLayout() {
  return (
    <SidebarProvider>
      <AdminShell />
    </SidebarProvider>
  );
}

function AdminShell() {
  const { rateLimited, hasPermission, hasRole } = useAuth();
  const displayName = useAccountDisplayName();
  const { toggleSidebar, setToggleSidebar } = useSidebar();
  const tbxTheme = useTbxTheme();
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
    <div
      className={['admin-layout', tbxTheme ? 'admin-theme-tbx admin-pen' : '']
        .filter(Boolean)
        .join(' ')}
    >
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
            <div className="t-rail-user">
              <span className="t-rail-avatar" aria-hidden="true">
                {avatarText}
              </span>
              <span className="t-nav-t">
                <span className="t-rail-name">{displayName}</span>
                <span className="t-rail-role">Quản trị viên</span>
              </span>
            </div>
          </div>
        }
      />

      <main className="admin-main">
        <NavbarAdmin
          brandText="Quản trị hệ thống"
          onOpen={() => setToggleSidebar(true)}
          rightContent={
            <div className="admin-top-actions">
              <button className="admin-return-button" type="button" onClick={() => navigate('/')}>
                Về trang người dùng
              </button>
              <button
                className="admin-icon-button admin-notifications-button"
                type="button"
                aria-label="Mở trung tâm thông báo"
                onClick={() => navigate('/admin/notifications')}
              >
                <Bell aria-hidden="true" />
              </button>
              <button
                className="admin-profile-button"
                type="button"
                aria-label={`Mở hồ sơ ${displayName}`}
                onClick={() => navigate('/admin/profile')}
              >
                <span className="admin-profile-avatar" aria-hidden="true">
                  {avatarText}
                </span>
                <CircleUserRound className="admin-profile-mobile-icon" aria-hidden="true" />
              </button>
            </div>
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
          <FooterAdmin />
        </div>
      </main>
    </div>
  );
}
