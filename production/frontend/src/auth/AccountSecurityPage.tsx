import { useCallback, useEffect, useRef, useState } from 'react';
import type { FormEvent, ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  Check,
  ChevronRight,
  Eye,
  EyeOff,
  KeyRound,
  MonitorSmartphone,
  Smartphone,
} from 'lucide-react';
import { ApiError } from '../shared/apiTypes';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { AuthAlert } from './AuthForm';
import { useAccountNavigationWarning } from './useAccountNavigationWarning';
import {
  changePassword,
  consumePendingMfaAction,
  getMfaStatus,
  isMfaVerificationRequired,
  mfaDisable,
  regenerateRecoveryCodes,
  setPendingMfaAction,
} from './accountApi';
import { useAccountLanguage } from './AccountSettingsContext';

type MfaAction = 'mfa-disable' | 'mfa-regenerate';
type PasswordRequirement = 'length' | 'letter' | 'digit' | 'special';

function AccountDialog({
  open,
  title,
  labelId,
  className = '',
  closeLabel,
  onRequestClose,
  children,
}: {
  open: boolean;
  title: string;
  labelId: string;
  className?: string;
  closeLabel: string;
  onRequestClose: () => void;
  children: ReactNode;
}) {
  const dialogRef = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.open) dialog.showModal();
    if (!open && dialog.open) dialog.close();
  }, [open]);

  return (
    <dialog
      ref={dialogRef}
      className={`account-dialog ${className}`}
      aria-modal="true"
      aria-labelledby={labelId}
      onCancel={(event) => {
        event.preventDefault();
        onRequestClose();
      }}
      onClick={(event) => {
        if (event.target === event.currentTarget) onRequestClose();
      }}
    >
      <div className="account-dialog-panel">
        <div className="account-dialog-heading">
          <h2 id={labelId}>{title}</h2>
          <button type="button" className="account-icon-button" aria-label={closeLabel} onClick={onRequestClose}>
            <span aria-hidden="true">×</span>
          </button>
        </div>
        {children}
      </div>
    </dialog>
  );
}

function PasswordField({
  id,
  label,
  value,
  visible,
  onChange,
  onToggle,
  autoComplete,
  disabled,
  error,
  showLabel,
  hideLabel,
}: {
  id: string;
  label: string;
  value: string;
  visible: boolean;
  onChange: (value: string) => void;
  onToggle: () => void;
  autoComplete: string;
  disabled: boolean;
  error?: string;
  showLabel: string;
  hideLabel: string;
}) {
  return (
    <div className="account-form-field">
      <label htmlFor={id}>{label}</label>
      <div className={`account-password-input${error ? ' has-error' : ''}`}>
        <input
          id={id}
          type={visible ? 'text' : 'password'}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          autoComplete={autoComplete}
          disabled={disabled}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-error` : undefined}
          required
        />
        <button type="button" aria-label={visible ? hideLabel : showLabel} onClick={onToggle} disabled={disabled}>
          {visible ? <EyeOff aria-hidden="true" size={17} /> : <Eye aria-hidden="true" size={17} />}
        </button>
      </div>
      {error ? <small id={`${id}-error`} className="account-field-error" role="alert">{error}</small> : null}
    </div>
  );
}

export function AccountSecurityPage() {
  const { isAuthenticated, session, logout } = useAuth();
  const confirm = useConfirm();
  const toast = useToast();
  const { locale, messages } = useAccountLanguage();
  const copy = messages.security;
  const passwordCopy = messages.password;
  const mfaCopy = messages.mfa;
  const [searchParams, setSearchParams] = useSearchParams();
  const panel = searchParams.get('panel');
  const passwordDrawerOpen = panel === 'password';
  const mfaDrawerOpen = panel === '2fa-manage';
  const [mfaEnabled, setMfaEnabled] = useState<boolean | null>(null);
  const [mfaLoading, setMfaLoading] = useState(false);
  const [mfaError, setMfaError] = useState(false);
  const [mfaBusy, setMfaBusy] = useState(false);
  const [mfaNotice, setMfaNotice] = useState('');
  const [stepUpAction, setStepUpAction] = useState<MfaAction | null>(null);
  const [confirmAction, setConfirmAction] = useState<'disable' | 'regenerate' | null>(null);
  const [recoveryCodes, setRecoveryCodes] = useState<string[]>([]);
  const [codesAcknowledged, setCodesAcknowledged] = useState(false);
  const [closeBlocked, setCloseBlocked] = useState(false);
  const [codesCopied, setCodesCopied] = useState(false);
  const [password, setPassword] = useState({ current: '', next: '', confirm: '' });
  const [passwordVisible, setPasswordVisible] = useState({ current: false, next: false, confirm: false });
  const [passwordBusy, setPasswordBusy] = useState(false);
  const [passwordNotice, setPasswordNotice] = useState('');
  const [currentPasswordError, setCurrentPasswordError] = useState('');
  const [lastChanged, setLastChanged] = useState<Date | null>(null);
  const handledPending = useRef(false);
  const previousPanel = useRef(panel);
  const passwordHasDraft = Object.values(password).some(Boolean);

  useAccountNavigationWarning(passwordDrawerOpen && passwordHasDraft, passwordCopy.discard);
  useAccountNavigationWarning(recoveryCodes.length > 0 && !codesAcknowledged, mfaCopy.closeBlocked, {
    blockNavigation: true,
    onBlocked: () => setCloseBlocked(true),
  });

  const setPanel = useCallback((value: string | null) => {
    setSearchParams((current) => {
      const next = new URLSearchParams(current);
      if (value) next.set('panel', value);
      else next.delete('panel');
      return next;
    }, { replace: !value });
  }, [setSearchParams]);

  const closePanel = async () => {
    if (recoveryCodes.length > 0 && !codesAcknowledged) {
      setCloseBlocked(true);
      return;
    }
    if (passwordDrawerOpen && passwordHasDraft && !(await confirm({
      title: locale === 'en' ? 'Discard password changes?' : 'Bỏ thay đổi mật khẩu?',
      description: passwordCopy.discard,
      confirmLabel: locale === 'en' ? 'Discard changes' : 'Bỏ thay đổi',
      cancelLabel: locale === 'en' ? 'Keep editing' : 'Tiếp tục chỉnh sửa',
      tone: 'danger',
    }))) return;
    setRecoveryCodes([]);
    setCodesAcknowledged(false);
    setCloseBlocked(false);
    setCodesCopied(false);
    setConfirmAction(null);
    setMfaNotice('');
    setPassword({ current: '', next: '', confirm: '' });
    setCurrentPasswordError('');
    setPasswordNotice('');
    setPanel(null);
  };

  const loadMfaStatus = useCallback(async (signal?: AbortSignal) => {
    setMfaLoading(true);
    setMfaError(false);
    try {
      const result = await getMfaStatus(signal);
      if (!signal?.aborted) setMfaEnabled(result.enabled);
    } catch {
      if (!signal?.aborted) setMfaError(true);
    } finally {
      if (!signal?.aborted) setMfaLoading(false);
    }
  }, []);

  useEffect(() => {
    if (!isAuthenticated || !session?.subject) return;
    const controller = new AbortController();
    void loadMfaStatus(controller.signal);
    return () => controller.abort();
  }, [isAuthenticated, session?.subject, loadMfaStatus]);

  useEffect(() => {
    if (previousPanel.current === 'password' && panel !== 'password') {
      setPassword({ current: '', next: '', confirm: '' });
      setPasswordVisible({ current: false, next: false, confirm: false });
      setPasswordNotice('');
      setCurrentPasswordError('');
    }
    if (previousPanel.current === '2fa-manage' && panel !== '2fa-manage' && codesAcknowledged) {
      setRecoveryCodes([]);
      setCodesAcknowledged(false);
      setCodesCopied(false);
    }
    previousPanel.current = panel;
  }, [panel, codesAcknowledged]);

  const requirements: Record<PasswordRequirement, boolean> = {
    length: password.next.length >= 8,
    letter: /[A-Za-z\p{L}]/u.test(password.next),
    digit: /\d/.test(password.next),
    special: /[^\p{L}\d]/u.test(password.next),
  };
  const requirementCount = Object.values(requirements).filter(Boolean).length;
  const passwordMatches = password.next.length > 0 && password.next === password.confirm;
  const passwordValid = Boolean(password.current) && requirementCount === 4 && passwordMatches;

  const submitPassword = async (event: FormEvent) => {
    event.preventDefault();
    if (!passwordValid || passwordBusy || !session?.subject) return;
    setCurrentPasswordError('');
    setPasswordNotice('');
    setPasswordBusy(true);
    try {
      await changePassword({ userId: session.subject, currentPassword: password.current, newPassword: password.next });
      setLastChanged(new Date());
      setPassword({ current: '', next: '', confirm: '' });
      setPanel(null);
      toast.success(passwordCopy.changed);
    } catch (error) {
      if (error instanceof ApiError && error.status === 429) setPasswordNotice(copy.rateLimit);
      else {
        setCurrentPasswordError(passwordCopy.changeError);
        setPasswordNotice(passwordCopy.changeError);
      }
      toast.error(error instanceof ApiError && error.status === 429 ? copy.rateLimit : passwordCopy.changeError);
    } finally {
      setPasswordBusy(false);
    }
  };

  const withActionError = useCallback((error: unknown) => {
    if (error instanceof ApiError && error.status === 429) return copy.rateLimit;
    return messages.common.retry;
  }, [copy.rateLimit, messages.common.retry]);

  const runRegenerate = useCallback(async () => {
    if (mfaBusy) return;
    setMfaBusy(true);
    setMfaNotice('');
    setStepUpAction(null);
    try {
      const result = await regenerateRecoveryCodes();
      setRecoveryCodes(result.recoveryCodes);
      setCodesAcknowledged(false);
      setCodesCopied(false);
      setCloseBlocked(false);
      setConfirmAction(null);
      toast.success(mfaCopy.regenerateToast);
    } catch (error) {
      if (isMfaVerificationRequired(error)) {
        setPendingMfaAction('mfa-regenerate');
        setStepUpAction('mfa-regenerate');
        setMfaNotice(mfaCopy.stepUp);
      } else setMfaNotice(withActionError(error));
    } finally {
      setMfaBusy(false);
    }
  }, [mfaBusy, mfaCopy.regenerateToast, mfaCopy.stepUp, toast, withActionError]);

  const runDisable = useCallback(async () => {
    if (mfaBusy) return;
    setMfaBusy(true);
    setMfaNotice('');
    setStepUpAction(null);
    try {
      await mfaDisable();
      setMfaEnabled(false);
      setConfirmAction(null);
      setPanel(null);
      toast.success(mfaCopy.disabledToast);
    } catch (error) {
      if (isMfaVerificationRequired(error)) {
        setPendingMfaAction('mfa-disable');
        setStepUpAction('mfa-disable');
        setMfaNotice(mfaCopy.stepUp);
      } else setMfaNotice(withActionError(error));
    } finally {
      setMfaBusy(false);
    }
  }, [mfaBusy, mfaCopy.disabledToast, mfaCopy.stepUp, setPanel, toast, withActionError]);

  useEffect(() => {
    if (!isAuthenticated || handledPending.current || mfaLoading || mfaError || mfaEnabled !== true) return;
    handledPending.current = true;
    const action = consumePendingMfaAction();
    if (action === 'mfa-regenerate') void runRegenerate();
    if (action === 'mfa-disable') void runDisable();
  }, [isAuthenticated, mfaLoading, mfaError, mfaEnabled, runRegenerate, runDisable]);

  const copyRecoveryCodes = async () => {
    try {
      await navigator.clipboard.writeText(recoveryCodes.join('\n'));
      setCodesCopied(true);
      setMfaNotice(mfaCopy.copiedCodes);
    } catch {
      setMfaNotice(mfaCopy.copyError);
    }
  };

  const downloadRecoveryCodes = () => {
    const file = new Blob([recoveryCodes.join('\n')], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(file);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'ticketbox-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  };

  const finishRecoveryCodes = () => {
    if (!codesAcknowledged) return;
    setRecoveryCodes([]);
    setCodesAcknowledged(false);
    setCodesCopied(false);
    setPanel(null);
  };

  const relativeLastChanged = lastChanged
    ? new Intl.RelativeTimeFormat(locale === 'vi' ? 'vi' : 'en', { numeric: 'auto' }).format(0, 'second')
    : copy.unknownDate;

  return (
    <main className="account-settings-page" aria-labelledby="account-security-title">
      <header className="account-page-heading">
        <h1 id="account-security-title">{copy.title}</h1>
        <p>{copy.description}</p>
      </header>

      <div className="account-settings-list">
        <section className="account-surface account-settings-group" aria-labelledby="account-signin-title">
          <header className="account-group-heading">
            <h2 id="account-signin-title">{copy.signInGroup}</h2>
            <p>{copy.signInGroupDescription}</p>
          </header>
          <article className="account-setting-row">
            <span className="account-setting-icon" aria-hidden="true"><KeyRound /></span>
            <div className="account-setting-copy">
              <h3>{copy.password}</h3>
              <p>{copy.passwordDescription}</p>
              <small>{copy.lastChanged}: {relativeLastChanged}</small>
            </div>
            <button type="button" className="account-button account-button--secondary" onClick={() => setPanel('password')}>
              {copy.changePassword}
            </button>
          </article>

          <article className="account-setting-row">
            <span className="account-setting-icon" aria-hidden="true"><Smartphone /></span>
            <div className="account-setting-copy">
              <h3>{copy.twoFactor}</h3>
              <p>{copy.twoFactorDescription}</p>
              {mfaLoading ? <small role="status">{copy.statusLoading}</small> : null}
              {!mfaLoading && mfaError ? (
                <button type="button" className="account-inline-action" onClick={() => void loadMfaStatus()}>{copy.statusError} · {messages.common.retry}</button>
              ) : null}
              {!mfaLoading && !mfaError && mfaEnabled !== null ? (
                <span className={`account-status-badge${mfaEnabled ? ' is-enabled' : ''}`}>
                  <span aria-hidden="true" className="account-status-dot" />
                  {mfaEnabled ? copy.enabled : copy.disabled}
                </span>
              ) : null}
            </div>
            {mfaEnabled ? (
              <button type="button" className="account-button account-button--secondary" onClick={() => setPanel('2fa-manage')}>
                {copy.manage}
              </button>
            ) : mfaEnabled === false ? (
              <Link to="/account/security/two-factor/setup" className="account-button account-button--primary">{copy.enable}</Link>
            ) : null}
          </article>
        </section>

        <Link to="/account/devices" className="account-surface account-setting-row account-setting-link">
          <span className="account-setting-icon" aria-hidden="true"><MonitorSmartphone /></span>
          <div className="account-setting-copy">
            <h2>{messages.common.devices}</h2>
            <p>{copy.devicesDescription}</p>
          </div>
          <ChevronRight aria-hidden="true" className="account-setting-arrow" size={20} />
        </Link>
      </div>

      <AccountDialog
        open={passwordDrawerOpen}
        title={passwordCopy.title}
        labelId="account-password-drawer-title"
        className="account-dialog--drawer"
        closeLabel={messages.common.close}
        onRequestClose={closePanel}
      >
        <p className="account-dialog-description">{passwordCopy.description}</p>
        {passwordNotice ? <AuthAlert tone="error">{passwordNotice}</AuthAlert> : null}
        <form className="account-password-form" onSubmit={submitPassword} noValidate>
          <PasswordField
            id="account-current-password"
            label={passwordCopy.current}
            value={password.current}
            visible={passwordVisible.current}
            onChange={(value) => setPassword((current) => ({ ...current, current: value }))}
            onToggle={() => setPasswordVisible((current) => ({ ...current, current: !current.current }))}
            autoComplete="current-password"
            disabled={passwordBusy}
            error={currentPasswordError}
            showLabel={passwordCopy.show}
            hideLabel={passwordCopy.hide}
          />
          <Link className="account-forgot-link" to="/auth/forgot-password">{passwordCopy.forgot}</Link>
          <PasswordField
            id="account-new-password"
            label={passwordCopy.next}
            value={password.next}
            visible={passwordVisible.next}
            onChange={(value) => setPassword((current) => ({ ...current, next: value }))}
            onToggle={() => setPasswordVisible((current) => ({ ...current, next: !current.next }))}
            autoComplete="new-password"
            disabled={passwordBusy}
            showLabel={passwordCopy.show}
            hideLabel={passwordCopy.hide}
          />
          <div className="account-password-requirements" aria-live="polite">
            <p>{passwordCopy.requirementTitle}</p>
            <div className="account-password-meter" role="progressbar" aria-label={passwordCopy.requirementTitle} aria-valuemin={0} aria-valuemax={4} aria-valuenow={requirementCount}>
              <span style={{ width: `${requirementCount * 25}%` }} />
            </div>
            <ul>
              {(Object.keys(requirements) as PasswordRequirement[]).map((key) => (
                <li key={key} className={requirements[key] ? 'is-met' : ''}>
                  <span aria-hidden="true">{requirements[key] ? <Check size={13} /> : <span className="account-requirement-dot" />}</span>
                  {passwordCopy[key]}
                </li>
              ))}
            </ul>
          </div>
          <PasswordField
            id="account-confirm-password"
            label={passwordCopy.confirm}
            value={password.confirm}
            visible={passwordVisible.confirm}
            onChange={(value) => setPassword((current) => ({ ...current, confirm: value }))}
            onToggle={() => setPasswordVisible((current) => ({ ...current, confirm: !current.confirm }))}
            autoComplete="new-password"
            disabled={passwordBusy}
            error={password.confirm && !passwordMatches ? passwordCopy.mismatch : undefined}
            showLabel={passwordCopy.show}
            hideLabel={passwordCopy.hide}
          />
          {password.confirm && passwordMatches ? (
            <p className="account-password-match is-met" role="status">{passwordCopy.match}</p>
          ) : null}
          <button type="submit" className="account-button account-button--primary account-dialog-primary" disabled={!passwordValid || passwordBusy} aria-busy={passwordBusy}>
            {passwordBusy ? passwordCopy.updating : passwordCopy.update}
          </button>
        </form>
      </AccountDialog>

      <AccountDialog
        open={mfaDrawerOpen}
        title={mfaCopy.manageTitle}
        labelId="account-mfa-drawer-title"
        className="account-dialog--drawer"
        closeLabel={messages.common.close}
        onRequestClose={closePanel}
      >
        {mfaNotice ? (
          <div className="account-dialog-alert">
            <AuthAlert tone={stepUpAction ? 'info' : 'error'}>{mfaNotice}</AuthAlert>
            {stepUpAction ? (
              <button type="button" className="account-button account-button--primary" onClick={() => void logout()}>
                {mfaCopy.reauthenticate}
              </button>
            ) : null}
          </div>
        ) : null}

        {recoveryCodes.length > 0 ? (
          <div className="account-recovery-panel" aria-live="polite">
            <div className="account-warning-box"><p>{mfaCopy.codesWarning}</p></div>
            <ol className="account-recovery-codes">
              {recoveryCodes.map((code) => <li key={code}><code>{code}</code></li>)}
            </ol>
            <div className="account-recovery-actions">
              <button type="button" className="account-button account-button--secondary" onClick={() => void copyRecoveryCodes()}>
                {codesCopied ? messages.common.copied : mfaCopy.copyCodes}
              </button>
              <button type="button" className="account-button account-button--secondary" onClick={downloadRecoveryCodes}>{mfaCopy.downloadCodes}</button>
            </div>
            <label className="account-checkbox-row">
              <input type="checkbox" checked={codesAcknowledged} onChange={(event) => setCodesAcknowledged(event.target.checked)} />
              <span>{mfaCopy.savedCheck}</span>
            </label>
            {closeBlocked ? <p className="account-field-error" role="alert">{mfaCopy.closeBlocked}</p> : null}
            <button type="button" className="account-button account-button--primary account-dialog-primary" disabled={!codesAcknowledged} onClick={finishRecoveryCodes}>
              {mfaCopy.finish}
            </button>
          </div>
        ) : stepUpAction ? null : mfaEnabled ? (
          <>
            {confirmAction ? (
              <div className="account-confirm-panel" role="alertdialog" aria-labelledby="account-mfa-confirm-title" aria-describedby="account-mfa-confirm-description" aria-modal="true">
                <h3 id="account-mfa-confirm-title">{confirmAction === 'disable' ? mfaCopy.disableTitle : mfaCopy.regenerateConfirm}</h3>
                <p id="account-mfa-confirm-description">{confirmAction === 'disable' ? mfaCopy.disableWarning : mfaCopy.regenerateWarning}</p>
                {confirmAction === 'regenerate' ? <p className="account-confirm-secondary-copy">{mfaCopy.regenerateDescription}</p> : null}
                <div className="account-dialog-actions">
                  <button type="button" className={`account-button ${confirmAction === 'disable' ? 'account-button--danger' : 'account-button--primary'}`} disabled={mfaBusy} onClick={() => void (confirmAction === 'disable' ? runDisable() : runRegenerate())}>
                    {mfaBusy ? messages.common.loading : confirmAction === 'disable' ? mfaCopy.disableConfirm : mfaCopy.regenerateConfirm}
                  </button>
                  <button type="button" className="account-button account-button--ghost" disabled={mfaBusy} onClick={() => setConfirmAction(null)}>{messages.common.cancel}</button>
                </div>
              </div>
            ) : (
              <>
                <section className="account-mfa-action-block">
                  <h3>{mfaCopy.regenerate}</h3>
                  <p>{mfaCopy.regenerateDescription}</p>
                  <button type="button" className="account-button account-button--secondary" onClick={() => setConfirmAction('regenerate')}>
                    {mfaCopy.regenerate}
                  </button>
                </section>
                <div className="account-dialog-divider" />
                <section className="account-mfa-action-block">
                  <h3>{mfaCopy.disableAction}</h3>
                  <p>{mfaCopy.disableWarning}</p>
                  <button type="button" className="account-button account-button--danger" onClick={() => setConfirmAction('disable')}>
                    {mfaCopy.disableAction}
                  </button>
                </section>
              </>
            )}
          </>
        ) : mfaError ? (
          <div className="account-dialog-alert">
            <AuthAlert tone="error">{copy.statusError}</AuthAlert>
            <button type="button" className="account-button account-button--secondary" onClick={() => void loadMfaStatus()}>{messages.common.retry}</button>
          </div>
        ) : (
          <div className="account-dialog-alert">
            <AuthAlert tone="info">{copy.disabled}</AuthAlert>
            <Link to="/account/security/two-factor/setup" className="account-button account-button--primary">{copy.enable}</Link>
          </div>
        )}
      </AccountDialog>
    </main>
  );
}
