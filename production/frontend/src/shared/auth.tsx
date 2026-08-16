import React, { createContext, useContext, useEffect, useMemo, useState, useCallback } from 'react';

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

export interface ApiProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  correlationId?: string;
  instance?: string;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem?: ApiProblemDetails;
  readonly retryAfterSeconds?: number;

  constructor(status: number, message: string, problem?: ApiProblemDetails, retryAfterSeconds?: number) {
    super(message);
    this.status = status;
    this.problem = problem;
    this.retryAfterSeconds = retryAfterSeconds;
  }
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

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000';

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<UserSessionData | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [rateLimited, setRateLimited] = useState<{ isRateLimited: boolean; retryAfterSeconds?: number }>({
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

  // Silent refresh timer
  useEffect(() => {
    if (!session?.authenticated || !session?.expiresAt) return;

    const expiresAtMs = new Date(session.expiresAt).getTime();
    const nowMs = Date.now();
    const refreshDelayMs = Math.max(5000, expiresAtMs - nowMs - 60000); // 60s before expiry

    const timer = setTimeout(async () => {
      try {
        const res = await fetch(`${apiBaseUrl}/api/v1/session/refresh`, {
          method: 'POST',
          credentials: 'include',
          headers: { Accept: 'application/json' },
        });
        if (res.ok) {
          await fetchSession();
        } else if (res.status === 401) {
          setSession({ authenticated: false, authStrength: 'guest' });
        }
      } catch {
        // ignore network error
      }
    }, refreshDelayMs);

    return () => clearTimeout(timer);
  }, [session, fetchSession]);

  const login = useCallback(() => {
    const returnUrl = encodeURIComponent(window.location.href);
    window.location.href = `${apiBaseUrl}/auth/login?returnUrl=${returnUrl}`;
  }, []);

  const logout = useCallback(async () => {
    try {
      await fetch(`${apiBaseUrl}/auth/logout`, { method: 'POST', credentials: 'include' });
    } catch {
      // ignore
    }
    setSession({ authenticated: false, authStrength: 'guest' });
  }, []);

  const refresh = useCallback(async () => {
    try {
      const res = await fetch(`${apiBaseUrl}/api/v1/session/refresh`, {
        method: 'POST',
        credentials: 'include',
        headers: { Accept: 'application/json' },
      });
      if (res.status === 429) {
        const retryHeader = res.headers.get('Retry-After');
        const retryAfter = retryHeader ? parseInt(retryHeader, 10) : 60;
        setRateLimited({ isRateLimited: true, retryAfterSeconds: retryAfter });
        return;
      }
      await fetchSession();
    } catch {
      setSession({ authenticated: false, authStrength: 'guest' });
    }
  }, [fetchSession]);

  const hasPermission = useCallback(
    (permissionKey: string): boolean => {
      if (!session?.authenticated) return false;
      if (session.roles?.includes('admin')) return true;
      return session.permissions?.includes(permissionKey) ?? false;
    },
    [session],
  );

  const hasRole = useCallback(
    (roleName: string): boolean => {
      if (!session?.authenticated) return false;
      return session.roles?.includes(roleName) ?? false;
    },
    [session],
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
    [session, isLoading, rateLimited, login, logout, refresh, hasPermission, hasRole],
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
