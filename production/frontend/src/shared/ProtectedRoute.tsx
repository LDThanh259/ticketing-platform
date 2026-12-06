import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './auth';
import { safeLocalPath } from '../auth/accountApi';
import { LoadingState } from '../components/ui/LoadingState';
import type { AuthRedirectContext } from '../auth/types';
import { ErrorState } from './ErrorState';
import { ForbiddenPage, PrivilegedMfaPage } from './RouteStates';

interface ProtectedRouteProps {
  area?: AuthRedirectContext;
  permissionKey?: string;
  /** Mở khi có bất kỳ mã nào; bỏ trống thì chỉ xét `permissionKey`. */
  permissionKeys?: string[];
  roleName?: string;
  requirePrivilegedMfa?: boolean;
  redirectTo?: string;
  children?: ReactNode;
}

export function ProtectedRoute({
  area,
  permissionKey,
  permissionKeys,
  roleName,
  requirePrivilegedMfa = false,
  redirectTo,
  children,
}: ProtectedRouteProps) {
  const { isAuthenticated, isLoading, sessionError, reloadSession, hasPermission, hasRole, session } = useAuth();
  const location = useLocation();

  // `session` can become authenticated before AuthProvider finishes its initial load.
  // Keep the route here until `isAuthenticated` is resolved to avoid a false /auth redirect.
  if (isLoading && !isAuthenticated) {
    return <main className="page"><LoadingState label="Đang kiểm tra phiên..." /></main>;
  }
  if (sessionError != null && !isAuthenticated) {
    return <main className="page"><ErrorState title="Không thể kiểm tra phiên" onRetry={() => { void reloadSession(); }} /></main>;
  }
  if (!isAuthenticated) {
    const target = safeLocalPath(redirectTo ?? `${location.pathname}${location.search}${location.hash}`);
    return <Navigate to={`/auth?redirect=${encodeURIComponent(target)}`} replace />;
  }

  // Route permissions mirror backend controllers; the server still enforces resource scope.
  const areaAllowed = area === 'admin'
    ? hasRole('admin') || ((session?.permissions?.length ?? 0) > 0)
    : area === 'my-events' && !permissionKey
      ? true
      : true;
  // Không khai báo quyền nào thì route mở cho mọi phiên đã đăng nhập — giữ đúng hành vi cũ.
  const requiredKeys = permissionKey ? [permissionKey] : (permissionKeys ?? []);
  const hasRequiredPermission =
    requiredKeys.length === 0 || requiredKeys.some((key) => hasPermission(key));

  if (!areaAllowed || !hasRequiredPermission || (roleName && !hasRole(roleName))) {
    return <ForbiddenPage />;
  }

  if (requirePrivilegedMfa && session?.privilegedMfaRequired !== false && session?.isMfa !== true) {
    return <PrivilegedMfaPage />;
  }

  return children !== undefined ? <>{children}</> : <Outlet />;
}
