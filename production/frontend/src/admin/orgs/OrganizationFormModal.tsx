import { useState } from 'react';
import type { FormEvent } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { Modal } from '../ui';
import { AdminButton, AdminTextField } from '../ui/arc';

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
    <Modal
      open
      onClose={() => {
        if (!saving) onClose();
      }}
      title={editing ? `Chỉnh sửa · ${org.displayName}` : 'Tạo tổ chức'}
      description="Tên hiển thị xuất hiện trong hệ thống; slug có thể để trống."
      size="form"
      initialFocus="#org-legal-name"
    >
      <form onSubmit={submit} className="t-org-form">
        {error && (
          <div role="alert" className="ui-error-banner ws-org-form-error">
            {error}
          </div>
        )}

        <AdminTextField
          id="org-legal-name"
          label="Tên pháp lý"
          required
          value={form.legalName}
          onChange={(event) => setForm({ ...form, legalName: event.target.value })}
        />

        <AdminTextField
          id="org-display-name"
          label="Tên hiển thị"
          required
          value={form.displayName}
          onChange={(event) => setForm({ ...form, displayName: event.target.value })}
        />

        <AdminTextField
          id="org-slug"
          label="Slug (không bắt buộc)"
          value={form.slug}
          onChange={(event) => setForm({ ...form, slug: event.target.value })}
          placeholder="ten-to-chuc"
        />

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
          <AdminButton type="button" variant="secondary" onClick={onClose} disabled={saving}>
            Hủy
          </AdminButton>
          <AdminButton type="submit" variant="primary" loading={saving}>
            {saving ? 'Đang lưu...' : editing ? 'Lưu thay đổi' : 'Tạo tổ chức'}
          </AdminButton>
        </div>
      </form>
    </Modal>
  );
}
