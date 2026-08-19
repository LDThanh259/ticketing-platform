import React, { Suspense, lazy, useState } from 'react';
import ReactDOM from 'react-dom/client';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider, useAuth } from './shared/auth';
import { injectGlobalStyles } from './theme/styles';
import './tailwind.css';
import './assets/css/App.css';
import './assets/css/MiniCalendar.css';
import './styles.css';
import './shared/tokens.css';
import './components/ticketbox/ticketbox.css';
import './home/home.css';

import { AdminLayout } from './layouts/admin';
import { AuthPage } from './auth/AuthPage';
import type { AuthRedirectContext } from './auth/types';
import Header, { type HeaderNavItem } from './components/layout/Header';
import Footer from './components/layout/Footer';
import { HomePage } from './home/HomePage';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));

type AppRouteName = 'home' | 'map' | 'admin' | 'auth';

/**
 * Site navigation. Rendered exactly once, by the single root <Header />.
 * Child pages never render their own site header/nav — only the admin console
 * keeps its own shell chrome (sidebar + admin navbar), which replaces the
 * public header on the admin route.
 */
const navItems: HeaderNavItem[] = [
  { label: 'Trang chủ', route: 'home', icon: '🏠' },
  { label: 'Sơ đồ ghế', route: 'map', icon: '🗺️' },
  { label: 'Quản trị', route: 'admin', icon: '🛡️' },
];

function App() {
  const [route, setRoute] = useState<AppRouteName>('home');
  const [searchQuery, setSearchQuery] = useState('');
  const { isAuthenticated, login, logout, session } = useAuth();

  const navigate = (next: AppRouteName | string) => {
    if (next === 'home' || next === 'map' || next === 'admin' || next === 'auth') {
      setRoute(next);
    } else {
      setRoute('home');
    }
  };

  const handleSearch = (value: string) => {
    setSearchQuery(value);
    setRoute('home');
  };

  const handleCreateEvent = () => {
    if (isAuthenticated) {
      window.alert('Tính năng tạo sự kiện đang được xây dựng. Vui lòng quay lại sau!');
      return;
    }
    login();
  };

  const handleLogout = () => {
    void logout().then(() => navigate('home'));
  };

  const renderContent = () => {
    if (route === 'admin') {
      // Admin console: own chrome (sidebar + admin navbar), no public header.
      return (
        <ProtectedRoute area="admin" onContinue={() => navigate('admin')}>
          <AdminLayout />
        </ProtectedRoute>
      );
    }

    if (route === 'map') {
      return (
        <ProtectedRoute area="map" onContinue={() => navigate('map')}>
          <Suspense fallback={<main className="page">Đang tải sơ đồ...</main>}>
            <SeatingMapPage />
          </Suspense>
        </ProtectedRoute>
      );
    }

    if (route === 'auth') {
      return <AuthPage onContinue={() => navigate('admin')} />;
    }

    return <HomePage searchQuery={searchQuery} onCreateEvent={handleCreateEvent} />;
  };

  return (
    <>
      {route === 'admin' ? (
        renderContent()
      ) : (
        <>
          <Header
            navItems={navItems}
            activeRoute={route}
            onNavigate={navigate}
            searchValue={searchQuery}
            onSearchChange={handleSearch}
            onSearch={handleSearch}
            onCreateEvent={handleCreateEvent}
            onLogin={() => navigate('auth')}
            onLogout={handleLogout}
            isAuthenticated={isAuthenticated}
            currentUserName={session?.userName ?? session?.subject}
          />
          {renderContent()}
          <Footer />
        </>
      )}
    </>
  );
}

function ProtectedRoute({
  children,
  area,
  onContinue,
}: {
  children: React.ReactNode;
  area: AuthRedirectContext;
  onContinue: () => void;
}) {
  const { isAuthenticated, isLoading } = useAuth();

  if (isLoading) {
    return <main className="page">Đang kiểm tra phiên...</main>;
  }

  if (!isAuthenticated) {
    return <AuthPage redirectContext={area} onContinue={onContinue} />;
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
