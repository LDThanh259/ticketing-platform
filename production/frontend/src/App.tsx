import { Suspense, lazy } from 'react';
import { Navigate, Outlet, Route, Routes, useNavigate, useSearchParams } from 'react-router-dom';
import Header, { type HeaderNavItem } from './components/layout/Header';
import Footer from './components/layout/Footer';
import { LoadingState } from './components/ui/LoadingState';
import { HomePage } from './home/HomePage';
import CatalogPage from './catalog/CatalogPage';
import EventDetailPage from './catalog/EventDetailPage';
import CreateEventPage from './createEvent/CreateEventPage';
import MyEventsPage from './organizer/MyEventsPage';
import { AdminLayout } from './layouts/admin';
import { adminRoutes } from './routes';
import { AuthPage } from './auth/AuthPage';
import { ConfirmEmailPage, ForgotPasswordPage, ResendConfirmationPage, ResetPasswordPage } from './auth/AccountFlows';
import { AccountSecurityPage } from './auth/AccountSecurityPage';
import { safeLocalPath } from './auth/accountApi';
import { useAuth } from './shared/auth';
import { ProtectedRoute } from './shared/ProtectedRoute';
import { RouteErrorBoundary } from './shared/ErrorBoundary';
import { ForbiddenPage, NotFoundPage } from './shared/RouteStates';
import { PaymentTestPage } from './payment/PaymentTestPage';
import { PaymentReturnPage } from './payment/PaymentReturnPage';
import { PayPalPaymentTestPage } from './payment/PayPalPaymentTestPage';
import { PayPalReturnPage } from './payment/PayPalReturnPage';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));
const MapEditorPage = lazy(() => import('./map/MapEditorPage'));

const navItems: HeaderNavItem[] = [
  { label: 'Trang chủ', route: '/', icon: '🏠' },
  { label: 'Sự kiện', route: '/catalog', icon: '🎫' },
  { label: 'Sơ đồ ghế', route: '/map', icon: '🗺️' },
  { label: 'Quản trị', route: '/admin', icon: '🛡️' },
];

function PublicLayout() {
  return <><Header navItems={navItems} /><Outlet /><Footer /></>;
}

function AuthPageWithRedirect() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const target = safeLocalPath(searchParams.get('redirect'));
  return <AuthPage onContinue={() => navigate(target, { replace: true })} />;
}

function AdminIndex() {
  const { hasPermission, hasRole } = useAuth();
  const first = adminRoutes.find((route) =>
    (!route.permissionKey || hasPermission(route.permissionKey)) &&
    (!route.roleName || hasRole(route.roleName)));
  return first ? <Navigate to={first.path} replace /> : <ForbiddenPage />;
}

/** Route matching owns pages; layouts only own chrome. */
export function App() {
  return (
    <RouteErrorBoundary>
      <Suspense fallback={<main className="page"><LoadingState /></main>}>
        <Routes>
          <Route element={<PublicLayout />}>
            <Route path="/" element={<HomePage />} />
            <Route path="/catalog" element={<CatalogPage />} />
            <Route path="/event/:id" element={<EventDetailPage />} />
            <Route path="/auth" element={<AuthPageWithRedirect />} />
            <Route path="/auth/confirm-email" element={<ConfirmEmailPage />} />
            <Route path="/auth/resend-confirmation" element={<ResendConfirmationPage />} />
            <Route path="/auth/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/auth/reset-password" element={<ResetPasswordPage />} />
            <Route path="/payment/return" element={<PaymentReturnPage />} />
            <Route path="/payment/paypal/return" element={<PayPalReturnPage />} />
            <Route path="/payment/paypal/cancel" element={<PayPalReturnPage />} />
            {/* Buyer account pages require a session, not an organizer/admin role. */}
            <Route element={<ProtectedRoute />}>
              <Route path="/account/security" element={<AccountSecurityPage />} />
            </Route>
            <Route path="*" element={<NotFoundPage />} />
          </Route>

          <Route element={<ProtectedRoute />}>
            <Route path="/payment/test" element={<PaymentTestPage />} />
            <Route path="/payment/paypal" element={<PayPalPaymentTestPage />} />
            <Route path="/map" element={<SeatingMapPage />} />
          </Route>

          <Route path="/admin" element={<ProtectedRoute area="admin" />}>
            <Route element={<AdminLayout />}>
              <Route index element={<AdminIndex />} />
              {adminRoutes.map(({ path, component: Page, permissionKey, roleName }) => (
                <Route key={path} path={path} element={
                  <ProtectedRoute permissionKey={permissionKey} roleName={roleName}><Page /></ProtectedRoute>
                } />
              ))}
            </Route>
          </Route>

          {/* Organizer pages keep their existing shell and URLs. */}
          <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.read.own" />}>
            <Route path="/my-events" element={<MyEventsPage />} />
          </Route>
          <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.create" />}>
            <Route path="/create" element={<CreateEventPage />} />
          </Route>
          <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.update" />}>
            <Route path="/edit/:id" element={<CreateEventPage />} />
            <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
          </Route>
        </Routes>
      </Suspense>
    </RouteErrorBoundary>
  );
}
