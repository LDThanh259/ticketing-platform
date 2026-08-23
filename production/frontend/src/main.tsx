import React, { Suspense, lazy, useState } from 'react';
import ReactDOM from 'react-dom/client';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider, useAuth } from './shared/auth';
import { LoadingState } from './components/ui/LoadingState';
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
import { ToastProvider } from './components/ui/Toast';
import Header, { type HeaderNavItem } from './components/layout/Header';
import Footer from './components/layout/Footer';
import { HomePage } from './home/HomePage';
import CatalogPage from './catalog/CatalogPage';
import EventDetailPage from './catalog/EventDetailPage';
import CreateEventPage from './createEvent/CreateEventPage';
import MyEventsPage from './organizer/MyEventsPage';

const SeatingMapPage = lazy(() => import('./map/SeatingMapPage'));

type AppRouteName = 'home' | 'map' | 'catalog' | 'event' | 'admin' | 'auth' | 'my-events';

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
  const [creatingEvent, setCreatingEvent] = useState(false);
  const [editingEventId, setEditingEventId] = useState<string | null>(null);
  const [selectedEventId, setSelectedEventId] = useState<string | null>(null);
  const { isAuthenticated, login, logout, session } = useAuth();

  const navigate = (next: AppRouteName | string) => {
    if (next === 'home' || next === 'map' || next === 'catalog' || next === 'event' || next === 'admin' || next === 'auth' || next === 'my-events') {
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
    if (!isAuthenticated) {
      login();
      return;
    }
    setEditingEventId(null);
    setCreatingEvent(true);
  };

  const handleEditEvent = (eventId: string) => {
    setEditingEventId(eventId);
    setCreatingEvent(true);
  };

  const handleLogout = () => {
    void logout().then(() => navigate('home'));
  };

  const handleSelectEvent = (eventId: string) => {
    setSelectedEventId(eventId);
    setRoute('event');
  };

  const handleBackFromEvent = () => {
    setSelectedEventId(null);
    setRoute('catalog');
  };

  const renderContent = () => {
    if (creatingEvent) {
      return (
        <CreateEventPage
          editingEventId={editingEventId}
          onClose={() => setCreatingEvent(false)}
          onCreated={() => {
            setCreatingEvent(false);
            setEditingEventId(null);
            navigate('catalog');
          }}
          onNavigateEvents={() => {
            setCreatingEvent(false);
            setEditingEventId(null);
            navigate('my-events');
          }}
          onNavigateAccount={() => navigate('my-events')}
          onLogout={handleLogout}
        />
      );
    }

    if (route === 'my-events') {
      return (
        <ProtectedRoute area="my-events" onContinue={() => navigate('my-events')}>
          <MyEventsPage
            onCreateEvent={handleCreateEvent}
            onManageEvent={() => undefined}
            onEditEvent={(event) => handleEditEvent(event.id)}
            onNavigateAccount={() => navigate('my-events')}
            onLogout={handleLogout}
          />
        </ProtectedRoute>
      );
    }

    if (route === 'event' && selectedEventId) {
      return <EventDetailPage eventId={selectedEventId} onBack={handleBackFromEvent} />;
    }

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

    if (route === 'catalog') {
      return <CatalogPage searchQuery={searchQuery} onSelectEvent={handleSelectEvent} />;
    }

    if (route === 'auth') {
      return <AuthPage onContinue={() => navigate('admin')} />;
    }

    return <HomePage searchQuery={searchQuery} onCreateEvent={handleCreateEvent} />;
  };

  return (
    <>
      {route === 'admin' || route === 'my-events' || creatingEvent ? (
        // Admin console, My Events, and the create-event wizard own their chrome
        // (sidebar / sticky wizard header) — no public header/footer.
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
    return <main className="page"><LoadingState label="Đang kiểm tra phiên..." /></main>;
  }

  if (!isAuthenticated) {
    return <AuthPage redirectContext={area} onContinue={onContinue} />;
  }

  return <>{children}</>;
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <AuthProvider>
        <ToastProvider>
          <App />
        </ToastProvider>
      </AuthProvider>
    </ErrorBoundary>
  </React.StrictMode>
);
