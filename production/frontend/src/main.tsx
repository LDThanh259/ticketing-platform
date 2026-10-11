import React from 'react';
import ReactDOM from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { App } from './App';
import { ErrorBoundary } from './shared/ErrorBoundary';
import { AuthProvider } from './shared/auth';
import { ToastProvider } from './components/ui/Toast';
import { ScrollToTop } from './components/scroll/ScrollToTop';
import './tailwind.css';
import './assets/css/App.css';
import './assets/css/MiniCalendar.css';
import './styles.css';
import './shared/tokens.css';
import './components/ticketbox/ticketbox.css';
import './home/home.css';

if ('serviceWorker' in navigator) {
  window.addEventListener('load', () => {
    void navigator.serviceWorker.register('/service-worker.js');
  });
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <BrowserRouter>
      <ErrorBoundary>
        <ScrollToTop>
          <AuthProvider>
            <ToastProvider><App /></ToastProvider>
          </AuthProvider>
        </ScrollToTop>
      </ErrorBoundary>
    </BrowserRouter>
  </React.StrictMode>
);
