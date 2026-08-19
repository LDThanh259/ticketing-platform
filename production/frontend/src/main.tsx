import React, { Suspense, lazy, useMemo, useState } from 'react';
import ReactDOM from 'react-dom/client';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider, useAuth } from './shared/auth';
import { injectGlobalStyles } from './theme/styles';
import './assets/css/App.css';
import './assets/css/MiniCalendar.css';
import './styles.css';
import './shared/tokens.css';

import { AdminLayout } from './layouts/admin';
import { AuthPage } from './auth/AuthPage';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));

type AppRouteName = 'home' | 'map' | 'admin' | 'auth';

const topbarLinks: { label: string; route: AppRouteName; icon: string }[] = [
  { label: 'Home', route: 'home', icon: '🏠' },
  { label: 'Map', route: 'map', icon: '🗺️' },
  { label: 'Admin', route: 'admin', icon: '🛡️' },
  { label: 'Auth', route: 'auth', icon: '🔐' },
];

function App() {
  const [route, setRoute] = useState<AppRouteName>('auth');
  const { isAuthenticated, isLoading, login, logout } = useAuth();

  const content = useMemo(() => {
    if (route === 'admin') {
      return (
        <ProtectedRoute onLoginRoute={() => setRoute('auth')}>
          <AdminLayout />
        </ProtectedRoute>
      );
    }

    if (route === 'map') {
      return (
        <ProtectedRoute onLoginRoute={() => setRoute('auth')}>
          <Suspense fallback={<main className="page">Dang tai so do...</main>}>
            <SeatingMapPage />
          </Suspense>
        </ProtectedRoute>
      );
    }

    if (route === 'auth') {
      return <AuthPage />;
    }

    return (
      <main className="page">
        <h1>Ticketing operations</h1>
        <p>Production frontend for authenticated ticketing workflows.</p>
        {!isAuthenticated && !isLoading && (
          <button type="button" onClick={() => setRoute('auth')}>
            Mo man dang nhap
          </button>
        )}
      </main>
    );
  }, [route, isAuthenticated, isLoading]);

  return (
    <>
      <header className="topbar">
        {topbarLinks.map((link) => (
          <button
            key={link.route}
            type="button"
            className={route === link.route ? 'topbar-active' : undefined}
            onClick={() => setRoute(link.route)}
          >
            {link.icon} {link.label}
          </button>
        ))}
        {isLoading ? (
          <span>Checking session...</span>
        ) : isAuthenticated ? (
          <button
            type="button"
            onClick={() => {
              void logout();
            }}
          >
            Logout
          </button>
        ) : (
          <button type="button" onClick={login}>
            Login
          </button>
        )}
      </header>
      {content}
    </>
  );
}

function ProtectedRoute({
  children,
  onLoginRoute,
}: {
  children: React.ReactNode;
  onLoginRoute: () => void;
}) {
  const { isAuthenticated, isLoading } = useAuth();

  if (isLoading) {
    return <main className="page">Checking session...</main>;
  }

  if (!isAuthenticated) {
    return (
      <main className="page" role="alert">
        <h1>Can dang nhap</h1>
        <p>Protected routes require an authenticated BFF session cookie.</p>
        <button type="button" onClick={onLoginRoute}>
          Mo man dang nhap
        </button>
      </main>
    );
  }

  return <>{children}</>;
}

injectGlobalStyles();

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <AuthProvider>
        <App />
      </AuthProvider>
    </ErrorBoundary>
  </React.StrictMode>
);
