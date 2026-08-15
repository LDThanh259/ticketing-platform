import React, { createContext, useContext, useEffect, useMemo, useState } from 'react';
import { ApiError, createApiClient, type Session } from './generatedApiClient';

interface AuthState {
  session: Session | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  login: () => void;
  logout: () => Promise<void>;
  refresh: () => Promise<void>;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<Session | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const api = useMemo(() => createApiClient(), []);

  useEffect(() => {
    const controller = new AbortController();
    (async () => {
      try {
        const next = await api.getSession(controller.signal);
        setSession(next);
      } catch (err) {
        if (controller.signal.aborted) return;
        if (err instanceof ApiError && err.status === 401) {
          setSession({ authenticated: false, authStrength: 'guest' });
          return;
        }
        setSession({ authenticated: false, authStrength: 'guest' });
      } finally {
        if (!controller.signal.aborted) {
          setIsLoading(false);
        }
      }
    })();
    return () => controller.abort();
  }, [api]);

  const value = useMemo<AuthState>(() => ({
    session,
    isAuthenticated: session?.authenticated === true,
    isLoading,
    login: () => {
      const returnUrl = encodeURIComponent(window.location.href);
      window.location.href = `/auth/login?returnUrl=${returnUrl}`;
    },
    logout: async () => {
      try {
        await fetch('/auth/logout', { method: 'POST', credentials: 'include' });
      } catch {
        // ignore network errors; clear local session either way
      }
      setSession({ authenticated: false, authStrength: 'guest' });
    },
    refresh: async () => {
      try {
        await api.refreshSession();
        const next = await api.getSession();
        setSession(next);
      } catch (err) {
        setSession({ authenticated: false, authStrength: 'guest' });
        if (err instanceof ApiError && err.status === 401) {
          window.location.href = `/auth/login?returnUrl=${encodeURIComponent(window.location.href)}`;
        }
      }
    },
  }), [session, isLoading, api]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider');
  }

  return value;
}
