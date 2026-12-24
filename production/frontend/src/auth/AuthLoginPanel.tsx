import { useState } from 'react';
import type { FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { ApiError } from '../shared/apiTypes';
import {
  accountLogin,
  isMfaChallenge,
  POST_LOGIN_PATH,
  safeLocalPath,
  startSsoLogin,
  verifyLoginMfa,
  getAccountErrorMessage,
} from './accountApi';
import { AuthAlert, AuthField, AuthSubmitButton, AuthLinkButton, useCountdown } from './AuthForm';

type LoginPhase = 'credentials' | 'mfa';

interface CredentialFieldErrors {
  email?: string;
  password?: string;
}

export interface AuthLoginPanelProps {
  /** Safe local SPA path to return to after the OIDC session dance. */
  redirect?: string;
  onSwitchToRegister: () => void;
}

/**
 * Custom credentials login (MIG-011). Submits the JSON account login, then on
 * success hands the user to the BFF OIDC flow (account/login already set the
 * auth-server cookie, so /connect/authorize passes without a login page).
 * When the account has TOTP enabled the server answers 202 with an opaque
 * challenge: this panel collects the one-time/recovery code next.
 */
export function AuthLoginPanel({ redirect, onSwitchToRegister }: AuthLoginPanelProps) {
  const [phase, setPhase] = useState<LoginPhase>('credentials');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [otp, setOtp] = useState('');
  const [challengeId, setChallengeId] = useState<string | null>(null);
  const [fieldErrors, setFieldErrors] = useState<CredentialFieldErrors>({});
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  // Without a requested page, return via the role-aware landing route.
  const target = redirect ? safeLocalPath(redirect) : POST_LOGIN_PATH;

  const handleCredentials = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown) return;

    const errors = validateCredentials(email, password);
    setFieldErrors(errors);
    setError(null);
    setNotice(null);
    if (errors.email || errors.password) {
      focusFirstInvalid(errors);
      return;
    }

    setBusy(true);
    try {
      const result = await accountLogin({ email: email.trim(), password, continueUrl: target });
      if (isMfaChallenge(result)) {
        setChallengeId(result.challengeId);
        setOtp('');
        setPhase('mfa');
        setNotice('Tài khoản của bạn yêu cầu xác thực hai bước.');
      } else {
        startSsoLogin(target);
      }
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
      }
      setError(getAccountErrorMessage(err, 'Đăng nhập không thành công.'));
    } finally {
      setBusy(false);
    }
  };

  const handleMfa = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown || !challengeId) return;

    if (!otp.trim()) {
      setError('Vui lòng nhập mã xác thực hoặc mã khôi phục.');
      document.getElementById('login-mfa-code')?.focus();
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await verifyLoginMfa({ challengeId, code: otp.trim() });
      startSsoLogin(target);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
        setError(getAccountErrorMessage(err));
        return;
      }
      // The MFA challenge is single-use server-side: a wrong code consumes it,
      // so the only safe recovery is to start the login again.
      setPhase('credentials');
      setChallengeId(null);
      setOtp('');
      setError('Mã xác thực không hợp lệ. Vui lòng đăng nhập lại để nhận mã mới.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="auth-login-panel" aria-labelledby="auth-login-title">
      <div className="auth-card-header">
        <div>
          <span className="auth-card-kicker">Tài khoản</span>
          <h2 id="auth-login-title">Đăng nhập</h2>
        </div>
      </div>

      {coolingDown ? (
        <AuthAlert tone="warning">
          Đã gửi quá nhiều yêu cầu. Thử lại sau {secondsLeft} giây.
        </AuthAlert>
      ) : null}
      {notice ? <AuthAlert tone="info">{notice}</AuthAlert> : null}
      {error ? <AuthAlert tone="error">{error}</AuthAlert> : null}

      {phase === 'credentials' ? (
        <form onSubmit={handleCredentials} noValidate>
          <div className="auth-fields">
            <AuthField
              id="login-email"
              label="Email"
              type="email"
              autoComplete="email"
              inputMode="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              error={fieldErrors.email}
              disabled={busy}
              required
            />
            <AuthField
              id="login-password"
              label="Mật khẩu"
              type="password"
              autoComplete="current-password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              error={fieldErrors.password}
              disabled={busy}
              required
            />
          </div>
          <AuthSubmitButton busy={busy} disabled={coolingDown}>
            Đăng nhập
          </AuthSubmitButton>
        </form>
      ) : (
        <form onSubmit={handleMfa} noValidate>
          <div className="auth-fields">
            <AuthField
              id="login-mfa-code"
              label="Mã xác thực hoặc mã khôi phục"
              hint="Nhập 6 chữ số từ ứng dụng xác thực hoặc một mã khôi phục dự phòng."
              autoComplete="one-time-code"
              inputMode="text"
              value={otp}
              onChange={(e) => setOtp(e.target.value)}
              disabled={busy}
              required
            />
          </div>
          <AuthSubmitButton busy={busy} disabled={coolingDown}>
            Xác thực
          </AuthSubmitButton>
          <AuthLinkButton
            className="auth-inline-action"
            onClick={() => {
              setPhase('credentials');
              setChallengeId(null);
              setError(null);
              setNotice(null);
            }}
          >
            ← Quay lại nhập email và mật khẩu
          </AuthLinkButton>
        </form>
      )}

      <div className="auth-options">
        <Link className="auth-link" to="/auth/forgot-password">
          Quên mật khẩu?
        </Link>
        <button type="button" className="auth-link-button" onClick={onSwitchToRegister}>
          Chưa có tài khoản? Đăng ký
        </button>
      </div>
    </section>
  );
}

function validateCredentials(email: string, password: string): CredentialFieldErrors {
  const errors: CredentialFieldErrors = {};
  if (!email.trim()) {
    errors.email = 'Vui lòng nhập email.';
  } else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email.trim())) {
    errors.email = 'Email không hợp lệ.';
  }
  if (!password) {
    errors.password = 'Vui lòng nhập mật khẩu.';
  }
  return errors;
}

function focusFirstInvalid(errors: CredentialFieldErrors): void {
  const first = errors.email ? 'login-email' : errors.password ? 'login-password' : null;
  if (first) document.getElementById(first)?.focus();
}
