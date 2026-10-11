import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiFetch, apiUrl, SESSION_UNAUTHORIZED_EVENT, statusMessage } from './apiClient.v2';
import { ApiError } from './apiTypes';
import { createApiClient } from './generatedApiClient';
import { mapApi } from './mapApi';

const json = (body: unknown, status = 200, headers = {}) => new Response(JSON.stringify(body), {
  status, headers: { 'Content-Type': 'application/json', ...headers },
});
const fetchMock = vi.fn();
beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReset();
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
});
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

describe('shared API transport', () => {
  it.each([401, 403, 404, 409, 429])('normalizes %i ProblemDetails without swallowing status/code', async status => {
    fetchMock.mockResolvedValue(json({ code: 1000 + status, message: 'Neutral error', correlationId: 'c1' }, status));
    await expect(apiFetch('/api/resource')).rejects.toMatchObject({ status, message: 'Neutral error', problem: { code: 1000 + status, correlationId: 'c1' } });
    expect(statusMessage(status)).not.toBe(statusMessage(500));
  });

  it('notifies expired sessions only on 401, not 403 or a rejected account credential', async () => {
    const expired = vi.fn();
    window.addEventListener(SESSION_UNAUTHORIZED_EVENT, expired);
    for (const [path, status] of [['/api/private', 403], ['/api/v1/account/login', 401], ['/api/private', 401]] as const) {
      fetchMock.mockResolvedValue(new Response(null, { status }));
      await expect(apiFetch(path)).rejects.toBeInstanceOf(ApiError);
    }
    expect(expired).toHaveBeenCalledTimes(1);
    window.removeEventListener(SESSION_UNAUTHORIZED_EVENT, expired);
  });

  it('unwraps envelopes and raw responses; generated clients use the same transport', async () => {
    fetchMock.mockResolvedValueOnce(json({ success: true, data: { authenticated: false } }))
      .mockResolvedValueOnce(json([1, 2]))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    expect(await createApiClient().getSession()).toEqual({ authenticated: false });
    expect(await apiFetch('/api/list')).toEqual([1, 2]);
    expect(await apiFetch('/api/delete', { method: 'DELETE' })).toBeUndefined();
  });

  it('always sends the map revision in If-Match and the JSON copy', async () => {
    fetchMock.mockResolvedValueOnce(json({ success: true, data: { venueId: 'venue-1', sections: [] } }));
    await mapApi.saveVenueMap('venue-1', { sections: [], mapImageUrl: null, removeMapImage: true });
    const init = fetchMock.mock.calls[0][1] as RequestInit;
    expect(new Headers(init.headers).get('If-Match')).toBe('0');
    expect(JSON.parse(String(init.body)).expectedVersion).toBe(0);
  });

  it('rejects failure envelopes and problem+json even on an incorrect 2xx status', async () => {
    fetchMock.mockResolvedValueOnce(json({ success: false, error: { code: 'CONFLICT', message: 'Conflict' } }))
      .mockResolvedValueOnce(json({ status: 202, detail: 'MFA required.' }, 202, { 'Content-Type': 'application/problem+json' }));
    await expect(apiFetch('/api/resource')).rejects.toMatchObject({ problem: { code: 'CONFLICT' } });
    await expect(apiFetch('/api/v1/account/login')).rejects.toMatchObject({ status: 202 });
  });

  it('handles header shapes case-insensitively and leaves multipart Content-Type to browser', async () => {
    fetchMock.mockImplementation(async () => json({ success: true, data: {} }));
    await apiFetch('/api/resource', { method: 'POST', body: '{}', headers: new Headers({ 'content-type': 'application/custom+json' }) });
    let init = fetchMock.mock.calls[0][1] as RequestInit;
    expect(init.credentials).toBe('include');
    expect(new Headers(init.headers).get('Content-Type')).toBe('application/custom+json');
    expect(new Headers(init.headers).get('X-XSRF-TOKEN')).toBe('test-csrf');
    await apiFetch('/api/upload', { method: 'POST', body: new FormData(), headers: [['X-Request', 'one']] });
    init = fetchMock.mock.calls[1][1];
    expect(new Headers(init.headers).has('Content-Type')).toBe(false);
    expect(new Headers(init.headers).get('X-Request')).toBe('one');
  });

  it('bootstraps missing CSRF once for concurrent mutations and never sends a mutation without it', async () => {
    document.cookie = 'XSRF-TOKEN=; max-age=0; path=/';
    fetchMock.mockImplementation(async (url: string) => {
      if (url.endsWith('/health/live')) {
        document.cookie = 'XSRF-TOKEN=fresh; path=/';
        return new Response('Healthy');
      }
      return json({ success: true });
    });
    await Promise.all([apiFetch('/api/one', { method: 'POST' }), apiFetch('/api/two', { method: 'POST' })]);
    expect(fetchMock.mock.calls.filter(([url]) => url.endsWith('/health/live'))).toHaveLength(1);
    document.cookie = 'XSRF-TOKEN=; max-age=0; path=/';
    fetchMock.mockReset().mockResolvedValue(new Response('Healthy'));
    await expect(apiFetch('/api/one', { method: 'POST' })).rejects.toMatchObject({ status: 400 });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('supports Retry-After seconds/date and ignores invalid headers', async () => {
    for (const value of ['60', new Date(Date.now() + 60000).toUTCString(), 'invalid']) {
      fetchMock.mockResolvedValue(json({}, 429, { 'Retry-After': value }));
      try { await apiFetch('/api/resource'); expect.unreachable(); }
      catch (error) {
        const delay = (error as ApiError).retryAfterSeconds;
        if (value === 'invalid') expect(delay).toBeUndefined();
        else { expect(delay).toBeGreaterThanOrEqual(59); expect(delay).toBeLessThanOrEqual(60); }
      }
    }
  });

  it('never surfaces HTML, raw network exceptions, or logs request secrets', async () => {
    const log = vi.spyOn(console, 'error');
    fetchMock.mockResolvedValueOnce(new Response('<html>private-token</html>', { status: 502 }))
      .mockRejectedValueOnce(new TypeError('secret-url'));
    await expect(apiFetch('/api/resource')).rejects.toMatchObject({ message: statusMessage(502) });
    await expect(apiFetch('/api/resource')).rejects.toMatchObject({ status: 0, message: statusMessage(0) });
    expect(log).not.toHaveBeenCalled();
  });

  it('preserves AbortError and refuses non-local request paths', async () => {
    const controller = new AbortController(); controller.abort();
    await expect(apiFetch('/api/resource', { signal: controller.signal })).rejects.toMatchObject({ name: 'AbortError' });
    expect(fetchMock).not.toHaveBeenCalled();
    expect(() => apiUrl('https://other.example')).toThrow(ApiError);
    expect(() => apiUrl('//other.example')).toThrow(ApiError);
  });

  it.each(['', '/api', 'https://api.example/', 'https://api.example/api/'])('normalizes VITE_API_BASE_URL=%s', async base => {
    vi.stubEnv('VITE_API_BASE_URL', base);
    vi.resetModules();
    const client = await import('./apiClient.v2');
    const origin = base.startsWith('https') ? 'https://api.example' : '';
    expect(client.apiUrl('/api/v1/session')).toBe(`${origin}/api/v1/session`);
    expect(client.apiUrl('/auth/login')).toBe(`${origin}/auth/login`);
  });
});
