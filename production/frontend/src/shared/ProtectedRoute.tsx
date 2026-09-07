import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './auth';
import { LoadingState } from '../components/ui/LoadingState';
import type { AuthRedirectContext } from '../auth/types';

interface ProtectedRouteProps {
  area?: AuthRedirectContext;
  /** where to send the user after a successful auth (default: current path) */
  redirectTo?: string;
  /** optional page element; when omitted the route renders <Outlet /> */
  children?: ReactNode;
}

/**
 * Route guard: renders children (or <Outlet />) when authenticated, otherwise
 * redirects to /auth?redirect=<current-url> so the account login flow lands
 * the user back exactly where they were.
 */
export function ProtectedRoute({ redirectTo, children }: ProtectedRouteProps) {
  const { isAuthenticated, isLoading } = useAuth();
  const location = useLocation();

  if (isLoading) {
    return (
      <main className="page">
        <LoadingState label="Đang kiểm tra phiên..." />
      </main>
    );
  }

  if (!isAuthenticated) {
    // Keep the URL as-is: /auth?redirect=<current> will bounce back here.
    const target = redirectTo ?? `${location.pathname}${location.search}`;
    return <Navigate to={`/auth?redirect=${encodeURIComponent(target)}`} replace />;
  }

  return children ? <>{children}</> : <Outlet />;
}
