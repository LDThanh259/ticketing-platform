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
import { adminRoutes } from './routes';
import { AuthPage } from './auth/AuthPage';
import { AccountLanguageProvider } from './auth/AccountSettingsContext';
import { POST_LOGIN_PATH, safeLocalPath } from './auth/accountApi';
import { useAuth } from './shared/auth';
import { ProtectedRoute } from './shared/ProtectedRoute';
import { EventPermissionGate, EventRoute } from './shared/eventAccess';
import { RouteErrorBoundary } from './shared/ErrorBoundary';
import { ForbiddenPage, NotFoundPage } from './shared/RouteStates';


const EventDetailPage = lazy(() => import('./catalog/EventDetailPage'));
const EventBookingPage = lazy(() => import('./catalog/EventDetailPage').then((module) => ({ default: module.EventBookingPage })));
const CreateEventPage = lazy(() => import('./createEvent/CreateEventPage'));
const MyEventsPage = lazy(() => import('./organizer/MyEventsPage'));
const AssignedEventsPage = lazy(() => import('./organizer/AssignedEventsPage'));
const VenuesPage = lazy(() => import('./organizer/VenuesPage'));
const VenueDetailPage = lazy(() => import('./organizer/VenueDetailPage'));
const OrganizerPortfolioOverviewPage = lazy(() => import('./organizer/OrganizerPortfolioOverviewPage'));
const OrganizerTicketsManagementPage = lazy(() => import('./organizer/OrganizerPortfolioOverviewPage').then((module) => ({ default: module.OrganizerTicketsManagementPage })));
const EventOverviewPage = lazy(() => import('./organizer/EventOverviewPage'));
const EventAttendeesPage = lazy(() => import('./organizer/EventAttendeesPage'));
const EventManualCheckInPage = lazy(() => import('./organizer/EventManualCheckInPage'));
const EventReportsPage = lazy(() => import('./organizer/EventReportsPage'));
const OrganizerGatesPage = lazy(() => import('./organizer/OrganizerGatesPage'));
const EventTicketsPage = lazy(() => import('./organizer/EventTicketsPage'));
const OrganizerOrdersPage = lazy(() => import('./operations/OrdersPage'));
const OrganizerOrderPortfolioPage = lazy(() => import('./operations/OrdersPage').then((module) => ({ default: module.OrganizerOrderPortfolioPage })));
const EventFinancePage = lazy(() => import('./organizer/EventFinancePage'));
const EventTeamPage = lazy(() => import('./organizer/EventTeamPage'));
const OrganizerMembersPage = lazy(() => import('./organizer/OrganizerMembersPage'));
const EventComingSoonPage = lazy(() => import('./organizer/EventComingSoonPage'));
const AdminLayout = lazy(() => import('./layouts/admin').then((module) => ({ default: module.AdminLayout })));
const ConfirmEmailPage = lazy(() => import('./auth/AccountFlows').then((module) => ({ default: module.ConfirmEmailPage })));
const ForgotPasswordPage = lazy(() => import('./auth/AccountFlows').then((module) => ({ default: module.ForgotPasswordPage })));
const ResendConfirmationPage = lazy(() => import('./auth/AccountFlows').then((module) => ({ default: module.ResendConfirmationPage })));
const ResetPasswordPage = lazy(() => import('./auth/AccountFlows').then((module) => ({ default: module.ResetPasswordPage })));
const AccountSecurityPage = lazy(() => import('./auth/AccountSecurityPage').then((module) => ({ default: module.AccountSecurityPage })));
const AccountProfilePage = lazy(() => import('./auth/AccountProfilePage').then((module) => ({ default: module.AccountProfilePage })));
const AccountDevicesPage = lazy(() => import('./auth/AccountDevicesPage').then((module) => ({ default: module.AccountDevicesPage })));
const AccountSettingsLayout = lazy(() => import('./auth/AccountSettingsLayout').then((module) => ({ default: module.AccountSettingsLayout })));
const TwoFactorSetupPage = lazy(() => import('./auth/TwoFactorSetupPage').then((module) => ({ default: module.TwoFactorSetupPage })));
const EventWorkspaceLayout = lazy(() => import('./organizer/EventWorkspace').then((module) => ({ default: module.EventWorkspaceLayout })));
const PaymentTestPage = lazy(() => import('./payment/PaymentTestPage').then((module) => ({ default: module.PaymentTestPage })));
const PaymentReturnPage = lazy(() => import('./payment/PaymentReturnPage').then((module) => ({ default: module.PaymentReturnPage })));
const PayPalPaymentTestPage = lazy(() => import('./payment/PayPalPaymentTestPage').then((module) => ({ default: module.PayPalPaymentTestPage })));
const PayPalReturnPage = lazy(() => import('./payment/PayPalReturnPage').then((module) => ({ default: module.PayPalReturnPage })));
const PendingCheckoutsPage = lazy(() => import('./checkout/PendingCheckoutsPage').then((module) => ({ default: module.PendingCheckoutsPage })));
const CheckoutPage = lazy(() => import('./checkout/CheckoutPage').then((module) => ({ default: module.CheckoutPage })));
const TermsPage = lazy(() => import('./checkout/TermsPage').then((module) => ({ default: module.TermsPage })));
const TicketDetailPage = lazy(() => import('./tickets/TicketWalletPage').then((module) => ({ default: module.TicketDetailPage })));
const TicketQrPage = lazy(() => import('./tickets/TicketWalletPage').then((module) => ({ default: module.TicketQrPage })));
const TicketWalletListPage = lazy(() => import('./tickets/TicketWalletPage').then((module) => ({ default: module.TicketWalletListPage })));
const TicketWalletPage = lazy(() => import('./tickets/TicketWalletPage').then((module) => ({ default: module.TicketWalletPage })));
const LegacyOrganizerEventRedirect = lazy(() => import('./organizer/LegacyOrganizerEventRedirect'));

function MyEventsEntry() {
  const { hasPermission } = useAuth();
  return hasPermission('catalog.events.read.own') ? <MyEventsPage /> : <AssignedEventsPage />;
}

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
  return <><Header /><Suspense fallback={<main className="page"><LoadingState /></main>}><Outlet /></Suspense>{!isBookingPage && <Footer />}</>;
}

/** Admins land in their workspace when no specific page was requested. */
function defaultLandingPath(hasRole: (role: string) => boolean): string {
  return hasRole('admin') ? '/admin' : '/';
}

function AuthPageWithRedirect() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const { isAuthenticated, isLoading, hasRole } = useAuth();
  const requested = searchParams.get('redirect');
  const target = requested ? safeLocalPath(requested) : defaultLandingPath(hasRole);

  if (!isLoading && isAuthenticated) {
    return <Navigate to={target} replace />;
  }

  return <AuthPage onContinue={() => navigate(target, { replace: true })} />;
}

/** OIDC return point for logins without ?redirect=: roles are known only after the session loads. */
function PostLoginRedirect() {
  const { isAuthenticated, isLoading, hasRole } = useAuth();
  if (isLoading) return <main className="page"><LoadingState label="Đang kiểm tra phiên..." /></main>;
  return <Navigate to={isAuthenticated ? defaultLandingPath(hasRole) : '/'} replace />;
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
              <Route path="/account" element={<AccountLanguageProvider fixedLocale="vi"><Outlet /></AccountLanguageProvider>}>
                <Route element={<AccountSettingsLayout />}>
                  <Route index element={<Navigate to="profile" replace />} />
                  <Route path="profile" element={<AccountProfilePage />} />
                  <Route path="security" element={<AccountSecurityPage />} />
                  <Route path="devices" element={<AccountDevicesPage />} />
                  <Route path="pending" element={<PendingCheckoutsPage />} />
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
            <Route element={<PublicLayout />}>
              <Route path="/checkout/:holdId" element={<CheckoutPage />} />
              <Route path="/payment/return" element={<PaymentReturnPage />} />
              <Route path="/payment/paypal/return" element={<PayPalReturnPage />} />
              <Route path="/payment/paypal/cancel" element={<PayPalReturnPage />} />
            </Route>
          </Route>

          <Route element={<ProtectedRoute />}>
            <Route path="/payment/test" element={<PaymentTestPage />} />
            <Route path="/payment/paypal" element={<PayPalPaymentTestPage />} />
            <Route path="/map" element={<SeatingMapPage />} />
          </Route>

          <Route path={POST_LOGIN_PATH} element={<PostLoginRedirect />} />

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

          <Route element={<Outlet />}>
            {/* Organizer pages keep existing list/edit URLs. */}
            {/* Không có quyền tổ chức thì /my-events là danh sách sự kiện được phân công. */}
            <Route element={<ProtectedRoute area="my-events" />}>
              <Route path="/my-events" element={<MyEventsEntry />} />
              <Route path="/my-events/assigned" element={<AssignedEventsPage />} />
              <Route path="/edit/:id" element={<EventRoute orgPermission="catalog.events.update" eventPermission="event.update"><CreateEventPage /></EventRoute>} />
              <Route path="/my-events/:eventId/map" element={<EventRoute param="eventId" orgPermission="catalog.events.update" eventPermission="event.maps.edit"><MapEditorPage /></EventRoute>} />
            </Route>
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.read.own" />}>
              <Route path="/my-events/venues" element={<VenuesPage />} />
              <Route path="/my-events/venues/:venueId" element={<VenueDetailPage />} />
            </Route>
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.create" />}>
              <Route path="/create" element={<CreateEventPage />} />
            </Route>
            <Route element={<ProtectedRoute area="my-events" permissionKey="catalog.events.update" />}>
              <Route path="/my-events/venues/:venueId/map" element={<MapEditorPage />} />
            </Route>
            {/* Organizer Center — route scope keeps organization identity explicit. */}
            <Route element={<ProtectedRoute area="my-events" />}>
              <Route path="/my-events/overview" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerPortfolioOverviewPage /></ProtectedRoute>} />
              <Route path="/my-events/orders" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerOrderPortfolioPage /></ProtectedRoute>} />
              <Route path="/my-events/tickets" element={<ProtectedRoute permissionKey="catalog.events.attendees.read"><OrganizerTicketsManagementPage /></ProtectedRoute>} />
              <Route path="/my-events/members" element={<ProtectedRoute permissionKeys={['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global']}><OrganizerMembersPage /></ProtectedRoute>} />
              <Route path="/my-events/:eventId/*" element={<LegacyOrganizerEventRedirect />} />
              <Route path="/org/:orgId/events/:eventId" element={<EventWorkspaceLayout />}>
                <Route index element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventOverviewPage /></ProtectedRoute>} />
                <Route path="reports" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventReportsPage /></ProtectedRoute>} />
                <Route path="orders" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><OrganizerOrdersPage /></ProtectedRoute>} />
                <Route path="attendees" element={<ProtectedRoute permissionKey="catalog.events.attendees.read"><EventAttendeesPage /></ProtectedRoute>} />
                <Route path="tickets" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventTicketsPage /></ProtectedRoute>} />
                <Route path="promotions" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventComingSoonPage section="promotions" /></ProtectedRoute>} />
                <Route path="finance" element={<ProtectedRoute permissionKey="catalog.events.reports.read"><EventFinancePage /></ProtectedRoute>} />
                <Route path="checkin" element={<ProtectedRoute requirePrivilegedMfa><EventPermissionGate orgPermission="admission.assignment.manage" eventPermission="event.gates.manage"><OrganizerGatesPage /></EventPermissionGate></ProtectedRoute>} />
                <Route path="manual-checkin" element={<ProtectedRoute permissionKey="admission.checkin.manual"><EventManualCheckInPage /></ProtectedRoute>} />
                <Route path="team" element={<EventPermissionGate orgPermission={['identity.users.read.org', 'identity.roles.manage.org', 'identity.organizations.read.global', 'identity.organizations.manage.global']} eventPermission="event.staff.manage"><EventTeamPage /></EventPermissionGate>} />
                <Route path="settings" element={<EventPermissionGate orgPermission="catalog.events.update" eventPermission="event.update"><EventSettingsRedirect /></EventPermissionGate>} />
                <Route path="gates" element={<Navigate to="../checkin" relative="path" replace />} />
              </Route>
            </Route>
          </Route>
        </Routes>
      </Suspense>
    </RouteErrorBoundary>
  );
}
