import React, { createContext, useContext, useEffect, useMemo, useState, useCallback, useRef } from 'react';
import { ApiError } from './apiTypes';
import { apiFetch, SESSION_UNAUTHORIZED_EVENT } from './apiClient.v2';
import { getCurrentOrganizationId, setCurrentOrganizationId } from './organizationContext';
import { useConfirm } from '../components/ui/ConfirmDialog';

export { ApiError, type ApiProblemDetails } from './apiTypes';

export interface UserSessionData {
  authenticated: boolean;
  authStrength: string;
  isMfa?: boolean;
  privilegedMfaRequired?: boolean;
  subject?: string;
  userName?: string | null;
  /** Chưa phát hành trong token; BFF/session mới có. Dùng làm fallback cho displayName. */
  email?: string | null;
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
const ORGANIZATION_SUBJECT_KEY = 'ticketing.currentOrganizationSubject';

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const confirm = useConfirm();
  const [session, setSession] = useState<UserSessionData | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [sessionError, setSessionError] = useState<unknown | null>(null);
  const [retryAt, setRetryAt] = useState<number | null>(null);
  const [rateLimited, setRateLimited] = useState<AuthState['rateLimited']>({ isRateLimited: false });
  const request = useRef<AbortController | null>(null);
  const sessionRef = useRef<UserSessionData | null>(null);
  const channel = useRef<BroadcastChannel | null>(null);
  const organizationBootstrapAttempted = useRef(false);
  const suppressOrganizationReload = useRef(false);
  const hasResolvedInitialSession = useRef(false);

  const applySession = useCallback((next: UserSessionData | null) => {
    sessionRef.current = next;
    setSession(next);
  }, []);

  const invalidate = useCallback(() => {
    request.current?.abort();
    applySession(guest);
    hasResolvedInitialSession.current = false;
    organizationBootstrapAttempted.current = false;
    setSessionError(null);
    setIsLoading(false);
    setRateLimited({ isRateLimited: false });
    setRetryAt(null);
  }, [applySession]);

  const loadSession = useCallback(async (rotate = false, withoutOrganization = false) => {
    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    const { signal } = controller;
    if (!rotate) {
      // Initial resolution must always gate privileged content on the server answer.
      setIsLoading(true);
      setSessionError(null);
      if (!sessionRef.current?.authenticated) {
        hasResolvedInitialSession.current = false;
        applySession(null);
      }
    }
    try {
      if (rotate) await apiFetch('/api/v1/session/refresh', { method: 'POST', signal });
      // Resolve the cookie identity without applying a persisted organization from another account.
      const data = await apiFetch<UserSessionData>('/api/v1/session', {
        signal,
        ...(!rotate && (withoutOrganization || !organizationBootstrapAttempted.current) ? { headers: {} } : {}),
      });
      if (signal.aborted) return;
      if (!data || typeof data.authenticated !== 'boolean' || typeof data.authStrength !== 'string'
        || (data.isMfa != null && typeof data.isMfa !== 'boolean')
        || (data.privilegedMfaRequired != null && typeof data.privilegedMfaRequired !== 'boolean')
        || (data.authenticated && (data.authStrength !== 'oidc' || !data.expiresAt || !Number.isFinite(Date.parse(data.expiresAt))))
        || (data.roles != null && (!Array.isArray(data.roles) || !data.roles.every(role => typeof role === 'string')))
        || (data.permissions != null && (!Array.isArray(data.permissions) || !data.permissions.every(key => typeof key === 'string')))) {
        throw new ApiError(502, 'Phản hồi phiên không hợp lệ.');
      }
      const nextSession = data.authenticated && Date.parse(data.expiresAt!) <= Date.now() ? guest : data;
      const accountChanged = Boolean(nextSession.authenticated && nextSession.subject
        && sessionRef.current?.subject && sessionRef.current.subject !== nextSession.subject);
      if (accountChanged) {
        hasResolvedInitialSession.current = false;
        organizationBootstrapAttempted.current = false;
      }
      if (nextSession.authenticated && nextSession.subject) {
        const storedSubject = window.localStorage.getItem(ORGANIZATION_SUBJECT_KEY);
        if (storedSubject !== nextSession.subject) {
          suppressOrganizationReload.current = true;
          setCurrentOrganizationId(null);
          window.localStorage.setItem(ORGANIZATION_SUBJECT_KEY, nextSession.subject);
          suppressOrganizationReload.current = false;
        }
      }
      applySession(nextSession);
      if (accountChanged && rotate) {
        await loadSession(false, true);
        return;
      }
      if (nextSession.authenticated && !rotate && !organizationBootstrapAttempted.current) {
        organizationBootstrapAttempted.current = true;
        let selected: string | undefined;
        try {
          const organizations = await apiFetch<{ id: string }[]>('/api/v1/identity/my-organizations', { signal });
          const valid = organizations.filter((organization) => typeof organization?.id === 'string' && organization.id.trim());
          const current = getCurrentOrganizationId();
          selected = valid.find((organization) => organization.id === current)?.id ?? valid[0]?.id;
          if (selected !== current) {
            suppressOrganizationReload.current = true;
            setCurrentOrganizationId(selected ?? null);
            suppressOrganizationReload.current = false;
          }
        } catch (error) {
          if (signal.aborted) throw error;
          // Keep a same-account selection usable during a temporary membership-list outage.
          selected = getCurrentOrganizationId();
        }
        if (selected) {
          await loadSession();
          return;
        }
        if (accountChanged) {
          await loadSession(false, true);
          return;
        }
      }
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
      if (!signal.aborted) {
        hasResolvedInitialSession.current = true;
        setIsLoading(false);
      }
    }
  }, [applySession, invalidate]);

  const reloadSession = useCallback(() => loadSession(), [loadSession]);
  const refresh = useCallback(() => loadSession(true), [loadSession]);

  useEffect(() => {
    void reloadSession();
    const onUnauthorized = () => invalidate();
    let wasHidden = document.hidden;
    const onVisibilityChange = () => {
      if (document.hidden) {
        wasHidden = true;
      } else if (wasHidden) {
        // Refresh only after a real hidden→visible transition. Native file
        // pickers also fire focus, which must not reset the protected tree.
        wasHidden = false;
        void reloadSession();
      }
    };
    const onOrganizationChanged = () => { if (!suppressOrganizationReload.current) void reloadSession(); };
    window.addEventListener(SESSION_UNAUTHORIZED_EVENT, onUnauthorized);
    document.addEventListener('visibilitychange', onVisibilityChange);
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    // Only a logout marker crosses tabs; no credentials or session payloads in storage.
    if (typeof BroadcastChannel !== 'undefined') {
      channel.current = new BroadcastChannel('ticketing-session');
      channel.current.onmessage = (event) => { if (event.data === 'logout') invalidate(); };
    }
    return () => {
      request.current?.abort();
      window.removeEventListener(SESSION_UNAUTHORIZED_EVENT, onUnauthorized);
      document.removeEventListener('visibilitychange', onVisibilityChange);
      window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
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
    try {
      let pendingOfflineScans = 0;
      try {
        pendingOfflineScans = await import('../scanner/offlineScanner')
          .then(({ getOfflineScanCount }) => getOfflineScanCount());
      } catch {
        // Auth logout must work even where IndexedDB is unavailable.
      }
      if (pendingOfflineScans > 0 && !(await confirm({
        title: 'Đăng xuất khi còn lượt quét chưa đồng bộ?',
        description: `Còn ${pendingOfflineScans} lượt quét offline chưa đồng bộ. Đăng xuất sẽ xóa hàng đợi trên thiết bị.`,
        confirmLabel: 'Đăng xuất',
        cancelLabel: 'Tiếp tục làm việc',
        tone: 'danger',
      }))) return false;
      request.current?.abort();
      setIsLoading(true);
      await apiFetch('/auth/logout', { method: 'POST' });
      try {
        const { clearOfflineData } = await import('../scanner/offlineScanner');
        await clearOfflineData();
      } catch {
        // Sign-out still completes if browser storage is unavailable.
      }
      invalidate();
      channel.current?.postMessage('logout');
      return true;
    } catch (error) {
      // Never claim server logout succeeded on a network/CSRF failure.
      setSessionError(error);
      setIsLoading(false);
      return false;
    }
  }, [confirm, invalidate]);

  useEffect(() => {
    if (!session?.authenticated || !session.expiresAt) return;
    const expiresAt = Date.parse(session.expiresAt);
    const expire = setTimeout(invalidate, Math.max(0, expiresAt - Date.now()));
    const rotate = setTimeout(() => { void refresh(); },
      Math.max(5000, (retryAt ?? expiresAt - 60000) - Date.now()));
    return () => { clearTimeout(expire); clearTimeout(rotate); };
  }, [session, retryAt, refresh, invalidate]);

  // Gate the first session resolution, then keep an established protected tree
  // mounted while visibility/organization refreshes run in the background.
  const isAuthenticated = session?.authenticated === true && (!isLoading || hasResolvedInitialSession.current);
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
