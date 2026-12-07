import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import { useToast } from '../components/ui/Toast';
import { AuthAlert } from './AuthForm';
import { getAccountProfile, updateAccountProfile } from './accountApi';
import type { AccountProfile } from './accountApi';
import { useAccountLanguage } from './AccountSettingsContext';
import { useAccountNavigationWarning } from './useAccountNavigationWarning';

export function AccountProfilePage({ embedded = false }: { embedded?: boolean } = {}) {
  const { session, isAuthenticated } = useAuth();
  const toast = useToast();
  const { messages } = useAccountLanguage();
  const copy = messages.profile;
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [draft, setDraft] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [loadError, setLoadError] = useState(false);
  const [fieldError, setFieldError] = useState('');
  const [saveError, setSaveError] = useState('');
  const rawSessionName = session?.userName?.trim() ?? '';
  const sessionName = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(rawSessionName)
    ? ''
    : rawSessionName;
  const originalName = profile?.displayName?.trim() || sessionName;
  const displayName = profile?.displayName?.trim() || sessionName || copy.fallbackName;
  const dirty = profile !== null && draft.trim() !== originalName;
  const initials = useMemo(
    () =>
      displayName
        .split(/[\s@._-]+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((part) => part[0])
        .join('')
        .toUpperCase() || 'T',
    [displayName]
  );
  useAccountNavigationWarning(dirty, messages.common.unsaved);

  const loadProfile = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setLoadError(false);
      try {
        const value = await getAccountProfile(signal);
        if (signal?.aborted) return;
        setProfile(value);
        setDraft(value.displayName?.trim() || sessionName);
      } catch {
        if (!signal?.aborted) setLoadError(true);
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [sessionName]
  );

  useEffect(() => {
    if (!isAuthenticated || !session?.subject) return;
    const controller = new AbortController();
    void loadProfile(controller.signal);
    return () => controller.abort();
  }, [isAuthenticated, session?.subject, loadProfile]);

  const validate = (value: string) => {
    const trimmed = value.trim();
    if (trimmed.length < 2) return copy.nameRequired;
    if (trimmed.length > 50) return copy.nameTooLong;
    return '';
  };

  const handleSave = async (event: FormEvent) => {
    event.preventDefault();
    if (!profile || saving || !dirty) return;
    const error = validate(draft);
    setFieldError(error);
    setSaveError('');
    if (error) {
      document.getElementById('account-display-name')?.focus();
      return;
    }

    setSaving(true);
    try {
      const updated = await updateAccountProfile({
        displayName: draft.trim(),
        rowVersion: profile.rowVersion,
      });
      setProfile(updated);
      setDraft(updated.displayName?.trim() ?? '');
      setFieldError('');
      window.dispatchEvent(
        new CustomEvent('ticketing:account-profile-updated', {
          detail: { displayName: updated.displayName ?? '' },
        })
      );
      toast.success(copy.saveSuccess);
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) setSaveError(copy.conflict);
      else setSaveError(copy.saveError);
      toast.error(
        error instanceof ApiError && error.status === 409 ? copy.conflict : copy.saveError
      );
    } finally {
      setSaving(false);
    }
  };

  const handleCancel = () => {
    setDraft(originalName);
    setFieldError('');
    setSaveError('');
  };

  const Root = embedded ? 'section' : 'main';
  return (
    <Root
      className="account-settings-page account-profile-page"
      aria-labelledby="account-profile-title"
    >
      <header className="account-page-heading">
        <span className="account-eyebrow">{copy.eyebrow}</span>
        <h1 id="account-profile-title">{embedded ? 'Hồ sơ quản trị' : copy.title}</h1>
        <p>{embedded ? 'Thông tin của tài khoản đang đăng nhập.' : copy.description}</p>
      </header>

      {loadError ? (
        <div className="account-profile-load-error">
          <AuthAlert tone="error">{copy.loadError}</AuthAlert>
          <button
            type="button"
            className="account-button account-button--secondary"
            disabled={loading}
            onClick={() => void loadProfile()}
          >
            {loading ? messages.common.loading : messages.common.retry}
          </button>
        </div>
      ) : null}

      <section
        className="account-surface account-profile-card"
        aria-labelledby="account-profile-details-title"
      >
        <div className="account-profile-identity">
          <div className="account-avatar" aria-hidden="true">
            {initials}
          </div>
          <div className="account-profile-identity-copy">
            <p className="account-overline">{copy.accountType}</p>
            <h2>{loading ? messages.common.loading : displayName}</h2>
          </div>
          <div className="account-avatar-action" title={copy.avatarSoon}>
            <button
              type="button"
              className="account-button account-button--ghost"
              disabled
              aria-describedby="account-avatar-help"
            >
              {copy.changeAvatar}
            </button>
            <span id="account-avatar-help">{copy.avatarSoon}</span>
          </div>
        </div>

        <form className="account-profile-form" onSubmit={handleSave} noValidate>
          <div className="account-section-heading">
            <h2 id="account-profile-details-title">{copy.detailsTitle}</h2>
          </div>

          {saveError ? <AuthAlert tone="error">{saveError}</AuthAlert> : null}

          <div className="account-form-field">
            <label htmlFor="account-display-name">
              {copy.name}
              {embedded && <span aria-hidden="true"> *</span>}
            </label>
            <input
              id="account-display-name"
              autoComplete="name"
              value={draft}
              maxLength={50}
              minLength={2}
              required
              disabled={loading || loadError || saving}
              aria-invalid={fieldError ? true : undefined}
              aria-describedby={
                fieldError ? 'account-display-name-error' : 'account-display-name-help'
              }
              onChange={(event) => {
                setDraft(event.target.value);
                if (fieldError) setFieldError(validate(event.target.value));
                setSaveError('');
              }}
            />
            <small id="account-display-name-help">{copy.nameHint}</small>
            {fieldError ? (
              <small id="account-display-name-error" className="account-field-error" role="alert">
                {fieldError}
              </small>
            ) : null}
          </div>

          <div className="account-form-field">
            <label htmlFor="account-email">{copy.email}</label>
            <input
              id="account-email"
              type="email"
              autoComplete="email"
              readOnly
              value={
                profile?.email ??
                (loading
                  ? messages.common.loading
                  : loadError
                    ? copy.emailLoadError
                    : copy.emailUnavailable)
              }
              aria-describedby="account-email-help"
            />
            <small id="account-email-help">{copy.emailHint}</small>
          </div>

          {profile && (dirty || embedded) ? (
            <div className="account-save-bar" role="region" aria-label={messages.common.save}>
              <button
                type="button"
                className="account-button account-button--ghost"
                disabled={saving}
                onClick={handleCancel}
              >
                {messages.profile.discard}
              </button>
              <button
                type="submit"
                className="account-button account-button--primary"
                disabled={saving || !dirty || !!validate(draft)}
                aria-busy={saving}
              >
                {saving ? messages.common.saving : messages.common.save}
              </button>
            </div>
          ) : null}
        </form>
      </section>
    </Root>
  );
}
