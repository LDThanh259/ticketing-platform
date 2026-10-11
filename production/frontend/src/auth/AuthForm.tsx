import { useCallback, useEffect, useState } from 'react';
import type { InputHTMLAttributes, ReactNode, ButtonHTMLAttributes } from 'react';

/** Countdown used for resend cooldowns and rate-limit wait messages. */
export function useCountdown() {
  const [secondsLeft, setSecondsLeft] = useState(0);

  const start = useCallback((seconds: number) => {
    setSecondsLeft(Math.max(0, seconds));
  }, []);

  useEffect(() => {
    if (secondsLeft <= 0) return;
    const timer = window.setInterval(
      () => setSecondsLeft((current) => Math.max(0, current - 1)),
      1000
    );
    return () => window.clearInterval(timer);
  }, [secondsLeft]);

  return { secondsLeft, active: secondsLeft > 0, start };
}

export type AuthAlertTone = 'error' | 'success' | 'info' | 'warning';

export function AuthAlert({
  tone = 'error',
  children,
}: {
  tone?: AuthAlertTone;
  children: ReactNode;
}) {
  return (
    <div className={`auth-alert auth-alert--${tone}`} role={tone === 'error' ? 'alert' : 'status'}>
      {children}
    </div>
  );
}

export interface AuthFieldProps extends InputHTMLAttributes<HTMLInputElement> {
  label: string;
  error?: string;
  hint?: string;
  id: string;
}

export function AuthField({ label, error, hint, id, className, ...rest }: AuthFieldProps) {
  const describedBy = error ? `${id}-error` : hint ? `${id}-hint` : undefined;
  return (
    <div className="auth-field">
      <label className="auth-label" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        className={['auth-input', error ? 'auth-input--invalid' : '', className ?? '']
          .filter(Boolean)
          .join(' ')}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
        {...rest}
      />
      {hint && !error ? (
        <small id={`${id}-hint`} className="auth-field-hint">
          {hint}
        </small>
      ) : null}
      {error ? (
        <small id={`${id}-error`} className="auth-field-error">
          {error}
        </small>
      ) : null}
    </div>
  );
}

export interface AuthSubmitButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  busy?: boolean;
  children: ReactNode;
}

export function AuthSubmitButton({ busy = false, children, ...rest }: AuthSubmitButtonProps) {
  const disabled = busy || rest.disabled;
  return (
    <button
      type="submit"
      className="auth-primary"
      {...rest}
      disabled={disabled}
      aria-busy={busy || undefined}
    >
      {busy ? <span className="auth-spinner" aria-hidden="true" /> : null}
      {children}
    </button>
  );
}

export function AuthLinkButton({ children, ...rest }: ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button type="button" className="auth-link-button" {...rest}>
      {children}
    </button>
  );
}

/** Narrow centered card used by the standalone account flow pages. */
export function AuthFlowFrame({
  kicker,
  title,
  children,
  footer,
}: {
  kicker: string;
  title: string;
  children: ReactNode;
  footer?: ReactNode;
}) {
  return (
    <main className="auth-page">
      <section className="auth-shell auth-shell--single" aria-labelledby="auth-flow-title">
        <div className="card auth-card auth-flow-card">
          <div className="auth-card-header">
            <div>
              <span className="auth-card-kicker">{kicker}</span>
              <h2 id="auth-flow-title" className="auth-flow-title">
                {title}
              </h2>
            </div>
          </div>
          {children}
          {footer ? <div className="auth-flow-footer">{footer}</div> : null}
        </div>
      </section>
    </main>
  );
}

/** Validate an email quickly (client-side only; server stays authoritative). */
export function isValidEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim());
}

/**
 * Password hint matching the Identity password policy the backend enforces
 * (min 8, at least one digit and one non-alphanumeric character).
 */
export function validatePasswordStrength(password: string): string | undefined {
  if (password.length < 8) return 'Mật khẩu phải có ít nhất 8 ký tự.';
  if (!/\d/.test(password)) return 'Mật khẩu phải chứa ít nhất một chữ số.';
  if (!/[^A-Za-z0-9]/.test(password)) return 'Mật khẩu phải chứa ít nhất một ký tự đặc biệt.';
  return undefined;
}
