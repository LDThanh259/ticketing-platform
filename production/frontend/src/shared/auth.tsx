import React, { createContext, useContext, useEffect, useMemo, useState, useCallback } from 'react';
import { ApiError } from './apiTypes';
import { apiFetch, apiBaseUrl } from './apiClient.v2';

// Re-exported for consumers that historically imported these from './auth'.
export { ApiError, type ApiProblemDetails } from './apiTypes';

export interface UserSessionData {
  authenticated: boolean;
  authStrength: string;
  subject?: string;
  userName?: string;
  roles?: string[];
  permissions?: string[];
  expiresAt?: string;
  guest?: { id?: string; expiresAt?: string };
}

interface AuthState {
  session: UserSessionData | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  rateLimited: { isRateLimited: boolean; retryAfterSeconds?: number };
  login: () => void;
  logout: () => Promise<void>;
  refresh: () => Promise<void>;
  hasPermission: (permissionKey: string) => boolean;
  hasRole: (roleName: string) => boolean;
}

const AuthContext = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<UserSessionData | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [rateLimited, setRateLimited] = useState<{
    isRateLimited: boolean;
    retryAfterSeconds?: number;
  }>({
    isRateLimited: false,
  });

  const fetchSession = useCallback(async (signal?: AbortSignal) => {
    try {
      const response = await fetch(`${apiBaseUrl}/api/v1/session`, {
        credentials: 'include',
        headers: { Accept: 'application/json' },
        signal,
      });

      if (!response.ok) {
        setSession({ authenticated: false, authStrength: 'guest' });
        return;
      }

      const body = await response.json();
      const sessionData = (body?.data ?? body) as UserSessionData;
      setSession(sessionData);
      setRateLimited({ isRateLimited: false });
    } catch (err) {
      if (signal?.aborted) return;
      setSession({ authenticated: false, authStrength: 'guest' });
    } finally {
      if (!signal?.aborted) {
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    fetchSession(controller.signal);
    return () => controller.abort();
  }, [fetchSession]);

  /**
   * Kick off the custom account login: send the user to the SPA /auth page.
   * The credentials form there performs the JSON login + OIDC session dance.
   */
  const login = useCallback(() => {
    const { pathname, search } = window.location;
    const current = `${pathname}${search}`;
    window.location.assign(
      current && current !== '/' ? `/auth?redirect=${encodeURIComponent(current)}` : '/auth'
    );
  }, []);

  /**
   * Logout: server revokes the session and clears the auth/CSRF cookies.
   * Uses the shared client so the mutating POST carries the CSRF header
   * required by the account hardening contract (MIG-010).
   */
  const logout = useCallback(async () => {
    try {
      await apiFetch('/auth/logout', { method: 'POST' });
    } catch {
      // Server may already consider the session gone; local state must still reset.
    }
    setSession({ authenticated: false, authStrength: 'guest' });
  }, []);

  const refresh = useCallback(async () => {
    try {
      await apiFetch('/api/v1/session/refresh', { method: 'POST' });
      await fetchSession();
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status === 429) {
          const retryAfterSeconds = err.retryAfterSeconds ?? 60;
          setRateLimited({ isRateLimited: true, retryAfterSeconds });
          return;
        }
        if (err.status === 401) {
          // Session revoked/expired server-side — the cookie is already gone.
          setSession({ authenticated: false, authStrength: 'guest' });
          return;
        }
      }
      // Network/transient failure: keep the current session; the timer retries.
    }
  }, [fetchSession]);

  // Silent refresh timer: rotate the BFF session shortly before it expires.
  useEffect(() => {
    if (!session?.authenticated || !session?.expiresAt) return;

    const expiresAtMs = new Date(session.expiresAt).getTime();
    const nowMs = Date.now();
    const refreshDelayMs = Math.max(5000, expiresAtMs - nowMs - 60000); // 60s before expiry

    const timer = setTimeout(() => {
      void refresh();
    }, refreshDelayMs);

    return () => clearTimeout(timer);
  }, [session, refresh]);

  const hasPermission = useCallback(
    (permissionKey: string): boolean => {
      if (!session?.authenticated) return false;
      if (session.roles?.includes('admin')) return true;
      return session.permissions?.includes(permissionKey) ?? false;
    },
    [session]
  );

  const hasRole = useCallback(
    (roleName: string): boolean => {
      if (!session?.authenticated) return false;
      return session.roles?.includes(roleName) ?? false;
    },
    [session]
  );

  const value = useMemo<AuthState>(
    () => ({
      session,
      isAuthenticated: session?.authenticated === true,
      isLoading,
      rateLimited,
      login,
      logout,
      refresh,
      hasPermission,
      hasRole,
    }),
    [session, isLoading, rateLimited, login, logout, refresh, hasPermission, hasRole]
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error('useAuth must be used inside AuthProvider');
  }
  return value;
}
