import React, { createContext, useContext, useEffect, useMemo, useState } from 'react';

export interface SessionInfo {
  authenticated: boolean;
  authStrength?: string;
  subject?: string | null;
  userName?: string | null;
  roles?: string[];
  guest?: { id: string; expiresAt: string };
  expiresAt?: string;
}

interface AuthState {
  session: SessionInfo | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  login: () => void;
  logout: () => Promise<void>;
  refresh: () => Promise<void>;
}

const AuthContext = createContext<AuthState | null>(null);

async function fetchSession(): Promise<SessionInfo> {
  const response = await fetch('/api/v1/session', {
    credentials: 'include',
    headers: { Accept: 'application/json' },
  });
  if (!response.ok) {
    throw new Error(`Session request failed with ${response.status}`);
  }
  return await response.json() as SessionInfo;
}

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<SessionInfo | null>(null);
  const [isLoading, setIsLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const next = await fetchSession();
        if (!cancelled) {
          setSession(next);
        }
      } catch {
        if (!cancelled) {
          setSession({ authenticated: false });
        }
      } finally {
        if (!cancelled) {
          setIsLoading(false);
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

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
      setSession({ authenticated: false });
    },
    refresh: async () => {
      const response = await fetch('/api/v1/session/refresh', {
        method: 'POST',
        credentials: 'include',
      });
      if (response.status === 401) {
        setSession({ authenticated: false });
        window.location.href = `/auth/login?returnUrl=${encodeURIComponent(window.location.href)}`;
        return;
      }
      const next = await fetchSession();
      setSession(next);
    },
  }), [session, isLoading]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider');
  }

  return value;
}
