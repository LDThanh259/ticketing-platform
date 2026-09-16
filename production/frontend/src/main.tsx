import React, { Suspense, lazy } from 'react';
import ReactDOM from 'react-dom/client';
import {
  BrowserRouter,
  Routes,
  Route,
  Navigate,
  Outlet,
  useNavigate,
  useSearchParams,
} from 'react-router-dom';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider } from './shared/auth';
import { ToastProvider } from './components/ui/Toast';
import './tailwind.css';
import './assets/css/App.css';
import './assets/css/MiniCalendar.css';
import './styles.css';
import './shared/tokens.css';
import './components/ticketbox/ticketbox.css';
import './home/home.css';

import Header, { type HeaderNavItem } from './components/layout/Header';
import Footer from './components/layout/Footer';
import { HomePage } from './home/HomePage';
// import CatalogPage from './catalog/CatalogPage';
import EventDetailPage from './catalog/EventDetailPage';
import CreateEventPage from './createEvent/CreateEventPage';
import MyEventsPage from './organizer/MyEventsPage';
import { AdminLayout } from './layouts/admin';
import { AuthPage } from './auth/AuthPage';
import {
  ConfirmEmailPage,
  ForgotPasswordPage,
  ResendConfirmationPage,
  ResetPasswordPage,
} from './auth/AccountFlows';
import { AccountSecurityPage } from './auth/AccountSecurityPage';
import { ProtectedRoute } from './shared/ProtectedRoute';
import { ScrollToTop } from './components/scroll/ScrollToTop';
import { PaymentTestPage } from './payment/PaymentTestPage';
import { PaymentReturnPage } from './payment/PaymentReturnPage';
import { PayPalPaymentTestPage } from './payment/PayPalPaymentTestPage';
import { PayPalReturnPage } from './payment/PayPalReturnPage';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));
const MapEditorPage = lazy(() => import('./map/MapEditorPage'));

/**
 * Site navigation. Rendered by the root <Header />. Child pages never render
 * their own site header/nav — only the admin console keeps its own shell
 * chrome (sidebar + admin navbar), which replaces the public header on the
 * admin route.
 */
const navItems: HeaderNavItem[] = [
  { label: 'Trang chủ', route: '/', icon: '🏠' },
  { label: 'Sơ đồ ghế', route: '/map', icon: '🗺️' },
  { label: 'Quản trị', route: '/admin', icon: '🛡️' },
];

/**
 * Public layout: renders the site header + footer around public pages.
 */
function PublicLayout() {
  return (
    <>
      <Header navItems={navItems} />
      <Outlet />
      <Footer />
    </>
  );
}

/**
 * AuthPage wrapper that reads the ?redirect= search param and uses it
 * as the onContinue callback, so the user lands back where they were
 * after logging in.
 */
function AuthPageWithRedirect() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const redirect = searchParams.get('redirect');

  const handleContinue = () => {
    if (redirect) {
      navigate(decodeURIComponent(redirect), { replace: true });
    } else {
      navigate('/admin', { replace: true });
    }
  };

  return <AuthPage redirectContext="admin" onContinue={handleContinue} />;
}

/**
 * App shell — all routes are defined here.
 */
function App() {
  return (
    <Routes>
      {/* ── Public routes: header + content + footer ── */}
      <Route element={<PublicLayout />}>
        <Route path="/" element={<HomePage />} />
        {/* <Route path="/catalog" element={<CatalogPage />} /> */}
        <Route path="/event/:id" element={<EventDetailPage />} />
        <Route path="/auth" element={<AuthPageWithRedirect />} />
        <Route path="/auth/confirm-email" element={<ConfirmEmailPage />} />
        <Route path="/auth/resend-confirmation" element={<ResendConfirmationPage />} />
        <Route path="/auth/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/auth/reset-password" element={<ResetPasswordPage />} />
        <Route path="/payment/return" element={<PaymentReturnPage />} />
        <Route path="/payment/paypal/return" element={<PayPalReturnPage />} />
        <Route path="/payment/paypal/cancel" element={<PayPalReturnPage />} />
        <Route
          path="/account/security"
          element={
            <ProtectedRoute redirectTo="/account/security">
              <AccountSecurityPage />
            </ProtectedRoute>
          }
        />
      </Route>

      <Route path="/payment/test" element={<ProtectedRoute redirectTo="/payment/test"><PaymentTestPage /></ProtectedRoute>} />
      <Route path="/payment/paypal" element={<ProtectedRoute redirectTo="/payment/paypal"><PayPalPaymentTestPage /></ProtectedRoute>} />

      {/* ── Protected routes — own chrome, no public header/footer ── */}
      <Route path="/admin/*" element={<ProtectedRoute area="admin" />}>
        <Route path="*" element={<AdminLayout />} />
      </Route>

      <Route path="/my-events" element={<ProtectedRoute area="my-events" />}>
        <Route index element={<MyEventsPage />} />
      </Route>

      {/* Organizer map editor — cài đặt sơ đồ chỗ ngồi của sự kiện */}
      <Route path="/my-events/:eventId/map" element={<ProtectedRoute area="my-events" />}>
        <Route
          index
          element={
            <Suspense
              fallback={
                <div className="flex h-screen items-center justify-center bg-[#111419]">
                  <main className="page">Đang tải trình soạn sơ đồ...</main>
                </div>
              }
            >
              <MapEditorPage />
            </Suspense>
          }
        />
      </Route>

      <Route path="/map" element={<ProtectedRoute area="map" />}>
        <Route
          index
          element={
            <Suspense fallback={<main className="page">Đang tải sơ đồ...</main>}>
              <SeatingMapPage />
            </Suspense>
          }
        />
      </Route>

      <Route path="/create" element={<ProtectedRoute area="my-events" />}>
        <Route index element={<CreateEventPage />} />
      </Route>

      <Route path="/edit/:id" element={<ProtectedRoute area="my-events" />}>
        <Route index element={<CreateEventPage />} />
      </Route>

      {/* ── Catch-all → home ── */}
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <BrowserRouter>
        <ScrollToTop>
          <AuthProvider>
            <ToastProvider>
              <App />
            </ToastProvider>
          </AuthProvider>
        </ScrollToTop>
      </BrowserRouter>
    </ErrorBoundary>
  </React.StrictMode>
);
