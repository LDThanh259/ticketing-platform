import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Check } from 'lucide-react';
import { QRCodeSVG } from 'qrcode.react';
import { useAuth } from '../shared/auth';
import { useToast } from '../components/ui/Toast';
import { useConfirm } from '../components/ui/ConfirmDialog';
import { AuthAlert } from './AuthForm';
import { getMfaStatus, mfaConfirm, mfaSetup } from './accountApi';
import type { MfaSetupResult } from './accountApi';
import { useAccountLanguage } from './AccountSettingsContext';
import { useAccountNavigationWarning } from './useAccountNavigationWarning';

export function TwoFactorSetupPage() {
  const navigate = useNavigate();
  const toast = useToast();
  const confirm = useConfirm();
  const { isAuthenticated, session } = useAuth();
  const { messages } = useAccountLanguage();
  const copy = messages.setup;
  const [step, setStep] = useState(1);
  const [loadingStatus, setLoadingStatus] = useState(true);
  const [statusError, setStatusError] = useState(false);
  const [setup, setSetup] = useState<MfaSetupResult | null>(null);
  const [code, setCode] = useState('');
  const [recoveryCodes, setRecoveryCodes] = useState<string[]>([]);
  const [codesAcknowledged, setCodesAcknowledged] = useState(false);
  const [closeBlocked, setCloseBlocked] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [copied, setCopied] = useState<'key' | 'codes' | null>(null);
  const lockedOnCodes = recoveryCodes.length > 0 && !codesAcknowledged;
  useAccountNavigationWarning(
    step > 1 || recoveryCodes.length > 0,
    copy.leaveWarning,
    { blockNavigation: lockedOnCodes, onBlocked: () => setCloseBlocked(true) }
  );

  const checkStatus = async () => {
    setLoadingStatus(true);
    setStatusError(false);
    try {
      const status = await getMfaStatus();
      if (status.enabled) navigate('/account/security', { replace: true });
    } catch {
      setStatusError(true);
    } finally {
      setLoadingStatus(false);
    }
  };

  useEffect(() => {
    if (!isAuthenticated || !session?.subject) return;
    void checkStatus();
    // Direct URL entry should only check status once.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isAuthenticated, session?.subject]);

  const startSetup = async () => {
    if (busy || loadingStatus || statusError) return;
    setBusy(true);
    setError('');
    try {
      const result = await mfaSetup();
      setSetup(result);
      setStep(2);
    } catch {
      setError(copy.setupError);
    } finally {
      setBusy(false);
    }
  };

  const verifyCode = async (event: FormEvent) => {
    event.preventDefault();
    if (busy || !/^\d{6}$/.test(code)) return;
    setBusy(true);
    setError('');
    try {
      const result = await mfaConfirm(code);
      setRecoveryCodes(result.recoveryCodes);
      setCodesAcknowledged(false);
      setCloseBlocked(false);
      setCopied(null);
      setStep(3);
    } catch {
      setError(copy.confirmError);
    } finally {
      setBusy(false);
    }
  };

  const goBack = async () => {
    if (lockedOnCodes) {
      setCloseBlocked(true);
      return;
    }
    if (step === 2 && !(await confirm({
      title: 'Rời bước thiết lập xác thực hai lớp?',
      description: copy.leaveWarning,
      confirmLabel: 'Rời bước thiết lập',
      cancelLabel: 'Tiếp tục thiết lập',
      tone: 'danger',
    }))) return;
    if (step === 2) {
      setStep(1);
      setSetup(null);
      setCode('');
      setError('');
      return;
    }
    navigate('/account/security');
  };

  const copyValue = async (value: string, kind: 'key' | 'codes') => {
    try {
      await navigator.clipboard.writeText(value);
      setCopied(kind);
    } catch {
      setError(messages.mfa.copyError);
    }
  };

  const downloadCodes = () => {
    const file = new Blob([recoveryCodes.join('\n')], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(file);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'ticketbox-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  };

  const finish = () => {
    if (!codesAcknowledged) return;
    setRecoveryCodes([]);
    toast.success(messages.mfa.enabledToast);
    navigate('/account/security', { replace: true });
  };

  if (loadingStatus) {
    return <main className="account-setup-page"><p role="status" className="account-setup-loading">{messages.common.loading}</p></main>;
  }

  if (statusError) {
    return (
      <main className="account-setup-page">
        <section className="account-setup-card">
          <AuthAlert tone="error">{messages.security.statusError}</AuthAlert>
          <button type="button" className="account-button account-button--secondary" onClick={() => void checkStatus()}>{messages.common.retry}</button>
        </section>
      </main>
    );
  }

  const stepLabels = [copy.step1, copy.step2, copy.step3];

  return (
    <main className="account-setup-page" aria-labelledby="two-factor-setup-title">
      <div className="account-setup-header">
        <Link to="/account/security" className="account-setup-back">{copy.backToSecurity}</Link>
        <span className="account-eyebrow">{copy.eyebrow}</span>
        <h1 id="two-factor-setup-title">{copy.title}</h1>
      </div>

      <ol className="account-setup-stepper" aria-label={copy.title}>
        {stepLabels.map((label, index) => (
          <li key={label} className={step === index + 1 ? 'is-current' : step > index + 1 ? 'is-complete' : ''} aria-current={step === index + 1 ? 'step' : undefined}>
            <span className="account-setup-step-number">{step > index + 1 ? <Check aria-hidden="true" size={15} /> : index + 1}</span>
            <span>{label}</span>
          </li>
        ))}
      </ol>

      <section className="account-setup-card">
        {error ? <AuthAlert tone="error">{error}</AuthAlert> : null}

        {step === 1 ? (
          <div className="account-setup-step-content">
            <h2>{copy.installTitle}</h2>
            <p>{copy.installDescription}</p>
            <button type="button" className="account-button account-button--primary account-setup-primary" disabled={busy} onClick={() => void startSetup()}>
              {busy ? messages.common.loading : copy.continue}
            </button>
          </div>
        ) : null}

        {step === 2 && setup ? (
          <div className="account-setup-step-content">
            <h2>{copy.scanTitle}</h2>
            <p>{copy.scanDescription}</p>
            <div className="account-setup-qr-frame">
              <QRCodeSVG value={setup.authenticatorUri} size={192} level="M" includeMargin title={copy.scanTitle} />
            </div>
            <div className="account-setup-manual-key">
              <span>{copy.manualKey}</span>
              <code>{setup.sharedKey}</code>
              <button type="button" className="account-button account-button--secondary" onClick={() => void copyValue(setup.sharedKey, 'key')}>
                {copied === 'key' ? messages.common.copied : messages.common.copy}
              </button>
            </div>
            <form className="account-setup-code-form" onSubmit={verifyCode} noValidate>
              <div className="account-form-field">
                <label htmlFor="two-factor-code">{copy.code}</label>
                <input id="two-factor-code" inputMode="numeric" autoComplete="one-time-code" pattern="[0-9]{6}" maxLength={6} value={code} onChange={(event) => setCode(event.target.value.replace(/\D/g, '').slice(0, 6))} aria-describedby="two-factor-code-help" />
                <small id="two-factor-code-help">{copy.codeHint}</small>
              </div>
              <div className="account-setup-actions">
                <button type="button" className="account-button account-button--ghost" onClick={goBack}>{messages.common.back}</button>
                <button type="submit" className="account-button account-button--primary" disabled={busy || !/^\d{6}$/.test(code)} aria-busy={busy}>
                  {busy ? copy.verifying : copy.verify}
                </button>
              </div>
            </form>
          </div>
        ) : null}

        {step === 3 ? (
          <div className="account-setup-step-content" aria-live="polite">
            <h2>{copy.codesTitle}</h2>
            <p>{copy.codesDescription}</p>
            <ol className="account-recovery-codes account-setup-recovery-codes">
              {recoveryCodes.map((recoveryCode) => <li key={recoveryCode}><code>{recoveryCode}</code></li>)}
            </ol>
            <div className="account-recovery-actions">
              <button type="button" className="account-button account-button--secondary" onClick={() => void copyValue(recoveryCodes.join('\n'), 'codes')}>
                {copied === 'codes' ? messages.common.copied : messages.mfa.copyCodes}
              </button>
              <button type="button" className="account-button account-button--secondary" onClick={downloadCodes}>
                {messages.mfa.downloadCodes}
              </button>
            </div>
            <label className="account-checkbox-row">
              <input type="checkbox" checked={codesAcknowledged} onChange={(event) => setCodesAcknowledged(event.target.checked)} />
              <span>{messages.mfa.savedCheck}</span>
            </label>
            {closeBlocked ? <AuthAlert tone="warning">{messages.mfa.closeBlocked}</AuthAlert> : null}
            <button type="button" className="account-button account-button--primary account-setup-primary" disabled={!codesAcknowledged} onClick={finish}>{copy.finish}</button>
          </div>
        ) : null}
      </section>
    </main>
  );
}
