import React, { createContext, useContext, useEffect, useMemo, useState, useCallback, useRef } from 'react';
import { ApiError } from './apiTypes';
import { apiFetch, SESSION_UNAUTHORIZED_EVENT } from './apiClient.v2';

export { ApiError, type ApiProblemDetails } from './apiTypes';

export interface UserSessionData {
  authenticated: boolean;
  authStrength: string;
  subject?: string;
  userName?: string | null;
  roles?: string[];
  permissions?: string[];
  expiresAt?: string;
  guest?: { id?: string; expiresAt?: string };
}

interface AuthState {
  session: UserSessionData | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  sessionError: unknown | null;
  rateLimited: { isRateLimited: boolean; retryAfterSeconds?: number };
  login: () => void;
  logout: () => Promise<boolean>;
  refresh: () => Promise<void>;
  reloadSession: () => Promise<void>;
  hasPermission: (permissionKey: string) => boolean;
  hasRole: (roleName: string) => boolean;
}

const AuthContext = createContext<AuthState | null>(null);
const guest: UserSessionData = { authenticated: false, authStrength: 'guest' };

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [session, setSession] = useState<UserSessionData | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [sessionError, setSessionError] = useState<unknown | null>(null);
  const [retryAt, setRetryAt] = useState<number | null>(null);
  const [rateLimited, setRateLimited] = useState<AuthState['rateLimited']>({ isRateLimited: false });
  const request = useRef<AbortController | null>(null);
  const sessionRef = useRef<UserSessionData | null>(null);
  const channel = useRef<BroadcastChannel | null>(null);

  const applySession = useCallback((next: UserSessionData | null) => {
    sessionRef.current = next;
    setSession(next);
  }, []);

  const invalidate = useCallback(() => {
    request.current?.abort();
    applySession(guest);
    setSessionError(null);
    setIsLoading(false);
    setRateLimited({ isRateLimited: false });
    setRetryAt(null);
  }, [applySession]);

  const loadSession = useCallback(async (rotate = false) => {
    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    const { signal } = controller;
    if (!rotate) {
      // Initial resolution must always gate privileged content on the server answer.
      setIsLoading(true);
      setSessionError(null);
      applySession(null);
    }
    try {
      if (rotate) await apiFetch('/api/v1/session/refresh', { method: 'POST', signal });
      const data = await apiFetch<UserSessionData>('/api/v1/session', { signal });
      if (signal.aborted) return;
      if (!data || typeof data.authenticated !== 'boolean' || typeof data.authStrength !== 'string'
        || (data.authenticated && (data.authStrength !== 'oidc' || !data.expiresAt || !Number.isFinite(Date.parse(data.expiresAt))))
        || (data.roles != null && (!Array.isArray(data.roles) || !data.roles.every(role => typeof role === 'string')))
        || (data.permissions != null && (!Array.isArray(data.permissions) || !data.permissions.every(key => typeof key === 'string')))) {
        throw new ApiError(502, 'Phản hồi phiên không hợp lệ.');
      }
      applySession(data.authenticated && Date.parse(data.expiresAt!) <= Date.now() ? guest : data);
      setRateLimited({ isRateLimited: false });
      setRetryAt(null);
    } catch (error) {
      if (signal.aborted) return;
      const limited = error instanceof ApiError && error.status === 429;
      const delay = limited ? (error.retryAfterSeconds ?? 60) : 30;
      setRetryAt(Date.now() + Math.max(5, delay) * 1000);
      setRateLimited({ isRateLimited: limited, retryAfterSeconds: limited ? delay : undefined });
      if (error instanceof ApiError && error.status === 401) {
        // Session revoked/expired server-side: the cookie is already gone.
        invalidate();
        return;
      }
      if (!sessionRef.current || sessionRef.current === guest) {
        // No established session: page stays protected with a retry, never a guest render.
        setSessionError(error);
      }
      // A transient failure during an established session keeps that session;
      // the retry timer and expiry timer still fail closed if it cannot recover.
    } finally {
      if (!signal.aborted) setIsLoading(false);
    }
  }, [applySession, invalidate]);

  const reloadSession = useCallback(() => loadSession(), [loadSession]);
  const refresh = useCallback(() => loadSession(true), [loadSession]);

  useEffect(() => {
    void reloadSession();
    const onUnauthorized = () => invalidate();
    const onFocus = () => { if (!request.current || !document.hidden) void reloadSession(); };
    window.addEventListener(SESSION_UNAUTHORIZED_EVENT, onUnauthorized);
    window.addEventListener('focus', onFocus);
    // Only a logout marker crosses tabs; no credentials or session payloads in storage.
    if (typeof BroadcastChannel !== 'undefined') {
      channel.current = new BroadcastChannel('ticketing-session');
      channel.current.onmessage = (event) => { if (event.data === 'logout') invalidate(); };
    }
    return () => {
      request.current?.abort();
      window.removeEventListener(SESSION_UNAUTHORIZED_EVENT, onUnauthorized);
      window.removeEventListener('focus', onFocus);
      channel.current?.close();
      channel.current = null;
    };
  }, [invalidate, reloadSession]);

  const login = useCallback(() => {
    const { pathname, search, hash } = window.location;
    const current = `${pathname}${search}${hash}`;
    window.location.assign(pathname.startsWith('/auth') ? '/auth' : `/auth?redirect=${encodeURIComponent(current)}`);
  }, []);

  const logout = useCallback(async (): Promise<boolean> => {
    request.current?.abort();
    setIsLoading(true);
    try {
      await apiFetch('/auth/logout', { method: 'POST' });
      invalidate();
      channel.current?.postMessage('logout');
      return true;
    } catch (error) {
      // Never claim server logout succeeded on a network/CSRF failure.
      setSessionError(error);
      setIsLoading(false);
      return false;
    }
  }, [invalidate]);

  useEffect(() => {
    if (!session?.authenticated || !session.expiresAt) return;
    const expiresAt = Date.parse(session.expiresAt);
    const expire = setTimeout(invalidate, Math.max(0, expiresAt - Date.now()));
    const rotate = setTimeout(() => { void refresh(); },
      Math.max(5000, (retryAt ?? expiresAt - 60000) - Date.now()));
    return () => { clearTimeout(expire); clearTimeout(rotate); };
  }, [session, retryAt, refresh, invalidate]);

  const isAuthenticated = session?.authenticated === true && !isLoading;
  // Display hints only. The server enforces deny/scope/MFA on every request.
  const hasPermission = useCallback((key: string) =>
    isAuthenticated && (session?.permissions?.includes(key) ?? false), [isAuthenticated, session]);
  const hasRole = useCallback((role: string) =>
    isAuthenticated && (session?.roles?.includes(role) ?? false), [isAuthenticated, session]);

  const value = useMemo<AuthState>(() => ({
    session, isAuthenticated, isLoading, sessionError, rateLimited,
    login, logout, refresh, reloadSession, hasPermission, hasRole,
  }), [session, isAuthenticated, isLoading, sessionError, rateLimited, login, logout, refresh, reloadSession, hasPermission, hasRole]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const value = useContext(AuthContext);
  if (!value) throw new Error('useAuth must be used inside AuthProvider');
  return value;
}
