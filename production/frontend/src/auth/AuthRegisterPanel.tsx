import { useState } from 'react';
import type { FormEvent } from 'react';
import { ApiError } from '../shared/apiTypes';
import { ACCOUNT_TERMS_VERSION, getAccountErrorMessage, registerAccount } from './accountApi';
import {
  AuthAlert,
  AuthField,
  AuthLinkButton,
  AuthSubmitButton,
  useCountdown,
  isValidEmail,
  validatePasswordStrength,
} from './AuthForm';
import { AuthSessionStatus } from './AuthSessionStatus';

export interface AuthRegisterPanelProps {
  onSwitchToLogin: () => void;
  /** Pre-fill for convenience after a failed/expired confirmation link. */
  initialEmail?: string;
}

interface RegisterFieldErrors {
  email?: string;
  displayName?: string;
  password?: string;
  confirm?: string;
  terms?: string;
}

/**
 * Custom registration (MIG-011). Registers are accepted neutrally (202) so the
 * response never reveals whether an email already exists; the UI then asks the
 * user to check their inbox for the confirmation link.
 */
export function AuthRegisterPanel({ onSwitchToLogin, initialEmail }: AuthRegisterPanelProps) {
  const [email, setEmail] = useState(initialEmail ?? '');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [acceptedTerms, setAcceptedTerms] = useState(false);
  const [fieldErrors, setFieldErrors] = useState<RegisterFieldErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || coolingDown || sent) return;

    const errors = validateFields(email, displayName, password, confirm, acceptedTerms);
    setFieldErrors(errors);
    setServerError(null);
    if (Object.keys(errors).length > 0) {
      focusFirstError(errors);
      return;
    }

    setBusy(true);
    try {
      await registerAccount({
        email: email.trim(),
        password,
        displayName: displayName.trim() || undefined,
        termsVersion: ACCOUNT_TERMS_VERSION,
      });
      setSent(true);
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        startCooldown(err.retryAfterSeconds ?? 60);
      }
      setServerError(getAccountErrorMessage(err, 'Không thể đăng ký tài khoản.'));
    } finally {
      setBusy(false);
    }
  };

  if (sent) {
    return (
      <section className="auth-login-panel" aria-labelledby="auth-register-title">
        <div className="auth-card-header">
          <div>
            <span className="auth-card-kicker">Tài khoản</span>
            <h2 id="auth-register-title">Kiểm tra email của bạn</h2>
          </div>
          <AuthSessionStatus status="guest" />
        </div>
        <AuthAlert tone="success">
          Nếu email hợp lệ, chúng tôi đã gửi một đường dẫn xác nhận đến{' '}
          <strong>{email.trim()}</strong>. Hãy mở email và bấm vào đường dẫn để kích hoạt tài khoản.
        </AuthAlert>
        <AuthLinkButton onClick={onSwitchToLogin}>← Quay lại đăng nhập</AuthLinkButton>
      </section>
    );
  }

  return (
    <section className="auth-login-panel" aria-labelledby="auth-register-title">
      <div className="auth-card-header">
        <div>
          <span className="auth-card-kicker">Tài khoản</span>
          <h2 id="auth-register-title">Đăng ký tài khoản</h2>
        </div>
        <AuthSessionStatus status="guest" />
      </div>

      {coolingDown ? (
        <AuthAlert tone="warning">
          Đã gửi quá nhiều yêu cầu. Thử lại sau {secondsLeft} giây.
        </AuthAlert>
      ) : null}
      {serverError ? <AuthAlert tone="error">{serverError}</AuthAlert> : null}

      <form onSubmit={handleSubmit} noValidate>
        <div className="auth-fields">
          <AuthField
            id="register-email"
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
            id="register-name"
            label="Tên hiển thị"
            autoComplete="name"
            value={displayName}
            onChange={(e) => setDisplayName(e.target.value)}
            error={fieldErrors.displayName}
            disabled={busy}
          />
          <AuthField
            id="register-password"
            label="Mật khẩu"
            type="password"
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            error={fieldErrors.password}
            hint="Tối thiểu 8 ký tự, gồm chữ số và ký tự đặc biệt."
            disabled={busy}
            required
          />
          <AuthField
            id="register-confirm"
            label="Nhập lại mật khẩu"
            type="password"
            autoComplete="new-password"
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
            error={fieldErrors.confirm}
            disabled={busy}
            required
          />
        </div>

        <div className="auth-field">
          <label className="auth-checkbox">
            <input
              id="register-terms"
              type="checkbox"
              checked={acceptedTerms}
              onChange={(e) => setAcceptedTerms(e.target.checked)}
              disabled={busy}
              aria-describedby={fieldErrors.terms ? 'register-terms-error' : undefined}
            />
            <span>Tôi đồng ý với điều khoản sử dụng và chính sách quyền riêng tư.</span>
          </label>
          {fieldErrors.terms ? (
            <small id="register-terms-error" className="auth-field-error" role="alert">
              {fieldErrors.terms}
            </small>
          ) : null}
        </div>

        <AuthSubmitButton busy={busy} disabled={coolingDown}>
          Đăng ký
        </AuthSubmitButton>
      </form>

      <div className="auth-options">
        <button type="button" className="auth-link-button" onClick={onSwitchToLogin}>
          Đã có tài khoản? Đăng nhập
        </button>
      </div>
    </section>
  );
}

function validateFields(
  email: string,
  displayName: string,
  password: string,
  confirm: string,
  acceptedTerms: boolean
): RegisterFieldErrors {
  const errors: RegisterFieldErrors = {};
  if (!email.trim()) {
    errors.email = 'Vui lòng nhập email.';
  } else if (!isValidEmail(email)) {
    errors.email = 'Email không hợp lệ.';
  }
  if (displayName.trim().length > 120) {
    errors.displayName = 'Tên hiển thị quá dài (tối đa 120 ký tự).';
  }
  const strength = validatePasswordStrength(password);
  if (strength) {
    errors.password = strength;
  } else if (confirm && password !== confirm) {
    errors.confirm = 'Mật khẩu nhập lại không khớp.';
  } else if (!confirm) {
    errors.confirm = 'Vui lòng nhập lại mật khẩu.';
  }
  if (!acceptedTerms) {
    errors.terms = 'Bạn cần đồng ý với điều khoản để tiếp tục.';
  }
  return errors;
}

const fieldInputIds: Record<keyof RegisterFieldErrors, string> = {
  email: 'register-email',
  displayName: 'register-name',
  password: 'register-password',
  confirm: 'register-confirm',
  terms: 'register-terms',
};

function focusFirstError(errors: RegisterFieldErrors): void {
  const first = (Object.keys(fieldInputIds) as (keyof RegisterFieldErrors)[]).find(
    (key) => errors[key]
  );
  if (!first) return;
  document.getElementById(fieldInputIds[first])?.focus();
}
