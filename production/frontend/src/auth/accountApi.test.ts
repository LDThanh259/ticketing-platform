import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../shared/apiTypes';
import {
  accountLogin,
  confirmEmail,
  getAccountErrorMessage,
  isMfaChallenge,
  registerAccount,
  safeLocalPath,
  ssoLoginUrl,
  ssoReturnUrl,
} from './accountApi';

/**
 * Account API client contract tests (MIG-011).
 * Proves the client: (1) sends cookies + the XSRF double-submit header,
 * (2) unwraps the ApiResponse envelope, (3) surfaces problem+json as ApiError
 * with numeric codes and Retry-After for 429, and (4) never writes access or
 * refresh tokens into Web Storage.
 */

function jsonResponse(
  body: unknown,
  status: number,
  headers: Record<string, string> = {}
): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': 'application/json', ...headers },
  });
}

const OK = { success: true, data: {}, message: 'ok', timestamp: 'x' };

describe('accountApi', () => {
  const fetchMock = vi.fn();
  let csrfCookie = '';

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal('fetch', fetchMock);
    csrfCookie = 'tok-' + Math.random().toString(36).slice(2);
    document.cookie = `XSRF-TOKEN=${csrfCookie}; path=/`;
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('login POST is sent with credentials, CSRF double-submit header and JSON body', async () => {
    fetchMock.mockResolvedValue(jsonResponse({ ...OK, data: { continueUrl: '/admin' } }, 200));

    await accountLogin({ email: 'user@example.com', password: 's3cret', continueUrl: '/admin' });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit & { credentials?: string }];
    expect(url).toContain('/api/v1/account/login');
    expect(init.method).toBe('POST');
    expect(init.credentials).toBe('include');
    const headers = new Headers(init.headers);
    expect(headers.get('Content-Type')).toContain('application/json');
    expect(headers.get('X-XSRF-TOKEN')).toBe(csrfCookie);
    expect(headers.get('X-Correlation-ID')).toBeTruthy();
    const body = JSON.parse(init.body as string);
    expect(body).toEqual({ email: 'user@example.com', password: 's3cret', continueUrl: '/admin' });
  });

  it('returns the unwrapped data and recognises the MFA login challenge (202)', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        { ...OK, data: { mfaRequired: true, challengeId: 'challenge-1', continueUrl: '/admin' } },
        202
      )
    );

    const result = await accountLogin({
      email: 'user@example.com',
      password: 's3cret',
      continueUrl: '/admin',
    });

    expect(isMfaChallenge(result)).toBe(true);
    if (isMfaChallenge(result)) {
      expect(result.challengeId).toBe('challenge-1');
    }
  });

  it('throws ApiError with the numeric business code for problem+json failures', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          type: 'https://httpstatuses.com/401',
          title: 'Unauthorized',
          status: 401,
          code: 2011,
          message: 'Login failed.',
          correlationId: 'c1',
        },
        401
      )
    );

    try {
      await accountLogin({ email: 'user@example.com', password: 'wrong', continueUrl: '/admin' });
      expect.unreachable('expected accountLogin to reject');
    } catch (err) {
      expect(err).toBeInstanceOf(ApiError);
      const apiError = err as ApiError;
      expect(apiError.status).toBe(401);
      expect(apiError.problem?.code).toBe(2011);
      expect(getAccountErrorMessage(apiError)).toBe('Login failed.');
    }
  });

  it('maps 429 rate-limit responses to Retry-After seconds', async () => {
    fetchMock.mockResolvedValue(
      jsonResponse(
        {
          type: 'https://httpstatuses.com/429',
          title: 'Too Many Requests',
          status: 429,
          code: 1429,
          message: 'Slow down.',
          correlationId: 'c1',
        },
        429,
        { 'Retry-After': '60' }
      )
    );

    try {
      await accountLogin({ email: 'user@example.com', password: 's3cret', continueUrl: '/admin' });
      expect.unreachable('expected accountLogin to reject');
    } catch (err) {
      const apiError = err as ApiError;
      expect(apiError.status).toBe(429);
      expect(apiError.retryAfterSeconds).toBe(60);
      expect(getAccountErrorMessage(apiError)).not.toBe('');
    }
  });

  it('guards the redirect parameter against absolute / protocol-relative URLs', () => {
    expect(safeLocalPath('/admin')).toBe('/admin');
    expect(safeLocalPath('/map?x=1')).toBe('/map?x=1');
    for (const value of [null, 'https://other.example/path', '//other.example/path', '/\\other.example', '/%2fother.example', '/auth', '/auth/login', '/bad%']) {
      expect(safeLocalPath(value)).toBe('/');
    }
    expect(safeLocalPath('/catalog?q=music#results')).toBe('/catalog?q=music#results');
  });

  it('builds the BFF SSO URL from the SPA origin and the relative target', () => {
    const origin = 'http://localhost:3000';
    expect(ssoReturnUrl('/admin')).toBe(`${origin}/admin`);
    const url = new URL(ssoLoginUrl('/admin'), 'http://localhost:5000');
    expect(url.pathname).toBe('/auth/login');
    expect(url.searchParams.get('returnUrl')).toBe(`${origin}/admin`);
  });

  it('never writes access/refresh/id tokens into Web Storage after account calls', async () => {
    fetchMock.mockImplementation(async (_url: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        return jsonResponse({ ...OK, data: { continueUrl: '/admin' } }, 200);
      }
      return jsonResponse({ ...OK, data: {} }, 200);
    });

    await accountLogin({ email: 'a@example.com', password: 's3cret', continueUrl: '/admin' });
    await registerAccount({
      email: 'a@example.com',
      password: 'S3cret!x',
      termsVersion: 'terms-2026-09',
    });
    await confirmEmail({ userId: '11111111-1111-1111-1111-111111111111', token: 'tok' });

    const forbidden = /(access[_-]?token|refresh[_-]?token|id[_-]?token|authorization|bearer)/i;
    const check = (store: Storage, label: string) => {
      for (let i = 0; i < store.length; i += 1) {
        const key = store.key(i) as string;
        const value = store.getItem(key) ?? '';
        expect(forbidden.test(key), `${label} key ${key} must not look like a token`).toBe(false);
        expect(forbidden.test(value), `${label} value for ${key} must not look like a token`).toBe(
          false
        );
      }
    };
    check(localStorage, 'localStorage');
    check(sessionStorage, 'sessionStorage');
  });
});
