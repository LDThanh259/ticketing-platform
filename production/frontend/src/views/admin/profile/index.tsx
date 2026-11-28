import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { CircleAlert, Info } from 'lucide-react';
import { useAuth } from '../../../shared/auth';
import { useToast } from '../../../components/ui/Toast';
import { DataState, PageHeader, StatusBadge } from '../../../admin/ui';
import {
  getAccountProfile,
  updateAccountProfile,
  type AccountProfile,
} from '../../../auth/accountApi';

export default function Profile() {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const toast = useToast();
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [draft, setDraft] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [saveError, setSaveError] = useState('');

  const sessionName = session?.userName?.trim() ?? '';
  const displayName = profile?.displayName?.trim() || sessionName || 'Quản trị viên';
  const email = profile?.email ?? session?.email ?? '';
  const dirty = profile !== null && draft.trim() !== (profile.displayName?.trim() ?? '');
  const initials = useMemo(
    () =>
      displayName
        .split(/[\s@._-]+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((part) => part[0])
        .join('')
        .toUpperCase() || 'A',
    [displayName]
  );

  const loadProfile = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError('');
      try {
        const value = await getAccountProfile(signal);
        if (signal?.aborted) return;
        setProfile(value);
        setDraft(value.displayName?.trim() || sessionName);
      } catch (loadError) {
        if (!signal?.aborted)
          setError(loadError instanceof Error ? loadError.message : 'Không tải được hồ sơ.');
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [sessionName]
  );

  useEffect(() => {
    const controller = new AbortController();
    void loadProfile(controller.signal);
    return () => controller.abort();
  }, [loadProfile]);

  const handleSave = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const nextName = draft.trim();
    if (!profile || saving || !dirty) return;
    if (nextName.length < 2 || nextName.length > 50) {
      setSaveError('Tên hiển thị cần có từ 2 đến 50 ký tự.');
      return;
    }

    setSaving(true);
    setSaveError('');
    try {
      const updated = await updateAccountProfile({
        displayName: nextName,
        rowVersion: profile.rowVersion,
      });
      setProfile(updated);
      setDraft(updated.displayName?.trim() ?? '');
      toast.success('Đã lưu hồ sơ.');
    } catch (saveFailure) {
      const message = saveFailure instanceof Error ? saveFailure.message : 'Không thể lưu hồ sơ.';
      setSaveError(message);
      toast.error('Không thể lưu hồ sơ. Hãy thử lại.');
    } finally {
      setSaving(false);
    }
  };

  const handleLogout = async () => {
    if (await logout()) navigate('/');
  };

  return (
    <section className="t-stack profile-admin-page" aria-labelledby="admin-profile-title">
      <PageHeader
        eyebrow="Tài khoản"
        title={<span id="admin-profile-title">Hồ sơ quản trị</span>}
        description="Thông tin của tài khoản đang đăng nhập."
      />

      <section className="profile-identity-card" aria-label="Tài khoản quản trị">
        <div className="profile-identity-avatar" aria-hidden="true">
          {initials}
        </div>
        <div className="profile-identity-copy">
          <h2>{loading ? 'Đang tải hồ sơ…' : displayName}</h2>
          <p>{email || 'Chưa có email tài khoản'}</p>
          <StatusBadge tone="info">Quản trị viên</StatusBadge>
        </div>
      </section>

      {error ? (
        <div className="profile-load-error" role="alert">
          <DataState
            tone="error"
            title="Không tải được hồ sơ"
            description={error}
            icon={<CircleAlert aria-hidden="true" />}
            action={
              <button
                className="btn btn-secondary"
                type="button"
                disabled={loading}
                onClick={() => void loadProfile()}
              >
                {loading ? 'Đang tải…' : 'Thử lại'}
              </button>
            }
          />
        </div>
      ) : (
        <form className="profile-admin-form" onSubmit={handleSave}>
          <label className="profile-admin-field" htmlFor="admin-profile-display-name">
            <span>
              Tên hiển thị <b aria-hidden="true">*</b>
            </span>
            <input
              id="admin-profile-display-name"
              autoComplete="name"
              value={draft}
              maxLength={50}
              required
              disabled={loading || saving}
              onChange={(event) => {
                setDraft(event.target.value);
                setSaveError('');
              }}
            />
          </label>
          <label className="profile-admin-field" htmlFor="admin-profile-email">
            <span>Email đăng nhập · chỉ đọc</span>
            <input id="admin-profile-email" type="email" value={email} readOnly />
          </label>
          {saveError ? (
            <p className="profile-admin-error" role="alert">
              {saveError}
            </p>
          ) : null}
          <button
            className="btn btn-accent profile-admin-save"
            type="submit"
            disabled={loading || saving || !dirty}
            aria-busy={saving}
          >
            {saving ? 'Đang lưu…' : 'Lưu thay đổi'}
          </button>
        </form>
      )}

      <section className="profile-security-card" aria-labelledby="profile-security-title">
        <Info aria-hidden="true" />
        <div>
          <h2 id="profile-security-title">Bảo mật tài khoản</h2>
          <p>Quản lý mật khẩu, MFA và thiết bị đăng nhập.</p>
        </div>
      </section>
      <div className="profile-security-actions">
        <button
          className="btn btn-secondary"
          type="button"
          onClick={() => navigate('/account/security')}
        >
          Mở cài đặt bảo mật
        </button>
        <button
          className="btn btn-secondary profile-logout"
          type="button"
          onClick={() => void handleLogout()}
        >
          Đăng xuất
        </button>
      </div>
    </section>
  );
}
