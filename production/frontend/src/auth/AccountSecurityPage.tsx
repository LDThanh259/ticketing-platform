import { useCallback, useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { QRCodeSVG } from 'qrcode.react';
import { BadgeCheck, ChevronRight, ShieldCheck, Ticket, UserRound } from 'lucide-react';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import {
  changePassword,
  consumePendingMfaAction,
  getAccountProfile,
  isMfaVerificationRequired,
  mfaConfirm,
  mfaDisable,
  mfaSetup,
  regenerateRecoveryCodes,
  setPendingMfaAction,
  getAccountErrorMessage,
  updateAccountProfile,
} from './accountApi';
import type { AccountProfile, MfaSetupResult } from './accountApi';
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
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [profileDraft, setProfileDraft] = useState('');
  const [profileLoading, setProfileLoading] = useState(false);
  const [profileEditing, setProfileEditing] = useState(false);
  const [profileBusy, setProfileBusy] = useState(false);
  const [profileNotice, setProfileNotice] = useState<Notice | null>(null);
  const [profileError, setProfileError] = useState<string | null>(null);
  const rawUserName = session?.userName?.trim();
  const sessionName = rawUserName && !/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(rawUserName) ? rawUserName : '';
  const profileName = profile?.displayName?.trim() || sessionName || 'Thành viên Ticketbox';
  const initials = profileName.split(/[\s@._-]+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join('').toUpperCase() || 'T';
  const loginMethod = session?.authStrength === 'oidc' ? 'Tài khoản liên kết' : 'Email và mật khẩu';

  useEffect(() => {
    if (!isAuthenticated || !userId) return;
    const controller = new AbortController();
    setProfileLoading(true);
    setProfileError(null);
    void getAccountProfile(controller.signal)
      .then((value) => {
        setProfile(value);
        setProfileDraft(value.displayName?.trim() || sessionName);
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) {
          setProfileError(getAccountErrorMessage(error, 'Không tải được hồ sơ tài khoản.'));
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setProfileLoading(false);
      });
    return () => controller.abort();
  }, [isAuthenticated, userId, sessionName]);

  const handleUpdateProfile = async (event: FormEvent) => {
    event.preventDefault();
    if (!profile || profileBusy) return;
    const displayName = profileDraft.trim();
    if (!displayName || displayName.length > 100) {
      setProfileNotice({ tone: 'error', text: 'Tên hiển thị cần có từ 1 đến 100 ký tự.' });
      document.getElementById('profile-display-name')?.focus();
      return;
    }

    setProfileBusy(true);
    setProfileNotice(null);
    try {
      const updated = await updateAccountProfile({ displayName, rowVersion: profile.rowVersion });
      setProfile(updated);
      setProfileDraft(updated.displayName?.trim() || '');
      setProfileEditing(false);
      setProfileNotice({ tone: 'success', text: 'Thông tin hồ sơ đã được cập nhật.' });
    } catch (error) {
      setProfileNotice({ tone: 'error', text: getAccountErrorMessage(error, 'Không thể cập nhật hồ sơ.') });
    } finally {
      setProfileBusy(false);
    }
  };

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
          <span className="auth-card-kicker">TÀI KHOẢN TICKETBOX</span>
          <h1>Hồ sơ của tôi</h1>
          <p className="m-0 text-sm leading-relaxed text-slate-600">Quản lý thông tin cá nhân, vé và bảo mật tài khoản.</p>
        </div>

        <section aria-label="Thông tin hồ sơ" className="grid gap-5 lg:grid-cols-[1.15fr_0.85fr]">
          <div className="overflow-hidden rounded-3xl bg-gradient-to-br from-[#14543f] via-[#0e3d2f] to-[#0a2a21] p-6 text-white shadow-xl sm:p-8">
            <div className="flex flex-wrap items-center gap-4 sm:gap-5">
              <div aria-hidden="true" className="grid h-20 w-20 shrink-0 place-items-center rounded-full border-4 border-white/20 bg-[#27bd78] text-2xl font-black text-white shadow-lg sm:h-24 sm:w-24 sm:text-3xl">
                {initials}
              </div>
              <div className="min-w-0 flex-1">
                <p className="mb-1 text-xs font-bold uppercase tracking-[0.16em] text-emerald-200">Hồ sơ thành viên</p>
                <h2 className="m-0 break-words text-2xl font-extrabold tracking-tight sm:text-3xl">{profileName}</h2>
                <p className="mb-0 mt-2 inline-flex items-center gap-1.5 text-sm text-white/75">
                  <BadgeCheck aria-hidden="true" className="h-4 w-4 text-emerald-300" /> Tài khoản đang hoạt động
                </p>
              </div>
            </div>
            <div className="mt-7 flex flex-wrap gap-3">
              <Link to="/my-tickets" className="inline-flex min-h-11 items-center gap-2 rounded-xl bg-[#27bd78] px-4 text-sm font-bold text-white transition hover:bg-[#20aa6b] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white">
                <Ticket aria-hidden="true" className="h-4 w-4" /> Vé của tôi <ChevronRight aria-hidden="true" className="h-4 w-4" />
              </Link>
              <a href="#account-security" className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-white/25 px-4 text-sm font-semibold text-white transition hover:bg-white/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white">
                <ShieldCheck aria-hidden="true" className="h-4 w-4" /> Cài đặt bảo mật
              </a>
            </div>
          </div>

          <div className="grid content-center gap-4 rounded-3xl border border-slate-200 bg-white p-6 shadow-sm sm:p-7">
            <div className="flex items-center justify-between gap-3">
              <h2 className="m-0 flex items-center gap-2 text-lg font-bold text-slate-900">
                <UserRound aria-hidden="true" className="h-5 w-5 text-emerald-700" /> Thông tin tài khoản
              </h2>
              {!profileEditing ? (
                <button
                  type="button"
                  className="auth-link-button min-h-11 rounded-lg px-3 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-emerald-600"
                  disabled={profileLoading || !profile}
                  onClick={() => {
                    setProfileDraft(profile?.displayName?.trim() || sessionName);
                    setProfileNotice(null);
                    setProfileEditing(true);
                  }}
                >
                  Chỉnh sửa
                </button>
              ) : null}
            </div>
            {profileNotice ? <AuthAlert tone={profileNotice.tone}>{profileNotice.text}</AuthAlert> : null}
            {profileError ? <AuthAlert tone="error">{profileError}</AuthAlert> : null}
            {profileEditing ? (
              <form className="account-profile-form" onSubmit={handleUpdateProfile} noValidate>
                <label className="auth-field" htmlFor="profile-display-name">
                  <span className="auth-label">Tên hiển thị</span>
                  <input
                    autoComplete="name"
                    autoFocus
                    className="auth-input"
                    id="profile-display-name"
                    maxLength={100}
                    onChange={(event) => setProfileDraft(event.target.value)}
                    value={profileDraft}
                    aria-describedby="profile-name-hint"
                  />
                  <span className="auth-field-hint" id="profile-name-hint">Tên này sẽ xuất hiện trên hồ sơ của bạn.</span>
                </label>
                <div className="auth-field">
                  <span className="auth-label">Email đăng nhập</span>
                  <input className="auth-input" readOnly value={profile?.email ?? 'Chưa có email'} aria-label="Email đăng nhập (chỉ đọc)" />
                  <span className="auth-field-hint">Email chưa thể thay đổi tại đây.</span>
                </div>
                <div className="account-profile-actions">
                  <button type="submit" className="auth-primary" disabled={profileBusy || !profile}>
                    {profileBusy ? 'Đang lưu…' : 'Lưu thay đổi'}
                  </button>
                  <button
                    type="button"
                    className="auth-secondary"
                    disabled={profileBusy}
                    onClick={() => {
                      setProfileDraft(profile?.displayName?.trim() || sessionName);
                      setProfileEditing(false);
                      setProfileNotice(null);
                    }}
                  >
                    Hủy
                  </button>
                </div>
              </form>
            ) : (
              <dl className="m-0 grid gap-4 sm:grid-cols-2 lg:grid-cols-1 xl:grid-cols-2">
                <div className="min-w-0">
                  <dt className="text-sm text-slate-500">Tên hiển thị</dt>
                  <dd className="m-0 mt-1 break-words font-semibold text-slate-900">{profileLoading ? 'Đang tải…' : profileName}</dd>
                </div>
                <div className="min-w-0">
                  <dt className="text-sm text-slate-500">Email đăng nhập</dt>
                  <dd className="m-0 mt-1 break-all font-semibold text-slate-900">{profileLoading ? 'Đang tải…' : profile?.email || 'Chưa có email'}</dd>
                </div>
                <div>
                  <dt className="text-sm text-slate-500">Đăng nhập bằng</dt>
                  <dd className="m-0 mt-1 font-semibold text-slate-900">{loginMethod}</dd>
                </div>
                <div>
                  <dt className="text-sm text-slate-500">Trạng thái</dt>
                  <dd className="m-0 mt-1 inline-flex items-center gap-2 font-semibold text-emerald-800">
                    <span aria-hidden="true" className="h-2 w-2 rounded-full bg-emerald-500" />{isAuthenticated ? 'Đang hoạt động' : 'Chưa đăng nhập'}
                  </dd>
                </div>
              </dl>
            )}
          </div>
        </section>

        <div id="account-security" className="scroll-mt-24">
          <div className="mb-5">
            <span className="auth-card-kicker">BẢO VỆ TÀI KHOẢN</span>
            <h2 className="mb-1 mt-1 text-xl font-bold text-slate-900">Bảo mật</h2>
            <p className="m-0 text-sm text-slate-600">Cập nhật mật khẩu và quản lý xác thực hai bước.</p>
          </div>
          <div className="account-security-grid">
            {renderPasswordSection}
            {renderMfaSection}
          </div>
        </div>
      </div>
    </main>
  );
}
