import { Suspense, lazy } from 'react';
import {
  Link,
  Navigate,
  Outlet,
  Route,
  Routes,
  useLocation,
  useNavigate,
  useParams,
  useSearchParams,
} from 'react-router-dom';
import Header from './components/layout/Header';
import Footer from './components/layout/Footer';
import { LoadingState } from './components/ui/LoadingState';
import { HomePage } from './home/HomePage';
import CatalogPage from './catalog/CatalogPage';
import EventDetailPage, { EventBookingPage } from './catalog/EventDetailPage';
import CreateEventPage from './createEvent/CreateEventPage';
import MyEventsPage from './organizer/MyEventsPage';
import VenuesPage from './organizer/VenuesPage';
import VenueDetailPage from './organizer/VenueDetailPage';
import OrganizerPortfolioOverviewPage, { OrganizerTicketsManagementPage } from './organizer/OrganizerPortfolioOverviewPage';
import EventOverviewPage from './organizer/EventOverviewPage';
import EventAttendeesPage from './organizer/EventAttendeesPage';
import EventReportsPage from './organizer/EventReportsPage';
import OrganizerGatesPage from './organizer/OrganizerGatesPage';
import EventTicketsPage from './organizer/EventTicketsPage';
import OrganizerOrdersPage, { OrganizerOrderPortfolioPage } from './operations/OrdersPage';
import EventFinancePage from './organizer/EventFinancePage';
import EventTeamPage from './organizer/EventTeamPage';
import EventComingSoonPage from './organizer/EventComingSoonPage';
import { AdminLayout } from './layouts/admin';
import { adminRoutes } from './routes';
import { AuthPage } from './auth/AuthPage';
import { ConfirmEmailPage, ForgotPasswordPage, ResendConfirmationPage, ResetPasswordPage } from './auth/AccountFlows';
import { AccountSecurityPage } from './auth/AccountSecurityPage';
import { AccountProfilePage } from './auth/AccountProfilePage';
import { AccountDevicesPage } from './auth/AccountDevicesPage';
import { AccountLanguageProvider } from './auth/AccountSettingsContext';
import { AccountSettingsLayout } from './auth/AccountSettingsLayout';
import { TwoFactorSetupPage } from './auth/TwoFactorSetupPage';
import { safeLocalPath } from './auth/accountApi';
import { useAuth } from './shared/auth';
import { ProtectedRoute } from './shared/ProtectedRoute';
import { EventWorkspaceLayout } from './organizer/EventWorkspace';
import { RouteErrorBoundary } from './shared/ErrorBoundary';
import { ForbiddenPage, NotFoundPage } from './shared/RouteStates';
import { PaymentTestPage } from './payment/PaymentTestPage';
import { PaymentReturnPage } from './payment/PaymentReturnPage';
import { PayPalPaymentTestPage } from './payment/PayPalPaymentTestPage';
import { PayPalReturnPage } from './payment/PayPalReturnPage';
import { CheckoutPage } from './checkout/CheckoutPage';
import { TermsPage } from './checkout/TermsPage';

import { TicketDetailPage, TicketQrPage, TicketWalletListPage, TicketWalletPage } from './tickets/TicketWalletPage';
import LegacyOrganizerEventRedirect from './organizer/LegacyOrganizerEventRedirect';
import { OrganizerLocaleProvider } from './organizer/OrganizerLocaleContext';

function EventSettingsRedirect() {
  const { eventId = '' } = useParams();
  return <Navigate to={`/edit/${encodeURIComponent(eventId)}`} replace />;
}

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));
const MapEditorPage = lazy(() => import('./map/MapEditorPage'));
const StaffScannerPage = lazy(() =>
  import('./scanner/StaffScannerPage').then(({ StaffScannerPage }) => ({ default: StaffScannerPage }))
);

function PublicLayout() {
  const { pathname } = useLocation();
  if (pathname.startsWith('/auth')) {
    return (
      <>
        <header className="auth-site-header">
          <Link to="/" className="auth-site-brand">ticketbox</Link>
          <Link to="/" className="auth-site-home">Về trang chủ</Link>
        </header>
        <Outlet />
      </>
    );
  }
  const isBookingPage = /^\/event\/[^/]+\/booking\/?$/.test(pathname);
  return <><Header /><Outlet />{!isBookingPage && <Footer />}</>;
}

function AuthPageWithRedirect() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const { isAuthenticated, isLoading } = useAuth();
  const target = safeLocalPath(searchParams.get('redirect'));

  if (!isLoading && isAuthenticated) {
    return <Navigate to={target} replace />;
  }

  return <AuthPage onContinue={() => navigate(target, { replace: true })} />;
}

function AdminIndex() {
  const { hasPermission, hasRole } = useAuth();
  const first = adminRoutes.find((route) =>
    (!route.permissionKey || hasPermission(route.permissionKey)) &&
    (!route.permissionKeys?.length || route.permissionKeys.some(hasPermission)) &&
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
            {/* Chọn vé/hold là phiên mua hàng: phải đăng nhập trước khi vào màn này.
                ProtectedRoute đưa qua /auth?redirect=... rồi quay lại đúng URL. */}
            <Route element={<ProtectedRoute />}>
              <Route path="/event/:id/booking" element={<EventBookingPage />} />
            </Route>
            <Route path="/event/:id" element={<EventDetailPage />} />
            <Route path="/terms" element={<TermsPage />} />
            <Route path="/auth" element={<AuthPageWithRedirect />} />
            <Route path="/auth/confirm-email" element={<ConfirmEmailPage />} />
            <Route path="/auth/resend-confirmation" element={<ResendConfirmationPage />} />
            <Route path="/auth/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/auth/reset-password" element={<ResetPasswordPage />} />
            {/* Buyer account pages require a session, not an organizer/admin role. */}
            <Route element={<ProtectedRoute />}>
              <Route path="/account" element={<AccountLanguageProvider><Outlet /></AccountLanguageProvider>}>
                <Route element={<AccountSettingsLayout />}>
                  <Route index element={<Navigate to="profile" replace />} />
                  <Route path="profile" element={<AccountProfilePage />} />
                  <Route path="security" element={<AccountSecurityPage />} />
                  <Route path="devices" element={<AccountDevicesPage />} />
                  <Route path="tickets" element={<TicketWalletPage />}>
                    <Route index element={<TicketWalletListPage />} />
                    <Route path=":ticketId" element={<TicketDetailPage />}>
                      <Route path="qr" element={<TicketQrPage />} />
                    </Route>
                  </Route>
                </Route>
                <Route path="security/two-factor/setup" element={<TwoFactorSetupPage />} />
              </Route>
              {/* Preserve the old wallet link; replace the URL with its account route. */}
              <Route path="/my-tickets" element={<Navigate to="/account/tickets" replace />} />
            </Route>
            <Route path="*" element={<NotFoundPage />} />
          </Route>

          {/* Checkout và các trang quay lại từ provider đều đọc tài nguyên owner-scoped
              nên cần phiên. ProtectedRoute đưa buyer qua /auth rồi quay lại đúng URL;
              sessionStorage giữ mã đơn/hold (chỉ resource id) xuyên suốt. */}
          <Route element={<ProtectedRoute />}>
            <Route path="/checkout/:holdId" element={<CheckoutPage />} />
            <Route path="/payment/return" element={<PaymentReturnPage />} />
            <Route path="/payment/paypal/return" element={<PayPalReturnPage />} />
            <Route path="/payment/paypal/cancel" element={<PayPalReturnPage />} />
          </Route>

          <Route element={<ProtectedRoute />}>
            <Route path="/payment/test" element={<PaymentTestPage />} />
            <Route path="/payment/paypal" element={<PayPalPaymentTestPage />} />
            <Route path="/map" element={<SeatingMapPage />} />
          </Route>

          {/* The shell can reopen from service-worker cache; online APIs still require staff auth. */}
          <Route path="/scanner" element={<StaffScannerPage />} />

          <Route path="/admin" element={<ProtectedRoute area="admin" />}>
            <Route element={<AdminLayout />}>
              <Route index element={<AdminIndex />} />
              {adminRoutes.map(({ path, component: Page, permissionKey, permissionKeys, roleName, requirePrivilegedMfa }) => (
                <Route key={path} path={path} element={
                  <ProtectedRoute permissionKey={permissionKey} permissionKeys={permissionKeys} roleName={roleName} requirePrivilegedMfa={requirePrivilegedMfa}><Page /></ProtectedRoute>
                } />
              ))}
            </Route>
          </Route>

          <Route element={<OrganizerLocaleProvider><Outlet /></OrganizerLocaleProvider>}>
            {/* Organizer pages keep existing list/edit URLs. */}
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.read.own" />}>
              <Route path="/my-events" element={<MyEventsPage />} />
              <Route path="/my-events/venues" element={<VenuesPage />} />
              <Route path="/my-events/venues/:venueId" element={<VenueDetailPage />} />
            </Route>
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.create" />}>
              <Route path="/create" element={<CreateEventPage />} />
            </Route>
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.update" />}>
              <Route path="/edit/:id" element={<CreateEventPage />} />
              <Route path="/my-events/:eventId/map" element={<MapEditorPage />} />
              <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
            </Route>
            {/* Organizer Center — route scope keeps organization identity explicit. */}
            <Route element={<ProtectedRoute area="my-events" />}>
              <Route path="/my-events/overview" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerPortfolioOverviewPage /></ProtectedRoute>} />
              <Route path="/my-events/orders" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerOrderPortfolioPage /></ProtectedRoute>} />
              <Route path="/my-events/tickets" element={<ProtectedRoute permissionKey="catalog.events.attendees.read"><OrganizerTicketsManagementPage /></ProtectedRoute>} />
              <Route path="/my-events/members" element={<ProtectedRoute permissionKeys={['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global']}><EventTeamPage /></ProtectedRoute>} />
              <Route path="/my-events/:eventId/*" element={<LegacyOrganizerEventRedirect />} />
              <Route path="/org/:orgId/events/:eventId" element={<EventWorkspaceLayout />}>
                <Route index element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventOverviewPage /></ProtectedRoute>} />
                <Route path="reports" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventReportsPage /></ProtectedRoute>} />
                <Route path="orders" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerOrdersPage /></ProtectedRoute>} />
                <Route path="attendees" element={<ProtectedRoute permissionKey="catalog.events.attendees.read"><EventAttendeesPage /></ProtectedRoute>} />
                <Route path="tickets" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventTicketsPage /></ProtectedRoute>} />
                <Route path="promotions" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventComingSoonPage section="promotions" /></ProtectedRoute>} />
                <Route path="finance" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventFinancePage /></ProtectedRoute>} />
                <Route path="checkin" element={<ProtectedRoute permissionKey="admission.assignment.manage" requirePrivilegedMfa><OrganizerGatesPage /></ProtectedRoute>} />
                <Route path="team" element={<ProtectedRoute permissionKeys={['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global']}><EventTeamPage /></ProtectedRoute>} />
                <Route path="settings" element={<ProtectedRoute permissionKey="catalog.events.update"><EventSettingsRedirect /></ProtectedRoute>} />
                <Route path="gates" element={<Navigate to="../checkin" relative="path" replace />} />
              </Route>
            </Route>
          </Route>
        </Routes>
      </Suspense>
    </RouteErrorBoundary>
  );
}
