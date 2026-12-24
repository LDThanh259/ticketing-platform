import { ApiError } from '../shared/apiTypes';
import { apiFetch, apiBaseUrl } from '../shared/apiClient.v2';

/**
 * Typed client for the account/session endpoints of the Identity module.
 *
 * All mutating calls go through `apiFetch`, which sends the browser cookies
 * (credentials: 'include') plus the X-XSRF-TOKEN double-submit header, and
 * NEVER persists access/refresh/id tokens anywhere (the BFF keeps them
 * server-side). Responses are unwrapped from the ApiResponse envelope
 * (`data`), errors surface as `ApiError` with problem+json details.
 */

export const ACCOUNT_TERMS_VERSION = 'terms-2026-09';

// ---------------------------------------------------------------------------
// Request/response contracts (mirror AccountService DTOs, camelCase JSON)
// ---------------------------------------------------------------------------

export interface RegisterAccountInput {
  email: string;
  password: string;
  displayName?: string;
  termsVersion: string;
}

export interface LoginAccountInput {
  email: string;
  password: string;
  /** Relative SPA path the user wants to reach after login (e.g. "/admin"). */
  continueUrl: string;
}

export interface LoginAccepted {
  mfaRequired?: false;
  continueUrl?: string;
}

/** POST /account/login → 202 when the account has TOTP enabled. */
export interface MfaLoginChallenge {
  mfaRequired: true;
  challengeId: string;
  continueUrl?: string;
}

export type LoginResult = LoginAccepted | MfaLoginChallenge;

export interface MfaSetupResult {
  sharedKey: string;
  authenticatorUri: string;
}

export interface RecoveryCodesResult {
  recoveryCodes: string[];
}

export interface AccountProfile {
  displayName: string | null;
  email: string | null;
  rowVersion: number;
}

export interface MfaStatus {
  enabled: boolean;
}

// ---------------------------------------------------------------------------
// Small helpers
// ---------------------------------------------------------------------------

function hasInvalidLocalPathChars(value: string): boolean {
  for (const char of value) {
    if (char === '\\' || char.charCodeAt(0) <= 0x20) return true;
  }
  return false;
}

/** Only ever allows a local SPA path — guards the ?redirect= parameter. */
export function safeLocalPath(raw: string | null | undefined): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || hasInvalidLocalPathChars(raw)) return '/';
  try {
    const decoded = decodeURIComponent(raw);
    if (decoded.startsWith('//') || hasInvalidLocalPathChars(decoded)) return '/';
    const url = new URL(raw, window.location.origin);
    // Do not bounce back into login or BFF endpoints after authentication.
    if (url.origin !== window.location.origin || /^\/auth(?:\/|$)/.test(url.pathname)) return '/';
    return `${url.pathname}${url.search}${url.hash}`;
  } catch { return '/'; }
}

/**
 * SPA route the OIDC dance returns to when the user did not ask for a page.
 * Roles are only known once the session loads there, so it picks the landing
 * page (admins → /admin). Not under /auth: safeLocalPath rejects those.
 */
export const POST_LOGIN_PATH = '/post-login';

/** Absolute URL of the SPA origin the user should land on after the OIDC dance. */
export function ssoReturnUrl(redirectPath: string | null | undefined): string {
  const target = safeLocalPath(redirectPath);
  return `${window.location.origin}${target}`;
}

/** BFF OIDC kick-off URL: /auth/login sets the PKCE state and redirects. */
export function ssoLoginUrl(redirectPath: string | null | undefined): string {
  const returnUrl = encodeURIComponent(ssoReturnUrl(redirectPath));
  return `${apiBaseUrl}/auth/login?returnUrl=${returnUrl}`;
}

/**
 * Kick off the BFF OIDC dance after the JSON login set the auth-server cookie:
 * /auth/login → /connect/authorize → /auth/callback (sets ticketing_session)
 * → back to `redirectPath`. Full-page navigation is required (HTTP redirects
 * + cookies); the browser is same-site with the API in dev and same-origin
 * behind the nginx proxy in production.
 */
export function startSsoLogin(redirectPath: string | null | undefined): void {
  window.location.assign(ssoLoginUrl(redirectPath));
}

/**
 * Readable account error message without leaking sensitive detail.
 * Server messages on account endpoints are neutral by contract (MIG-005/006),
 * so problem.message/detail are safe to show; anything unexpected falls back
 * to a status-based generic text.
 */
export function getAccountErrorMessage(error: unknown, fallback?: string): string {
  if (error instanceof ApiError) {
    const text = error.problem?.message ?? error.problem?.detail;
    if (text) return text;
    const generic =
      error.status === 429
        ? 'Đã gửi quá nhiều yêu cầu. Vui lòng thử lại sau ít phút.'
        : error.status === 403
          ? 'Bạn không có quyền thực hiện thao tác này.'
          : error.status === 401
            ? 'Email hoặc mật khẩu không đúng.'
            : `Yêu cầu không thành công (${error.status}).`;
    return generic;
  }
  return fallback ?? 'Yêu cầu không thành công. Vui lòng thử lại.';
}

/**
 * True when the problem is the account MFA gate: authenticated session
 * without strong evidence hitting an endpoint that requires it returns
 * 403 + code 1003 (+ detail "MFA verification required." for the account
 * MFA management endpoints).
 */
export function isMfaVerificationRequired(error: unknown): boolean {
  if (!(error instanceof ApiError) || error.status !== 403) return false;
  const code = Number(error.problem?.code);
  if (code !== 1003) return false;
  const detail = error.problem?.detail ?? '';
  return detail.includes('MFA') || detail.length === 0;
}

export function isMfaChallenge(result: LoginResult): result is MfaLoginChallenge {
  return (result as MfaLoginChallenge).mfaRequired === true;
}

// Pending privileged action that must be retried after the user completes
// step-up (re-login with MFA). Only a small action name is stored — never a
// credential/token — so sessionStorage is safe here.
export const PENDING_MFA_ACTION_KEY = 'ticketing.pendingMfaAction';

export function setPendingMfaAction(action: 'mfa-disable' | 'mfa-regenerate'): void {
  try {
    sessionStorage.setItem(PENDING_MFA_ACTION_KEY, action);
  } catch {
    // storage unavailable — step-up simply returns the user to the page
  }
}

export function consumePendingMfaAction(): 'mfa-disable' | 'mfa-regenerate' | null {
  try {
    const value = sessionStorage.getItem(PENDING_MFA_ACTION_KEY);
    if (value === 'mfa-disable' || value === 'mfa-regenerate') {
      sessionStorage.removeItem(PENDING_MFA_ACTION_KEY);
      return value;
    }
  } catch {
    // ignore
  }
  return null;
}

// ---------------------------------------------------------------------------
// Account API
// ---------------------------------------------------------------------------

export function getAccountProfile(signal?: AbortSignal): Promise<AccountProfile> {
  return apiFetch<AccountProfile>('/api/v1/account/profile', { signal });
}

export function updateAccountProfile(input: Pick<AccountProfile, 'displayName' | 'rowVersion'>): Promise<AccountProfile> {
  return apiFetch<AccountProfile>('/api/v1/account/profile', {
    method: 'PUT',
    body: JSON.stringify({ displayName: input.displayName, expectedRowVersion: input.rowVersion }),
  }).then((profile) => {
    window.dispatchEvent(new CustomEvent('ticketing:account-profile-updated', { detail: profile }));
    return profile;
  });
}

export function registerAccount(input: RegisterAccountInput): Promise<void> {
  return apiFetch('/api/v1/account/register', { method: 'POST', body: JSON.stringify(input) });
}

export function confirmEmail(input: { userId: string; token: string }): Promise<void> {
  return apiFetch('/api/v1/account/confirm-email', { method: 'POST', body: JSON.stringify(input) });
}

export function resendConfirmation(email: string): Promise<void> {
  return apiFetch('/api/v1/account/resend-confirmation', {
    method: 'POST',
    body: JSON.stringify({ email }),
  });
}

export function forgotPassword(email: string): Promise<void> {
  return apiFetch('/api/v1/account/forgot-password', {
    method: 'POST',
    body: JSON.stringify({ email }),
  });
}

export function resetPassword(input: {
  userId: string;
  token: string;
  newPassword: string;
}): Promise<void> {
  return apiFetch('/api/v1/account/reset-password', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export function changePassword(input: {
  userId: string;
  currentPassword: string;
  newPassword: string;
}): Promise<void> {
  return apiFetch('/api/v1/account/change-password', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export function getMfaStatus(signal?: AbortSignal): Promise<MfaStatus> {
  return apiFetch<MfaStatus>('/api/v1/account/mfa/status', { signal });
}

export function accountLogin(input: LoginAccountInput): Promise<LoginResult> {
  return apiFetch<LoginResult>('/api/v1/account/login', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export function verifyLoginMfa(input: {
  challengeId: string;
  code: string;
}): Promise<LoginAccepted> {
  return apiFetch<LoginAccepted>('/api/v1/account/login/mfa', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export function mfaSetup(): Promise<MfaSetupResult> {
  return apiFetch<MfaSetupResult>('/api/v1/account/mfa/setup', { method: 'POST' });
}

export function mfaConfirm(code: string): Promise<RecoveryCodesResult> {
  return apiFetch<RecoveryCodesResult>('/api/v1/account/mfa/confirm', {
    method: 'POST',
    body: JSON.stringify({ code }),
  });
}

export function mfaDisable(): Promise<void> {
  return apiFetch('/api/v1/account/mfa/disable', { method: 'POST' });
}

export function regenerateRecoveryCodes(): Promise<RecoveryCodesResult> {
  return apiFetch<RecoveryCodesResult>('/api/v1/account/mfa/recovery-codes/regenerate', {
    method: 'POST',
  });
}
