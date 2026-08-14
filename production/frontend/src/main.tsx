import React, { Suspense, lazy, useMemo, useState } from 'react';
import ReactDOM from 'react-dom/client';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider, useAuth } from './shared/auth';
import './styles.css';
import './shared/tokens.css';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));

function App() {
  const [route, setRoute] = useState<'home' | 'map'>('home');
  const { isAuthenticated, login, logout } = useAuth();

  const content = useMemo(() => {
    if (route === 'map') {
      return (
        <ProtectedRoute>
          <Suspense fallback={<main className="page">Dang tai so do...</main>}>
            <SeatingMapPage />
          </Suspense>
        </ProtectedRoute>
      );
    }

    return (
      <main className="page">
        <h1>Ticketing operations</h1>
        <p>Production frontend scaffold for authenticated ticketing workflows.</p>
      </main>
    );
  }, [route]);

  return (
    <>
      <header className="topbar">
        <button type="button" onClick={() => setRoute('home')}>Home</button>
        <button type="button" onClick={() => setRoute('map')}>Map</button>
        {isAuthenticated ? (
          <button type="button" onClick={logout}>Logout</button>
        ) : (
          <button type="button" onClick={login}>Login mock</button>
        )}
      </header>
      {content}
    </>
  );
}

function ProtectedRoute({ children }: { children: React.ReactNode }) {
  const { isAuthenticated } = useAuth();

  if (!isAuthenticated) {
    return (
      <main className="page" role="alert">
        <h1>Can dang nhap</h1>
        <p>Protected routes require an access token held in memory.</p>
      </main>
    );
  }

  return <>{children}</>;
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <AuthProvider>
        <App />
      </AuthProvider>
    </ErrorBoundary>
  </React.StrictMode>
);
