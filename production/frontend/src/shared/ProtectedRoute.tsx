import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './auth';
import { safeLocalPath } from '../auth/accountApi';
import { LoadingState } from '../components/ui/LoadingState';
import type { AuthRedirectContext } from '../auth/types';
import { ErrorState } from './ErrorState';
import { ForbiddenPage } from './RouteStates';

interface ProtectedRouteProps {
  area?: AuthRedirectContext;
  permissionKey?: string;
  roleName?: string;
  redirectTo?: string;
  children?: ReactNode;
}

export function ProtectedRoute({ area, permissionKey, roleName, redirectTo, children }: ProtectedRouteProps) {
  const { isAuthenticated, isLoading, sessionError, reloadSession, hasPermission, hasRole, session } = useAuth();
  const location = useLocation();

  if (isLoading) {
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
    ? hasRole('admin') || (session?.permissions?.some((key) => key.startsWith('identity.')) ?? false)
    : area === 'my-events' && !permissionKey
      ? hasPermission('catalog.events.read.own')
      : true;
  if (!areaAllowed || (permissionKey && !hasPermission(permissionKey)) || (roleName && !hasRole(roleName))) {
    return <ForbiddenPage />;
  }

  return children !== undefined ? <>{children}</> : <Outlet />;
}
