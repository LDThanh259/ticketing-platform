import { useCallback, useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Ban, Building2, CircleAlert, CirclePlus, Loader2, Pencil, Users } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { DataState, StatusBadge } from '../ui';

type Org = {
  id: string;
  legalName: string;
  displayName: string;
  status: string;
  version: number;
  slug?: string | null;
};
type Candidate = { id: string; email?: string; displayName?: string; status: string };
type OrganizationForm = {
  legalName: string;
  displayName: string;
  slug: string;
  ownerUserId: string;
};

const emptyForm: OrganizationForm = { legalName: '', displayName: '', slug: '', ownerUserId: '' };

/** Người dùng yêu cầu giảm chuyển động thì cuộn tức thì, không cuộn mượt. */
function prefersReducedMotion(): boolean {
  return (
    typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches
  );
}

/**
 * Trạng thái tổ chức quy về một dạng duy nhất. API có thể trả `Active` viết
 * hoa, nên phải lowercase một lần rồi mới so sánh và render — nếu không, cùng
 * một bản ghi vừa được đếm là đang hoạt động vừa hiện ra chữ "Active".
 */
function orgStatusMeta(status: string | null | undefined): {
  tone: 'success' | 'warning' | 'neutral';
  label: string;
} {
  const raw = String(status ?? '').trim();
  switch (raw.toLowerCase()) {
    case 'active':
      return { tone: 'success', label: 'Đang hoạt động' };
    case 'suspended':
      return { tone: 'warning', label: 'Tạm đình chỉ' };
    case 'inactive':
      return { tone: 'warning', label: 'Chưa kích hoạt' };
    default:
      // Ô trạng thái không bao giờ rỗng: giá trị lạ vẫn phải đọc được.
      return { tone: 'neutral', label: raw || 'Không rõ' };
  }
}

export function OrganizationManagementPage() {
  const confirm = useConfirm();
  const { hasPermission } = useAuth();
  const canManage = hasPermission('identity.organizations.manage.global');
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [owners, setOwners] = useState<Candidate[]>([]);
  const [selected, setSelected] = useState<Org | null>(null);
  const [form, setForm] = useState<OrganizationForm>(emptyForm);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);
  /** Chỉ bật ở lần tải đầu: các lần tải lại sau khi lưu giữ nguyên bảng. */
  const [loading, setLoading] = useState(true);
  const formPanelRef = useRef<HTMLDivElement>(null);
  const legalNameRef = useRef<HTMLInputElement>(null);

  const fail = useCallback((e: unknown) => setError(e instanceof Error ? e.message : 'Yêu cầu API thất bại'), []);
  const load = useCallback(async () => {
    try {
      setError('');
      setOrgs(await apiFetch<Org[]>('/api/v1/identity/organizations'));
      if (canManage)
        setOwners(await apiFetch<Candidate[]>('/api/v1/identity/organizations/owner-candidates'));
    } catch (e) {
      fail(e);
    } finally {
      setLoading(false);
    }
  }, [canManage, fail]);

  useEffect(() => {
    void load();
  }, [load]);

  const edit = (org: Org | null) => {
    setSelected(org);
    setForm(
      org
        ? {
            legalName: org.legalName,
            displayName: org.displayName,
            slug: org.slug ?? '',
            ownerUserId: '',
          }
        : emptyForm
    );
    setError('');
    if (!org) return;
    // Form nằm dưới danh sách: cuộn tới và chuyển focus vào ô đầu tiên, thay vì
    // để nút "Sửa" giữ focus trên một hàng đã ra khỏi khung nhìn.
    window.requestAnimationFrame(() => {
      formPanelRef.current?.scrollIntoView?.({
        behavior: prefersReducedMotion() ? 'auto' : 'smooth',
        block: 'start',
      });
      legalNameRef.current?.focus({ preventScroll: true });
    });
  };

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!canManage) return;
    setSaving(true);
    try {
      const body = {
        legalName: form.legalName,
        displayName: form.displayName,
        slug: form.slug || null,
        ...(selected
          ? { expectedVersion: selected.version }
          : { ownerUserId: form.ownerUserId }),
      };
      await apiFetch<Org>(
        selected
          ? `/api/v1/identity/organizations/${selected.id}`
          : '/api/v1/identity/organizations',
        {
          method: selected ? 'PATCH' : 'POST',
          body: JSON.stringify(body),
        }
      );
      edit(null);
      await load();
    } catch (e) {
      fail(e);
    } finally {
      setSaving(false);
    }
  };

  const disable = async (org: Org) => {
    if (!canManage || !(await confirm({
      title: 'Vô hiệu hóa tổ chức?',
      description: `Tổ chức “${org.displayName}” sẽ không còn hoạt động cho đến khi được kích hoạt lại.`,
      confirmLabel: 'Vô hiệu hóa',
      tone: 'danger',
    }))) return;
    try {
      await apiFetch(`/api/v1/identity/organizations/${org.id}/disable`, {
        method: 'POST',
        body: JSON.stringify({ expectedVersion: org.version }),
      });
      await load();
    } catch (e) {
      fail(e);
    }
  };

  const activeCount = orgs.filter((org) => String(org.status ?? '').toLowerCase() === 'active').length;
  const inactiveCount = orgs.length - activeCount;
  // Tải lỗi + không có dòng nào: bảng nhường chỗ cho trạng thái lỗi, và chỉ
  // banner ở trên ẩn đi để trên trang không có hai role="alert" cùng lúc.
  const listFailed = !loading && orgs.length === 0 && !!error;

  return (
    <section className="t-stack" aria-labelledby="organizations-title">
      <div className="page-header">
        <div>
          <h2 id="organizations-title" className="page-title">
            Tổ chức
          </h2>
          <p className="page-subtitle">
            Quản lý thông tin pháp lý, trạng thái và người sở hữu tổ chức.
          </p>
        </div>
        {canManage && (
          <button className="btn btn-primary" type="button" onClick={() => edit(null)}>
            <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức
          </button>
        )}
      </div>

      {error && !listFailed && (
        <div role="alert" className="ui-error-banner">
          {error}
        </div>
      )}

      <div className="t-kpis" aria-label="Thống kê tổ chức">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng tổ chức</span>
          <strong className="t-kpi-v">{orgs.length.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Trong hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang hoạt động</span>
          <strong className="t-kpi-v">{activeCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Có thể vận hành</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Khác</span>
          <strong className="t-kpi-v">{inactiveCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Đã ngừng hoặc chờ kích hoạt</span>
        </div>
      </div>

      {/* TODO: danh sách chưa có tìm kiếm, lọc theo trạng thái, sắp xếp và phân
          trang — hiện render toàn bộ bản ghi trong một bảng. */}
      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Danh sách tổ chức</div>
            <div className="t-panel-x">
              {loading
                ? 'Đang tải danh sách…'
                : `${orgs.length.toLocaleString('vi-VN')} tổ chức · chọn chỉnh sửa để cập nhật thông tin.`}
            </div>
          </div>
          <span className="t-ic-wrap">
            <Building2 className="t-ic t-ic-s" aria-hidden="true" /> Danh mục
          </span>
        </div>
        {loading ? (
          <DataState
            tone="loading"
            title="Đang tải danh sách tổ chức…"
            icon={<Loader2 className="t-ic t-ic-s t-spin" aria-hidden="true" />}
          />
        ) : listFailed ? (
          <DataState
            tone="error"
            title="Không tải được danh sách tổ chức"
            description={error}
            icon={<CircleAlert className="t-ic" aria-hidden="true" />}
            action={
              <button className="btn btn-secondary btn-sm" type="button" onClick={() => void load()}>
                Thử lại
              </button>
            }
          />
        ) : orgs.length === 0 ? (
          <DataState
            tone="empty"
            title="Chưa có tổ chức"
            description="Tạo tổ chức để bắt đầu quản lý thành viên và vai trò."
            icon={<Users className="t-ic" aria-hidden="true" />}
            action={
              canManage ? (
                <button className="btn btn-secondary btn-sm" type="button" onClick={() => edit(null)}>
                  <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức đầu tiên
                </button>
              ) : undefined
            }
          />
        ) : (
          <div className="t-tbl-wrap">
            <table className="t-tbl">
              <thead>
                <tr>
                  <th scope="col">Tên hiển thị</th>
                  <th scope="col">Tên pháp lý</th>
                  <th scope="col">Slug</th>
                  <th scope="col">Trạng thái</th>
                  {canManage && <th scope="col">Thao tác</th>}
                </tr>
              </thead>
              <tbody>
                {orgs.map((org) => {
                  const status = orgStatusMeta(org.status);
                  return (
                    <tr key={org.id}>
                      <td className="t-org-name">{org.displayName}</td>
                      <td>{org.legalName}</td>
                      <td>
                        <code className="t-code-muted">{org.slug || '—'}</code>
                      </td>
                      <td>
                        <StatusBadge tone={status.tone}>{status.label}</StatusBadge>
                      </td>
                      {canManage && (
                        <td>
                          <div className="t-panel-actions">
                            <button className="btn btn-secondary btn-sm" onClick={() => edit(org)}>
                              <Pencil className="t-ic t-ic-s" aria-hidden="true" /> Sửa
                            </button>
                            {org.status === 'active' && (
                              <button className="btn btn-ghost btn-sm" onClick={() => disable(org)}>
                                <Ban className="t-ic t-ic-s" aria-hidden="true" /> Ngừng
                              </button>
                            )}
                          </div>
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {canManage && (
        <div className="t-panel" ref={formPanelRef}>
          <div className="t-panel-hd">
            <div>
              <div className="t-panel-t">
                {selected ? `Chỉnh sửa · ${selected.displayName}` : 'Tạo tổ chức'}
              </div>
              <div className="t-panel-x">
                Tên hiển thị xuất hiện trong hệ thống; slug có thể để trống.
              </div>
            </div>
            {selected && (
              <button className="btn btn-ghost btn-sm" type="button" onClick={() => edit(null)}>
                Hủy chỉnh sửa
              </button>
            )}
          </div>
          <div className="t-panel-bd">
            <form onSubmit={submit} className="t-org-form">
              <div className="form-group">
                <label className="form-label" htmlFor="org-legal-name">
                  Tên pháp lý
                </label>
                <input
                  id="org-legal-name"
                  className="form-input"
                  ref={legalNameRef}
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
              {!selected && (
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
                {/* Nút phụ: form nằm ngay dưới danh sách, nên chỉ header mới là
                    hành động chính của trang. */}
                <button className="btn btn-secondary" disabled={saving}>
                  {saving ? 'Đang lưu...' : selected ? 'Lưu thay đổi' : 'Tạo tổ chức'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </section>
  );
}