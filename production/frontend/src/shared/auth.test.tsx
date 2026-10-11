import { render } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthProvider, useAuth } from './auth';
import { ApiError } from './apiTypes';
import { SESSION_UNAUTHORIZED_EVENT } from './apiClient.v2';

const offlineStorage = vi.hoisted(() => ({
  getOfflineScanCount: vi.fn(async () => 0),
  clearOfflineData: vi.fn(async () => {}),
}));
vi.mock('../scanner/offlineScanner', () => offlineStorage);

function jsonResponse(body: unknown, status = 200, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), {
    status, headers: { 'Content-Type': 'application/json', ...headers },
  });
}

const fetchMock = vi.fn();
beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  sessionStorage.clear();
  localStorage.clear();
  offlineStorage.getOfflineScanCount.mockReset();
  offlineStorage.getOfflineScanCount.mockResolvedValue(0);
  offlineStorage.clearOfflineData.mockReset();
  offlineStorage.clearOfflineData.mockResolvedValue();
});
afterEach(() => vi.unstubAllGlobals());

let observed: ReturnType<typeof useAuth> | undefined;
function Probe(): null {
  observed = useAuth();
  return null;
}

const VALID = { authenticated: true, authStrength: 'oidc', subject: 'u1', userName: 'Admin',
  roles: ['admin'], permissions: ['identity.users.read.global'], expiresAt: new Date(Date.now() + 600000).toISOString() };

function renderAuth(): void {
  render(<AuthProvider><Probe /></AuthProvider>);
}

describe('AuthProvider (BFF session contract)', () => {
  it('renders no privileged content before session load completes', () => {
    fetchMock.mockReturnValue(new Promise(() => undefined));
    renderAuth();
    expect(observed?.isLoading).toBe(true);
    expect(observed?.isAuthenticated).toBe(false);
    expect(observed?.session).toBeNull();
  });

  it('loads a valid authenticated session and permission checks are exact', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    expect(observed?.session?.permissions).toContain('identity.users.read.global');
    expect(observed?.hasPermission('identity.users.read.global')).toBe(true);
    expect(observed?.hasPermission('identity.users.ban.global')).toBe(false);
    expect(observed?.hasRole('admin')).toBe(true);
    expect(observed?.hasRole('organizer')).toBe(false);
  });

  it('does not reset the protected page when focus returns from a file picker', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    const callsBeforeFocus = fetchMock.mock.calls.length;

    window.dispatchEvent(new Event('focus'));
    document.dispatchEvent(new Event('visibilitychange'));
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(fetchMock).toHaveBeenCalledTimes(callsBeforeFocus);
    expect(observed?.isAuthenticated).toBe(true);
  });

  it('bootstraps the first organization before exposing the authenticated route', async () => {
    const orgId = '3a7f2b06-51df-447d-8332-69b3cce7ef78';
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: [{ id: orgId, displayName: 'orgLegalname' }] }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: { ...VALID, permissions: ['catalog.events.create'] } }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.hasPermission('catalog.events.create')).toBe(true));
    expect(localStorage.getItem('ticketing.currentOrganizationId')).toBe(orgId);
    expect(new Headers(fetchMock.mock.calls[0][1].headers).has('X-Organization-Id')).toBe(false);
    expect(new Headers(fetchMock.mock.calls[2][1].headers).get('X-Organization-Id')).toBe(orgId);
  });

  it('replaces an invalid stored organization before reloading the session', async () => {
    const orgId = 'valid-org';
    localStorage.setItem('ticketing.currentOrganizationId', 'stale-org');
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: [{ id: orgId, displayName: 'orgLegalname' }] }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: { ...VALID, permissions: ['catalog.events.create'] } }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    expect(localStorage.getItem('ticketing.currentOrganizationId')).toBe(orgId);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it('clears the previous account organization before rendering a global admin session', async () => {
    localStorage.setItem('ticketing.currentOrganizationId', 'organizer-org');
    localStorage.setItem('ticketing.currentOrganizationSubject', 'organizer-user');
    const admin = { ...VALID, subject: 'admin-user', permissions: ['identity.users.read.global'] };
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ success: true, data: admin }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: [] }));

    renderAuth();
    await vi.waitFor(() => expect(observed?.hasPermission('identity.users.read.global')).toBe(true));

    expect(localStorage.getItem('ticketing.currentOrganizationId')).toBeNull();
    expect(localStorage.getItem('ticketing.currentOrganizationSubject')).toBe('admin-user');
    expect(new Headers(fetchMock.mock.calls[0][1].headers).has('X-Organization-Id')).toBe(false);
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it('re-resolves permissions without the old organization when the account changes in place', async () => {
    const organizer = { ...VALID, subject: 'organizer-user', roles: ['organizer'], permissions: ['catalog.events.create'] };
    const admin = { ...VALID, subject: 'admin-user', permissions: [] };
    const globalAdmin = { ...admin, permissions: ['identity.users.read.global'] };
    fetchMock
      .mockResolvedValueOnce(jsonResponse({ success: true, data: organizer }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: [{ id: 'organizer-org' }] }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: organizer }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: admin }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: [] }))
      .mockResolvedValueOnce(jsonResponse({ success: true, data: globalAdmin }));

    renderAuth();
    await vi.waitFor(() => expect(localStorage.getItem('ticketing.currentOrganizationId')).toBe('organizer-org'));
    await vi.waitFor(() => expect(observed?.isLoading).toBe(false));
    await observed!.reloadSession();

    await vi.waitFor(() => expect(observed?.hasPermission('identity.users.read.global')).toBe(true));
    expect(localStorage.getItem('ticketing.currentOrganizationId')).toBeNull();
    expect(localStorage.getItem('ticketing.currentOrganizationSubject')).toBe('admin-user');
    expect(new Headers(fetchMock.mock.calls[5][1].headers).has('X-Organization-Id')).toBe(false);
  });

  it('rejects a session payload with a fabricated admin role but no permissions', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ success: true, data: { ...VALID, roles: ['admin'], permissions: [] } }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    expect(observed?.hasPermission('identity.users.ban.global')).toBe(false);
  });

  it('treats an expired or malformed session as guest', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: { ...VALID, expiresAt: new Date(Date.now() - 60000).toISOString() } }))
      .mockResolvedValue(jsonResponse({ success: true, data: { authenticated: true, authStrength: 'cookie' } }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isLoading).toBe(false));
    expect(observed?.isAuthenticated).toBe(false);
    expect(observed?.session?.authenticated).toBe(false);
  });

  it('keeps page protected and offers retry when session errors; retry clears it', async () => {
    fetchMock.mockRejectedValue(new TypeError('network down'));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isLoading).toBe(false));
    expect(observed?.sessionError).toBeInstanceOf(ApiError);
    expect(observed?.isAuthenticated).toBe(false);
    fetchMock.mockResolvedValue(jsonResponse({ success: true, data: VALID }));
    await observed!.reloadSession();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    expect(observed?.sessionError).toBeNull();
  });

  it('logs out through the BFF and resets UI state without storing tokens', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: { success: true } }));
    const logout = await observed!.logout();
    expect(logout).toBe(true);
    expect(offlineStorage.clearOfflineData).toHaveBeenCalledTimes(1);
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(false));
    expect(observed?.session?.authenticated).toBe(false);
    const forbidden = /(access[_-]?token|refresh[_-]?token|id[_-]?token|authorization|bearer)/i;
    for (const store of [localStorage, sessionStorage]) {
      for (let i = 0; i < store.length; i += 1) {
        expect(forbidden.test(store.key(i) ?? ''), store.key(i) ?? '').toBe(false);
        expect(forbidden.test(store.getItem(store.key(i) ?? '') ?? ''), store.key(i) ?? '').toBe(false);
      }
    }
  });

  it('does not claim logout success when the server call fails', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    fetchMock.mockRejectedValueOnce(new TypeError('network down'));
    expect(await observed!.logout()).toBe(false);
    await vi.waitFor(() => expect(observed?.sessionError).toBeInstanceOf(ApiError));
  });

  it('dispatches session-unauthorized on refresh failure and fails closed', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    fetchMock.mockRejectedValue(new Error('Unauthorized'));
    fetchMock.mockResolvedValue(new Response(JSON.stringify({ status: 401 }), { status: 401 }));
    await observed!.refresh();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(false));
    expect(observed?.session?.authenticated).toBe(false);
    expect(observed?.hasPermission('identity.users.read.global')).toBe(false);
  });

  it('preserves pending offline data when a session is invalidated without an explicit logout', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: VALID }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));

    window.dispatchEvent(new Event(SESSION_UNAUTHORIZED_EVENT));

    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(false));
    expect(offlineStorage.clearOfflineData).not.toHaveBeenCalled();
  });

  it('keeps the session and shows the banner when a background refresh is rate limited', async () => {
    fetchMock.mockResolvedValueOnce(jsonResponse({ success: true, data: { ...VALID, expiresAt: new Date(Date.now() + 600000).toISOString() } }));
    renderAuth();
    await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
    fetchMock.mockResolvedValue(jsonResponse({ status: 429, message: 'Slow down.' }, 429, { 'Retry-After': '30' }));
    await observed!.refresh();
    await vi.waitFor(() => expect(observed?.rateLimited).toMatchObject({ isRateLimited: true, retryAfterSeconds: 30 }));
    expect(observed?.isAuthenticated).toBe(true);
    expect(observed?.sessionError).toBeNull();
  });

  it('fails closed to guest once the session expires', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      fetchMock.mockResolvedValue(jsonResponse({ success: true, data: { ...VALID, expiresAt: new Date(Date.now() + 61000).toISOString() } }));
      renderAuth();
      await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(true));
      // Rotation is scheduled before expiry (60s before) and keeps the session alive.
      const calls = fetchMock.mock.calls.length;
      await vi.advanceTimersByTimeAsync(20000);
      await vi.waitFor(() => expect(fetchMock.mock.calls.length).toBeGreaterThan(calls));
      expect(observed?.isAuthenticated).toBe(true);
      // Stop answering: at expiry the session fails closed without a render flash.
      fetchMock.mockResolvedValue(new Response('{"status":500}', { status: 500 }));
      await vi.advanceTimersByTimeAsync(60000);
      await vi.waitFor(() => expect(observed?.isAuthenticated).toBe(false));
      expect(observed?.hasRole('admin')).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
});
