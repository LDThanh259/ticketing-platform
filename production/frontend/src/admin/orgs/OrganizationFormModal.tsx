import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { X } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';

/** Bản ghi tổ chức cần sửa; `null` = tạo mới. */
export type EditableOrg = {
  id: string;
  version: number;
  legalName: string;
  displayName: string;
  slug?: string | null;
};

type OwnerOption = { id: string; email?: string; displayName?: string };

type OrganizationFormModalProps = {
  org: EditableOrg | null;
  owners: OwnerOption[];
  onClose: () => void;
  /** Lưu xong: tải lại danh sách rồi đóng modal. */
  onSaved: () => void | Promise<void>;
};

const emptyForm = { legalName: '', displayName: '', slug: '', ownerUserId: '' };

/**
 * Modal tạo/sửa tổ chức. Tách khỏi trang để danh sách không còn một panel form
 * dài ở cuối — form chỉ xuất hiện khi người dùng bấm "Tạo tổ chức" hoặc "Sửa".
 */
export default function OrganizationFormModal({
  org,
  owners,
  onClose,
  onSaved,
}: OrganizationFormModalProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [form, setForm] = useState(() =>
    org
      ? {
          legalName: org.legalName,
          displayName: org.displayName,
          slug: org.slug ?? '',
          ownerUserId: '',
        }
      : emptyForm
  );
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const editing = !!org;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    // jsdom không có showModal; guard để test chạy được, trình duyệt thật luôn có.
    if (typeof dialog.showModal === 'function' && !dialog.open) dialog.showModal();
    return () => {
      if (dialog.open) dialog.close();
    };
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    setSaving(true);
    setError('');
    try {
      const body = {
        legalName: form.legalName,
        displayName: form.displayName,
        slug: form.slug || null,
        ...(editing ? { expectedVersion: org.version } : { ownerUserId: form.ownerUserId }),
      };
      await apiFetch(
        editing ? `/api/v1/identity/organizations/${org.id}` : '/api/v1/identity/organizations',
        { method: editing ? 'PATCH' : 'POST', body: JSON.stringify(body) }
      );
      await onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Yêu cầu API thất bại');
    } finally {
      setSaving(false);
    }
  };

  return (
    <dialog
      ref={dialogRef}
      aria-labelledby="org-form-title"
      onCancel={(event) => {
        event.preventDefault();
        if (!saving) onClose();
      }}
      onClick={(event) => {
        if (event.target === event.currentTarget && !saving) onClose();
      }}
      className="pen-org-dialog m-auto max-h-[90dvh] w-11/12 max-w-lg overflow-y-auto rounded-2xl border border-border bg-surface p-0 text-ink shadow-2xl backdrop:bg-black/70 backdrop:backdrop-blur-sm"
    >
      <div className="flex items-start justify-between gap-4 border-b border-border px-5 py-4">
        <div>
          <h3 id="org-form-title" className="text-base font-bold text-ink">
            {editing ? `Chỉnh sửa · ${org.displayName}` : 'Tạo tổ chức'}
          </h3>
          <p className="mt-1 text-xs text-muted">
            Tên hiển thị xuất hiện trong hệ thống; slug có thể để trống.
          </p>
        </div>
        <button
          type="button"
          aria-label="Đóng cửa sổ tổ chức"
          onClick={onClose}
          disabled={saving}
          className="grid h-9 w-9 shrink-0 place-items-center rounded-lg text-muted transition hover:bg-white/5 hover:text-ink disabled:opacity-50"
        >
          <X aria-hidden="true" className="h-4 w-4" />
        </button>
      </div>

      <form onSubmit={submit} className="t-org-form p-5">
        {error && (
          <div
            role="alert"
            className="rounded-lg border border-red-500/30 bg-red-500/10 px-3 py-2 text-xs text-red-200 [grid-column:1/-1]"
          >
            {error}
          </div>
        )}

        <div className="form-group">
          <label className="form-label" htmlFor="org-legal-name">
            Tên pháp lý
          </label>
          <input
            id="org-legal-name"
            className="form-input"
            autoFocus
            required
            value={form.legalName}
            onChange={(event) => setForm({ ...form, legalName: event.target.value })}
          />
        </div>

        <div className="form-group">
          <label className="form-label" htmlFor="org-display-name">
            Tên hiển thị
          </label>
          <input
            id="org-display-name"
            className="form-input"
            required
            value={form.displayName}
            onChange={(event) => setForm({ ...form, displayName: event.target.value })}
          />
        </div>

        <div className="form-group">
          <label className="form-label" htmlFor="org-slug">
            Slug <span className="t-hint">(không bắt buộc)</span>
          </label>
          <input
            id="org-slug"
            className="form-input"
            value={form.slug}
            onChange={(event) => setForm({ ...form, slug: event.target.value })}
            placeholder="ten-to-chuc"
          />
        </div>

        {!editing && (
          <div className="form-group">
            <label className="form-label" htmlFor="org-owner">
              Người sở hữu
            </label>
            <select
              id="org-owner"
              className="form-select"
              required
              value={form.ownerUserId}
              onChange={(event) => setForm({ ...form, ownerUserId: event.target.value })}
            >
              <option value="">Chọn owner đầu tiên</option>
              {owners.map((owner) => (
                <option key={owner.id} value={owner.id}>
                  {owner.displayName || owner.email || owner.id}
                </option>
              ))}
            </select>
          </div>
        )}

        <div className="t-org-form-actions">
          <button type="button" className="btn btn-secondary" onClick={onClose} disabled={saving}>
            Hủy
          </button>
          <button type="submit" className="btn btn-primary" disabled={saving}>
            {saving ? 'Đang lưu...' : editing ? 'Lưu thay đổi' : 'Tạo tổ chức'}
          </button>
        </div>
      </form>
    </dialog>
  );
}
