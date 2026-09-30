import { useCallback, useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { QRCodeSVG } from 'qrcode.react';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import {
  changePassword,
  consumePendingMfaAction,
  isMfaVerificationRequired,
  mfaConfirm,
  mfaDisable,
  mfaSetup,
  regenerateRecoveryCodes,
  setPendingMfaAction,
  getAccountErrorMessage,
} from './accountApi';
import type { MfaSetupResult } from './accountApi';
import {
  AuthAlert,
  AuthField,
  AuthLinkButton,
  AuthSubmitButton,
  useCountdown,
  validatePasswordStrength,
} from './AuthForm';
import type { AuthAlertTone } from './AuthForm';

/**
 * Signed-in account security page (MIG-011): change password and manage TOTP
 * MFA + recovery codes. The MFA management endpoints (disable / regenerate)
 * demand a *strong* session (MFA evidence). The session payload does not
 * expose that evidence, so those actions are attempted and, when the API
 * answers 403 + code 1003 ("MFA verification required"), the user is sent
 * through the step-up flow (log out → log back in with MFA → the pending
 * action is re-run automatically). Recovery codes are only ever shown once.
 */

type MfaStep = 'idle' | 'setup' | 'confirm' | 'codes' | 'done' | 'disabled' | 'stepup';

interface Notice {
  tone: AuthAlertTone;
  text: string;
}

export function AccountSecurityPage() {
  const { session, isAuthenticated, logout } = useAuth();
  const userId = session?.subject;

  // --- change password -----------------------------------------------------
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [passwordErrors, setPasswordErrors] = useState<{
    current?: string;
    next?: string;
    confirm?: string;
  }>({});
  const [passwordBusy, setPasswordBusy] = useState(false);
  const [passwordNotice, setPasswordNotice] = useState<Notice | null>(null);

  // --- MFA -----------------------------------------------------------------
  const [mfaStep, setMfaStep] = useState<MfaStep>('idle');
  const [setup, setSetup] = useState<MfaSetupResult | null>(null);
  const [otp, setOtp] = useState('');
  const [recoveryCodes, setRecoveryCodes] = useState<string[]>([]);
  const [mfaBusy, setMfaBusy] = useState(false);
  const [mfaNotice, setMfaNotice] = useState<Notice | null>(null);
  const handledPending = useRef(false);
  const { secondsLeft, active: coolingDown, start: startCooldown } = useCountdown();

  const showError = (target: (notice: Notice | null) => void, err: unknown, fallback: string) => {
    if (err instanceof ApiError && err.status === 429) {
      startCooldown(err.retryAfterSeconds ?? 60);
      target({
        tone: 'warning',
        text: `Đã gửi quá nhiều yêu cầu. Thử lại sau ${err.retryAfterSeconds ?? 60} giây.`,
      });
      return;
    }
    target({ tone: 'error', text: getAccountErrorMessage(err, fallback) });
  };

  // --- change password -----------------------------------------------------
  const handleChangePassword = async (event: FormEvent) => {
    event.preventDefault();
    if (!userId || passwordBusy) return;

    const errors: { current?: string; next?: string; confirm?: string } = {};
    if (!currentPassword) errors.current = 'Vui lòng nhập mật khẩu hiện tại.';
    const strength = validatePasswordStrength(newPassword);
    if (strength) errors.next = strength;
    if (newPassword !== confirmPassword) errors.confirm = 'Mật khẩu nhập lại không khớp.';
    setPasswordErrors(errors);
    setPasswordNotice(null);
    if (Object.keys(errors).length > 0) {
      document
        .getElementById(
          errors.current ? 'change-current' : errors.next ? 'change-new' : 'change-confirm'
        )
        ?.focus();
      return;
    }

    setPasswordBusy(true);
    try {
      await changePassword({ userId, currentPassword, newPassword });
      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
      setPasswordNotice({
        tone: 'success',
        text: 'Mật khẩu đã được đổi. Toàn bộ phiên đăng nhập cũ đã bị thu hồi — vui lòng đăng xuất và đăng nhập lại.',
      });
    } catch (err) {
      showError(setPasswordNotice, err, 'Không thể đổi mật khẩu.');
    } finally {
      setPasswordBusy(false);
    }
  };

  // --- MFA actions ---------------------------------------------------------
  const handleSetup = async () => {
    if (mfaBusy) return;
    setMfaBusy(true);
    setMfaNotice(null);
    setMfaStep('setup');
    try {
      const result = await mfaSetup();
      setSetup(result);
      setMfaStep('confirm');
    } catch (err) {
      setMfaStep('idle');
      showError(setMfaNotice, err, 'Không thể bắt đầu thiết lập xác thực hai bước.');
    } finally {
      setMfaBusy(false);
    }
  };

  const handleConfirmSetup = async (event: FormEvent) => {
    event.preventDefault();
    if (mfaBusy) return;
    if (!otp.trim()) {
      setMfaNotice({ tone: 'error', text: 'Vui lòng nhập mã xác thực từ ứng dụng.' });
      return;
    }
    setMfaBusy(true);
    setMfaNotice(null);
    try {
      const { recoveryCodes: codes } = await mfaConfirm(otp.trim());
      setRecoveryCodes(codes);
      setOtp('');
      setMfaStep('codes');
    } catch (err) {
      showError(setMfaNotice, err, 'Mã xác thực không đúng. Vui lòng thử lại.');
    } finally {
      setMfaBusy(false);
    }
  };

  const doRegenerate = useCallback(async () => {
    setMfaBusy(true);
    setMfaNotice(null);
    try {
      const { recoveryCodes: codes } = await regenerateRecoveryCodes();
      setRecoveryCodes(codes);
      setMfaStep('codes');
    } catch (err) {
      if (isMfaVerificationRequired(err)) {
        setPendingMfaAction('mfa-regenerate');
        setMfaStep('stepup');
        setMfaNotice({
          tone: 'info',
          text: 'Thao tác này cần phiên xác thực mạnh. Hãy đăng nhập lại bằng xác thực hai bước để tiếp tục.',
        });
      } else {
        setMfaStep('idle');
        showError(setMfaNotice, err, 'Không thể tạo mã khôi phục mới.');
      }
    } finally {
      setMfaBusy(false);
    }
  }, []);

  const doDisable = useCallback(async () => {
    setMfaBusy(true);
    setMfaNotice(null);
    try {
      await mfaDisable();
      setMfaStep('disabled');
    } catch (err) {
      if (isMfaVerificationRequired(err)) {
        setPendingMfaAction('mfa-disable');
        setMfaStep('stepup');
        setMfaNotice({
          tone: 'info',
          text: 'Thao tác này cần phiên xác thực mạnh. Hãy đăng nhập lại bằng xác thực hai bước để tiếp tục.',
        });
      } else {
        setMfaStep('idle');
        showError(setMfaNotice, err, 'Không thể tắt xác thực hai bước.');
      }
    } finally {
      setMfaBusy(false);
    }
  }, []);

  // Re-run a privileged action left pending by the step-up flow after the
  // user logs back in with MFA.
  useEffect(() => {
    if (!isAuthenticated || handledPending.current) return;
    handledPending.current = true;
    const action = consumePendingMfaAction();
    if (action === 'mfa-regenerate') {
      void doRegenerate();
    } else if (action === 'mfa-disable') {
      void doDisable();
    }
  }, [isAuthenticated, doRegenerate, doDisable]);

  const handleFinishCodes = () => {
    setRecoveryCodes([]);
    setMfaStep('done');
  };

  // -------------------------------------------------------------------------
  const renderPasswordSection = (
    <section className="card account-card" aria-labelledby="change-password-title">
      <h2 id="change-password-title" className="account-card-title">
        Đổi mật khẩu
      </h2>
      {passwordNotice ? (
        <AuthAlert tone={passwordNotice.tone}>{passwordNotice.text}</AuthAlert>
      ) : null}
      <form onSubmit={handleChangePassword} noValidate>
        <div className="auth-fields">
          <AuthField
            id="change-current"
            label="Mật khẩu hiện tại"
            type="password"
            autoComplete="current-password"
            value={currentPassword}
            onChange={(e) => setCurrentPassword(e.target.value)}
            error={passwordErrors.current}
            disabled={passwordBusy || !userId}
            required
          />
          <AuthField
            id="change-new"
            label="Mật khẩu mới"
            type="password"
            autoComplete="new-password"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            error={passwordErrors.next}
            hint="Tối thiểu 8 ký tự, gồm chữ số và ký tự đặc biệt."
            disabled={passwordBusy || !userId}
            required
          />
          <AuthField
            id="change-confirm"
            label="Nhập lại mật khẩu mới"
            type="password"
            autoComplete="new-password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            error={passwordErrors.confirm}
            disabled={passwordBusy || !userId}
            required
          />
        </div>
        <AuthSubmitButton busy={passwordBusy} disabled={!userId}>
          Đổi mật khẩu
        </AuthSubmitButton>
      </form>
      {passwordNotice?.tone === 'success' ? (
        <button
          type="button"
          className="auth-secondary account-logout-again"
          onClick={() => void logout()}
        >
          Đăng xuất và đăng nhập lại
        </button>
      ) : null}
    </section>
  );

  const renderMfaSection = (
    <section className="card account-card" aria-labelledby="mfa-title">
      <h2 id="mfa-title" className="account-card-title">
        Xác thực hai bước (MFA)
      </h2>
      {mfaNotice ? <AuthAlert tone={mfaNotice.tone}>{mfaNotice.text}</AuthAlert> : null}
      {coolingDown ? (
        <AuthAlert tone="warning">Vui lòng chờ {secondsLeft} giây trước khi thử lại.</AuthAlert>
      ) : null}

      {mfaStep === 'idle' || mfaStep === 'done' || mfaStep === 'disabled' ? (
        <>
          <p className="auth-flow-note">
            Bảo vệ tài khoản bằng mã xác thực TOTP (ứng dụng như Google Authenticator) kèm mã khôi
            phục dự phòng.
          </p>
          {mfaStep === 'done' ? (
            <AuthAlert tone="success">
              Xác thực hai bước đã được bật. Vui lòng đăng xuất và đăng nhập lại bằng mã xác thực để
              kích hoạt quyền truy cập mạnh.
            </AuthAlert>
          ) : null}
          {mfaStep === 'disabled' ? (
            <AuthAlert tone="success">Xác thực hai bước đã được tắt.</AuthAlert>
          ) : null}
          <div className="account-mfa-actions">
            <button
              type="button"
              className="auth-primary auth-primary--block"
              onClick={() => void handleSetup()}
              disabled={mfaBusy || !userId}
            >
              {mfaBusy ? <span className="auth-spinner" aria-hidden="true" /> : null}
              Thiết lập xác thực hai bước
            </button>
            <button
              type="button"
              className="auth-secondary auth-secondary--block"
              onClick={() => void doRegenerate()}
              disabled={mfaBusy || !userId}
            >
              Tạo mã khôi phục mới
            </button>
            <button
              type="button"
              className="auth-secondary auth-secondary--block auth-secondary--danger"
              onClick={() => void doDisable()}
              disabled={mfaBusy || !userId}
            >
              Tắt xác thực hai bước
            </button>
          </div>
          {mfaStep === 'done' ? (
            <button
              type="button"
              className="auth-secondary account-logout-again"
              onClick={() => void logout()}
            >
              Đăng xuất và đăng nhập lại
            </button>
          ) : null}
        </>
      ) : null}

      {mfaStep === 'setup' ? (
        <p className="auth-progress" role="status">
          <span className="auth-spinner" aria-hidden="true" />
          Đang chuẩn bị khóa xác thực...
        </p>
      ) : null}

      {mfaStep === 'confirm' && setup ? (
        <form onSubmit={handleConfirmSetup} noValidate>
          <div className="auth-secret-box">
            <span>Quét mã bằng ứng dụng xác thực để kết nối tài khoản.</span>
            <div className="auth-qr-frame">
              <QRCodeSVG
                value={setup.authenticatorUri}
                size={192}
                level="M"
                includeMargin
                title="Mã QR thiết lập xác thực hai bước"
              />
            </div>
            <details className="auth-secret-details">
              <summary>Không quét được mã? Nhập khóa thủ công</summary>
              <code className="auth-secret-value">{setup.sharedKey}</code>
            </details>
          </div>
          <div className="auth-fields">
            <AuthField
              id="mfa-confirm-code"
              label="Mã xác thực từ ứng dụng"
              hint="Nhập mã 6 chữ số hiển thị trong ứng dụng để xác nhận."
              autoComplete="one-time-code"
              value={otp}
              onChange={(e) => setOtp(e.target.value)}
              disabled={mfaBusy}
              required
            />
          </div>
          <AuthSubmitButton busy={mfaBusy}>Xác nhận và bật</AuthSubmitButton>
          <AuthLinkButton onClick={() => setMfaStep('idle')}>Hủy</AuthLinkButton>
        </form>
      ) : null}

      {mfaStep === 'codes' ? (
        <div aria-live="polite">
          <AuthAlert tone="warning">
            Lưu các mã khôi phục dưới đây ở nơi an toàn. Mỗi mã chỉ dùng được một lần và sẽ không
            hiển thị lại.
          </AuthAlert>
          <ol className="auth-recovery-codes">
            {recoveryCodes.map((code) => (
              <li key={code}>
                <code>{code}</code>
              </li>
            ))}
          </ol>
          <AuthSubmitButton onClick={handleFinishCodes}>Tôi đã lưu các mã này</AuthSubmitButton>
        </div>
      ) : null}

      {mfaStep === 'stepup' ? (
        <div className="auth-session">
          <strong>Bạn cần xác thực hai bước để tiếp tục</strong>
          <span>
            Thao tác nhạy cảm yêu cầu phiên xác thực mạnh. Bạn sẽ được đưa về trang đăng nhập, sau
            khi xác nhận bằng mã xác thực, thao tác sẽ tự động chạy tiếp.
          </span>
          <button
            type="button"
            className="auth-primary auth-primary--block"
            onClick={() => void logout()}
          >
            Đăng xuất và đăng nhập lại bằng mã xác thực
          </button>
          <AuthLinkButton
            onClick={() => {
              setMfaStep('idle');
              setMfaNotice(null);
            }}
          >
            Hủy thao tác
          </AuthLinkButton>
        </div>
      ) : null}
    </section>
  );

  return (
    <main className="account-security-page">
      <div className="account-security-inner">
        <div className="account-security-head">
          <span className="auth-card-kicker">Tài khoản & bảo mật</span>
          <h1>Tài khoản của tôi</h1>
          <Link className="auth-link" to="/">
            ← Về trang chủ
          </Link>
        </div>
        <div className="account-security-grid">
          {renderPasswordSection}
          {renderMfaSection}
        </div>
      </div>
    </main>
  );
}
