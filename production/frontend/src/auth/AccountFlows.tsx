import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '../shared/apiTypes';
import {
  confirmEmail,
  forgotPassword,
  resendConfirmation,
  resetPassword,
  getAccountErrorMessage,
} from './accountApi';
import {
  AuthAlert,
  AuthField,
  AuthFlowFrame,
  AuthLinkButton,
  AuthSubmitButton,
  useCountdown,
  isValidEmail,
  validatePasswordStrength,
} from './AuthForm';

/**
 * Standalone account email-flow pages (MIG-011). Backend confirmation/reset
 * links are expected to point to these SPA routes carrying the opaque token +
 * user id in the query string:
 *   /auth/confirm-email?userId=…&token=…
 *   /auth/reset-password?userId=…&token=…
 * The pages only submit the token to the API — they never log or render it.
 */

// ---------------------------------------------------------------------------
// Confirm email
// ---------------------------------------------------------------------------

type ConfirmStatus = 'verifying' | 'success' | 'invalid' | 'failed';

export function ConfirmEmailPage() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const userId = searchParams.get('userId');
  const token = searchParams.get('token');
  const [status, setStatus] = useState<ConfirmStatus>('verifying');

  useEffect(() => {
    if (!userId || !token) {
      setStatus('invalid');
      return;
    }
    let cancelled = false;
    confirmEmail({ userId, token })
      .then(() => {
        if (!cancelled) setStatus('success');
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        if (err instanceof ApiError && err.status === 400) setStatus('invalid');
        else setStatus('failed');
      });
    return () => {
      cancelled = true;
    };
  }, [userId, token]);

  return (
    <AuthFlowFrame kicker="Tài khoản" title="Xác nhận email">
      {status === 'verifying' ? (
        <p className="auth-progress" role="status">
          <span className="auth-spinner" aria-hidden="true" />
          Đang xác nhận email của bạn...
        </p>
      ) : null}

      {status === 'success' ? (
        <>
          <AuthAlert tone="success">
            Email của bạn đã được xác nhận. Bạn có thể đăng nhập ngay bây giờ.
          </AuthAlert>
          <Link className="auth-primary auth-primary--link" to="/auth">
            Đi tới đăng nhập
          </Link>
        </>
      ) : null}

      {status === 'invalid' ? (
        <>
          <AuthAlert tone="error">Liên kết xác nhận không hợp lệ hoặc đã hết hạn.</AuthAlert>
          <AuthLinkButton onClick={() => navigate('/auth/resend-confirmation')}>
            Gửi lại email xác nhận
          </AuthLinkButton>
        </>
      ) : null}

      {status === 'failed' ? (
        <>
          <AuthAlert tone="error">
            Không thể xác nhận email lúc này. Vui lòng thử lại sau.
          </AuthAlert>
          <AuthLinkButton onClick={() => navigate('/auth/resend-confirmation')}>
            Gửi lại email xác nhận
          </AuthLinkButton>
        </>
      ) : null}
    </AuthFlowFrame>
  );
}

// ---------------------------------------------------------------------------
// Resend confirmation
// ---------------------------------------------------------------------------

export function ResendConfirmationPage() {
  const [searchParams] = useSearchParams();
  const [email, setEmail] = useState(searchParams.get('email') ?? '');
  const [error, setError] = useState<string | null>(null);
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown || sent) return;
    if (!isValidEmail(email)) {
      setError('Vui lòng nhập email hợp lệ.');
      document.getElementById('resend-email')?.focus();
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await resendConfirmation(email.trim());
      setSent(true);
      startCooldown(60);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
      }
      setError(getAccountErrorMessage(err, 'Không thể gửi lại email xác nhận.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthFlowFrame kicker="Tài khoản" title="Gửi lại email xác nhận">
      <p className="auth-flow-note">
        Nhập email đã đăng ký để nhận lại đường dẫn xác nhận tài khoản.
      </p>
      {coolingDown ? (
        <AuthAlert tone="warning">Vui lòng chờ {secondsLeft} giây trước khi gửi lại.</AuthAlert>
      ) : null}
      {sent ? (
        <AuthAlert tone="success">
          Nếu email hợp lệ, chúng tôi đã gửi lại đường dẫn xác nhận.
        </AuthAlert>
      ) : null}
      {error ? <AuthAlert tone="error">{error}</AuthAlert> : null}
      {!sent ? (
        <form onSubmit={handleSubmit} noValidate>
          <div className="auth-fields">
            <AuthField
              id="resend-email"
              label="Email"
              type="email"
              autoComplete="email"
              inputMode="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              disabled={busy}
              required
            />
          </div>
          <AuthSubmitButton busy={busy} disabled={coolingDown}>
            Gửi lại
          </AuthSubmitButton>
        </form>
      ) : null}
      <Link className="auth-link auth-flow-back" to="/auth">
        ← Quay lại đăng nhập
      </Link>
    </AuthFlowFrame>
  );
}

// ---------------------------------------------------------------------------
// Forgot password
// ---------------------------------------------------------------------------

export function ForgotPasswordPage() {
  const [searchParams] = useSearchParams();
  const [email, setEmail] = useState(searchParams.get('email') ?? '');
  const [error, setError] = useState<string | null>(null);
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown || sent) return;
    if (!isValidEmail(email)) {
      setError('Vui lòng nhập email hợp lệ.');
      document.getElementById('forgot-email')?.focus();
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await forgotPassword(email.trim());
      setSent(true);
      startCooldown(60);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
      }
      setError(getAccountErrorMessage(err, 'Không thể gửi hướng dẫn đặt lại mật khẩu.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthFlowFrame kicker="Tài khoản" title="Quên mật khẩu">
      <p className="auth-flow-note">
        Nhập email đã đăng ký, chúng tôi sẽ gửi đường dẫn đặt lại mật khẩu nếu tài khoản tồn tại.
      </p>
      {coolingDown ? (
        <AuthAlert tone="warning">Vui lòng chờ {secondsLeft} giây trước khi gửi lại.</AuthAlert>
      ) : null}
      {sent ? (
        <AuthAlert tone="success">
          Nếu email hợp lệ, chúng tôi đã gửi hướng dẫn đặt lại mật khẩu đến hộp thư của bạn.
        </AuthAlert>
      ) : null}
      {error ? <AuthAlert tone="error">{error}</AuthAlert> : null}
      {!sent ? (
        <form onSubmit={handleSubmit} noValidate>
          <div className="auth-fields">
            <AuthField
              id="forgot-email"
              label="Email"
              type="email"
              autoComplete="email"
              inputMode="email"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              disabled={busy}
              required
            />
          </div>
          <AuthSubmitButton busy={busy} disabled={coolingDown}>
            Gửi hướng dẫn
          </AuthSubmitButton>
        </form>
      ) : null}
      <Link className="auth-link auth-flow-back" to="/auth">
        ← Quay lại đăng nhập
      </Link>
    </AuthFlowFrame>
  );
}

// ---------------------------------------------------------------------------
// Reset password
// ---------------------------------------------------------------------------

type ResetStatus = 'form' | 'success';

export function ResetPasswordPage() {
  const [searchParams] = useSearchParams();
  const userId = searchParams.get('userId');
  const token = searchParams.get('token');
  const navigate = useNavigate();
  const [newPassword, setNewPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [status, setStatus] = useState<ResetStatus>('form');
  const [errors, setErrors] = useState<{ password?: string; confirm?: string }>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  if (!userId || !token) {
    return (
      <AuthFlowFrame kicker="Tài khoản" title="Đặt lại mật khẩu">
        <AuthAlert tone="error">Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.</AuthAlert>
        <AuthLinkButton onClick={() => navigate('/auth/forgot-password')}>
          Gửi lại hướng dẫn đặt lại mật khẩu
        </AuthLinkButton>
      </AuthFlowFrame>
    );
  }

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown || status === 'success') return;

    const nextErrors: { password?: string; confirm?: string } = {};
    const strength = validatePasswordStrength(newPassword);
    if (strength) nextErrors.password = strength;
    if (!confirm) nextErrors.confirm = 'Vui lòng nhập lại mật khẩu.';
    else if (newPassword !== confirm) nextErrors.confirm = 'Mật khẩu nhập lại không khớp.';
    setErrors(nextErrors);
    setServerError(null);
    if (Object.keys(nextErrors).length > 0) {
      document.getElementById(nextErrors.password ? 'reset-password' : 'reset-confirm')?.focus();
      return;
    }

    setBusy(true);
    try {
      await resetPassword({ userId, token, newPassword });
      setStatus('success');
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
      }
      if (err instanceof ApiError && err.status === 400 && Number(err.problem?.code) === 2010) {
        setServerError(
          'Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. Vui lòng gửi lại hướng dẫn.'
        );
      } else {
        setServerError(getAccountErrorMessage(err, 'Không thể đặt lại mật khẩu.'));
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthFlowFrame kicker="Tài khoản" title="Đặt lại mật khẩu">
      {status === 'success' ? (
        <>
          <AuthAlert tone="success">
            Mật khẩu đã được đặt lại. Bạn có thể đăng nhập bằng mật khẩu mới.
          </AuthAlert>
          <Link className="auth-primary auth-primary--link" to="/auth">
            Đi tới đăng nhập
          </Link>
        </>
      ) : (
        <>
          <p className="auth-flow-note">Nhập mật khẩu mới cho tài khoản của bạn.</p>
          {coolingDown ? (
            <AuthAlert tone="warning">Vui lòng chờ {secondsLeft} giây trước khi thử lại.</AuthAlert>
          ) : null}
          {serverError ? <AuthAlert tone="error">{serverError}</AuthAlert> : null}
          <form onSubmit={handleSubmit} noValidate>
            <div className="auth-fields">
              <AuthField
                id="reset-password"
                label="Mật khẩu mới"
                type="password"
                autoComplete="new-password"
                value={newPassword}
                onChange={(e) => setNewPassword(e.target.value)}
                error={errors.password}
                hint="Tối thiểu 8 ký tự, gồm chữ số và ký tự đặc biệt."
                disabled={busy}
                required
              />
              <AuthField
                id="reset-confirm"
                label="Nhập lại mật khẩu mới"
                type="password"
                autoComplete="new-password"
                value={confirm}
                onChange={(e) => setConfirm(e.target.value)}
                error={errors.confirm}
                disabled={busy}
                required
              />
            </div>
            <AuthSubmitButton busy={busy} disabled={coolingDown}>
              Đặt lại mật khẩu
            </AuthSubmitButton>
          </form>
          <Link className="auth-link auth-flow-back" to="/auth">
            ← Quay lại đăng nhập
          </Link>
        </>
      )}
    </AuthFlowFrame>
  );
}
