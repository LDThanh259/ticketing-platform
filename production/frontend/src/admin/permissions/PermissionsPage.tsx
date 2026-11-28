import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { identityScopeLabel } from '../identityLabels';
import { DataState, Field, Modal, PageHeader, Pagination, StatusBadge, hintId } from '../ui';

export interface PermissionDto {
  id: string;
  key: string;
  module: string;
  scope: string;
  description?: string;
  createdAt: string;
  isBuiltIn?: boolean;
}

export function PermissionsPage() {
  const [permissions, setPermissions] = useState<PermissionDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [showCreateModal, setShowCreateModal] = useState(false);
  const [showEditModal, setShowEditModal] = useState(false);
  const [showDeleteModal, setShowDeleteModal] = useState(false);
  const [selectedPermission, setSelectedPermission] = useState<PermissionDto | null>(null);
  const [saving, setSaving] = useState(false);
  const savingRef = useRef(false);
  const [query, setQuery] = useState('');
  const [scopeFilter, setScopeFilter] = useState('all');
  const [moduleFilter, setModuleFilter] = useState('');
  const [page, setPage] = useState(1);

  const [key, setKey] = useState('');
  const [module, setModule] = useState('identity');
  const [scope, setScope] = useState('both');
  const [description, setDescription] = useState('');

  const loadPermissions = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setPermissions(await apiFetch<PermissionDto[]>('/api/v1/identity/permissions'));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load permissions');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPermissions();
  }, [loadPermissions]);

  /** Module đã có trong catalog — datalist để không gõ sai chính tả rồi sinh
   *  thêm một nhóm mới ở cây role × quyền. */
  const knownModules = useMemo(
    () =>
      [...new Set(permissions.map((permission) => permission.module))].sort((a, b) =>
        a.localeCompare(b)
      ),
    [permissions]
  );

  const permissionGroups = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    const groups = new Map<string, Map<string, PermissionDto[]>>();

    for (const permission of permissions) {
      if (scopeFilter !== 'all' && permission.scope !== scopeFilter) continue;
      if (moduleFilter && permission.module !== moduleFilter) continue;
      if (
        term &&
        ![
          permission.key,
          permission.module,
          permission.scope,
          permission.description,
          // Nhãn đã dịch hiển thị trong cây: gõ "tổ chức" phải ra kết quả.
          identityScopeLabel(permission.scope),
        ].some((value) => value?.toLocaleLowerCase('vi-VN').includes(term))
      )
        continue;

      const scopes = groups.get(permission.module) ?? new Map<string, PermissionDto[]>();
      const items = scopes.get(permission.scope) ?? [];
      items.push(permission);
      scopes.set(permission.scope, items);
      groups.set(permission.module, scopes);
    }

    return [...groups.entries()]
      .sort(([left], [right]) => left.localeCompare(right))
      .map(
        ([moduleName, scopes]) =>
          [
            moduleName,
            [...scopes.entries()]
              .sort(([left], [right]) => left.localeCompare(right))
              .map(
                ([scopeName, items]) =>
                  [
                    scopeName,
                    items.sort((left, right) => left.key.localeCompare(right.key)),
                  ] as const
              ),
          ] as const
      );
  }, [permissions, query, scopeFilter, moduleFilter]);

  /** Số quyền đang thấy sau khi lọc — `permissions.length` là tổng catalog,
   *  hiện cạnh một danh sách đã lọc thì hai con số chọi nhau. */
  const filteredCount = useMemo(
    () =>
      permissionGroups.reduce(
        (total, [, scopes]) =>
          total + scopes.reduce((scopeTotal, [, items]) => scopeTotal + items.length, 0),
        0
      ),
    [permissionGroups]
  );
  const filterActive = query.trim() !== '' || scopeFilter !== 'all' || moduleFilter !== '';
  const visible = permissionGroups.flatMap(([, groups]) => groups.flatMap(([, items]) => items));
  const currentPage = Math.min(page, Math.max(1, Math.ceil(visible.length / 10)));
  const [detail, setDetail] = useState<PermissionDto | null>(null);

  const handleCreate = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    try {
      await apiFetch('/api/v1/identity/permissions', {
        method: 'POST',
        body: JSON.stringify({ key, module, scope, description }),
      });
      setShowCreateModal(false);
      setKey('');
      setDescription('');
      setModule('identity');
      setScope('both');
      setError(null);
      await loadPermissions();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to create permission');
    }
  };

  const closeEdit = useCallback(() => {
    if (savingRef.current) return;
    setShowEditModal(false);
    setSelectedPermission(null);
    setError(null);
  }, []);

  const closeCreate = useCallback(() => {
    setShowCreateModal(false);
    setError(null);
  }, []);

  const closeDelete = useCallback(() => {
    if (savingRef.current) return;
    setShowDeleteModal(false);
    setSelectedPermission(null);
    setError(null);
  }, []);

  const openEdit = (permission: PermissionDto) => {
    setSelectedPermission(permission);
    setKey(permission.key);
    setModule(permission.module);
    setScope(permission.scope);
    setDescription(permission.description ?? '');
    setError(null);
    setShowEditModal(true);
  };

  const handleUpdate = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!selectedPermission) return;
    savingRef.current = true;
    setSaving(true);
    setError(null);
    try {
      await apiFetch(`/api/v1/identity/permissions/${selectedPermission.id}`, {
        method: 'PUT',
        body: JSON.stringify({ key, module, scope, description }),
      });
      setShowEditModal(false);
      setSelectedPermission(null);
      await loadPermissions();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không cập nhật được quyền');
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  const handleDelete = async () => {
    if (!selectedPermission || saving) return;
    savingRef.current = true;
    setSaving(true);
    setError(null);
    try {
      await apiFetch(`/api/v1/identity/permissions/${selectedPermission.id}`, { method: 'DELETE' });
      setShowDeleteModal(false);
      setSelectedPermission(null);
      await loadPermissions();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không xóa được quyền');
    } finally {
      savingRef.current = false;
      setSaving(false);
    }
  };

  return (
    <section className="t-stack">
      <PageHeader
        eyebrow="Danh tính"
        title="Danh mục quyền"
        description="Tra cứu đúng mã quyền và phạm vi áp dụng."
        actions={
          <>
            <button
              className="btn btn-secondary"
              type="button"
              onClick={() => void loadPermissions()}
              disabled={loading}
            >
              <RefreshCw
                className={['t-ic t-ic-s', loading ? 't-spin' : ''].filter(Boolean).join(' ')}
                aria-hidden="true"
              />
              {loading ? 'Đang tải…' : 'Làm mới'}
            </button>
            <button
              className="btn btn-accent"
              type="button"
              onClick={() => {
                setError(null);
                setShowCreateModal(true);
              }}
            >
              <Plus className="t-ic t-ic-s" aria-hidden="true" />
              Tạo quyền
            </button>
          </>
        }
      />

      {error && !showCreateModal && !showEditModal && !showDeleteModal && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-filters">
        <div className="t-fcell">
          <label className="t-lab" htmlFor="permission-search">
            Tìm quyền
          </label>
          <input
            id="permission-search"
            className="form-input"
            type="search"
            value={query}
            onChange={(event) => {
              setQuery(event.target.value);
              setPage(1);
            }}
            placeholder="Nhập key, module, scope hoặc mô tả…"
            autoComplete="off"
          />
        </div>
        <div className="t-fcell">
          <label className="t-lab" htmlFor="permission-scope-filter">
            Phạm vi
          </label>
          <select
            id="permission-scope-filter"
            className="form-select"
            value={scopeFilter}
            onChange={(event) => {
              setScopeFilter(event.target.value);
              setPage(1);
            }}
          >
            <option value="all">Mọi phạm vi</option>
            <option value="global">Toàn hệ thống</option>
            <option value="organization">Tổ chức</option>
            <option value="both">Toàn hệ thống và tổ chức</option>
          </select>
        </div>
        <label className="t-fcell">
          Mô-đun
          <select
            className="form-select"
            value={moduleFilter}
            onChange={(e) => {
              setModuleFilter(e.target.value);
              setPage(1);
            }}
          >
            <option value="">Mọi mô-đun</option>
            {knownModules.map((name) => (
              <option key={name}>{name}</option>
            ))}
          </select>
        </label>
        <div className="t-fcell t-fcell-act">
          <button
            className="btn btn-sm"
            type="button"
            disabled={!filterActive}
            onClick={() => {
              setQuery('');
              setScopeFilter('all');
              setModuleFilter('');
              setPage(1);
            }}
          >
            Xoá lọc
          </button>
        </div>
      </div>

      <section className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Danh mục quyền</h2>
            <p className="t-panel-x">{filteredCount} quyền · Tìm theo mô-đun, phạm vi hoặc mã</p>
          </div>
        </div>
        {loading ? (
          <DataState tone="loading" title="Đang tải danh mục quyền…" />
        ) : visible.length === 0 ? (
          <DataState
            tone="empty"
            title="Không có quyền phù hợp"
            description="Thử xóa từ khóa hoặc chọn phạm vi khác."
          />
        ) : (
          <table className="t-tbl pen-responsive-table">
            <thead>
              <tr>
                <th>Mã quyền · mô tả</th>
                <th>Phạm vi</th>
                <th>Nguồn</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {visible.slice((currentPage - 1) * 10, currentPage * 10).map((permission) => (
                <tr key={permission.id}>
                  <td data-label="Mã quyền">
                    <span className="t-cell-main">{permission.key}</span>
                    <div className="t-cell-sub">{permissionDescription(permission)}</div>
                  </td>
                  <td data-label="Phạm vi">{identityScopeLabel(permission.scope)}</td>
                  <td data-label="Nguồn">
                    <StatusBadge tone="info">
                      {permission.isBuiltIn ? 'Quyền chuẩn' : 'Tùy chỉnh'}
                    </StatusBadge>
                  </td>
                  <td data-label="Thao tác">
                    <button className="pen-detail-link" onClick={() => setDetail(permission)}>
                      Chi tiết →
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      <Pagination
        page={currentPage}
        pageCount={Math.ceil(visible.length / 10)}
        onChange={setPage}
        summary={`${filteredCount} quyền · Trang ${currentPage}`}
      />
      <div className="pen-info">
        Mã quyền giữ nguyên để đối chiếu. Việc cấp quyền nằm tại vai trò hoặc tài khoản tương ứng.
      </div>
      <Modal
        open={detail !== null}
        onClose={() => setDetail(null)}
        title="Chi tiết quyền"
        size="form"
      >
        {detail && (
          <div className="t-stack">
            <strong className="break-all">{detail.key}</strong>
            <p>{permissionDescription(detail)}</p>
            {detail.description && detail.description !== permissionDescription(detail) && (
              <div>
                <p className="t-lab">Mô tả gốc</p>
                <p>{detail.description}</p>
              </div>
            )}
            <p>
              {identityScopeLabel(detail.scope)} · {detail.module}
            </p>
            {!detail.isBuiltIn && (
              <div className="pen-actions">
                <button
                  className="btn btn-secondary"
                  onClick={() => {
                    openEdit(detail);
                    setDetail(null);
                  }}
                >
                  <Pencil size={16} /> Sửa
                </button>
                <button
                  className="btn btn-danger"
                  onClick={() => {
                    setSelectedPermission(detail);
                    setShowDeleteModal(true);
                    setDetail(null);
                  }}
                >
                  <Trash2 size={16} /> Xóa
                </button>
              </div>
            )}
          </div>
        )}
      </Modal>

      <Modal open={showCreateModal} onClose={closeCreate} title="Tạo quyền" size="form">
        <form onSubmit={handleCreate}>
          {error && (
            <div className="ui-error-banner" role="alert">
              {error}
            </div>
          )}
          <Field label="Mã quyền" htmlFor="permission-key" required>
            <input
              id="permission-key"
              value={key}
              onChange={(event) => setKey(event.target.value)}
              required
              placeholder="Ví dụ: identity.users.read.global"
            />
          </Field>
          <Field
            label="Mô-đun"
            htmlFor="permission-module"
            required
            hint="Chọn một mô-đun đã có để quyền nằm đúng nhóm trong ma trận vai trò."
          >
            <input
              id="permission-module"
              list="permission-modules"
              value={module}
              onChange={(event) => setModule(event.target.value)}
              required
              placeholder="Ví dụ: identity"
              autoComplete="off"
              aria-describedby={hintId('permission-module')}
            />
            <datalist id="permission-modules">
              {knownModules.map((moduleName) => (
                <option value={moduleName} key={moduleName} />
              ))}
            </datalist>
          </Field>
          <Field label="Phạm vi" htmlFor="perm-scope">
            <select
              id="perm-scope"
              value={scope}
              onChange={(event) => setScope(event.target.value)}
            >
              <option value="global">Toàn hệ thống</option>
              <option value="organization">Tổ chức</option>
              <option value="both">Toàn hệ thống và tổ chức</option>
            </select>
          </Field>
          <Field label="Mô tả" htmlFor="permission-description">
            <input
              id="permission-description"
              value={description}
              onChange={(event) => setDescription(event.target.value)}
              placeholder="Mô tả quyền này cấp"
            />
          </Field>
          <div className="modal-actions">
            <button type="button" className="btn btn-secondary" onClick={closeCreate}>
              Hủy
            </button>
            <button type="submit" className="btn btn-primary">
              Tạo quyền
            </button>
          </div>
        </form>
      </Modal>
      <Modal
        open={showEditModal}
        onClose={closeEdit}
        title="Sửa quyền tùy chỉnh"
        description={selectedPermission?.key}
        size="form"
        footer={
          <>
            <button
              type="button"
              className="btn btn-secondary"
              onClick={closeEdit}
              disabled={saving}
            >
              Hủy
            </button>
            <button
              type="submit"
              form="permission-edit-form"
              className="btn btn-primary"
              disabled={saving}
            >
              {saving ? 'Đang lưu…' : 'Lưu thay đổi'}
            </button>
          </>
        }
      >
        <form id="permission-edit-form" onSubmit={handleUpdate}>
          {error && (
            <div className="ui-error-banner" role="alert">
              {error}
            </div>
          )}
          <Field label="Mã quyền" htmlFor="permission-edit-key" required>
            <input
              id="permission-edit-key"
              value={key}
              onChange={(event) => setKey(event.target.value)}
              required
            />
          </Field>
          <Field label="Mô-đun" htmlFor="permission-edit-module" required>
            <input
              id="permission-edit-module"
              value={module}
              onChange={(event) => setModule(event.target.value)}
              required
            />
          </Field>
          <Field label="Phạm vi" htmlFor="permission-edit-scope">
            <select
              id="permission-edit-scope"
              value={scope}
              onChange={(event) => setScope(event.target.value)}
            >
              <option value="global">Toàn hệ thống</option>
              <option value="organization">Tổ chức</option>
              <option value="both">Toàn hệ thống và tổ chức</option>
            </select>
          </Field>
          <Field label="Mô tả" htmlFor="permission-edit-description">
            <input
              id="permission-edit-description"
              value={description}
              onChange={(event) => setDescription(event.target.value)}
            />
          </Field>
        </form>
      </Modal>
      <Modal
        open={showDeleteModal}
        onClose={closeDelete}
        title="Xóa quyền tùy chỉnh?"
        description={selectedPermission?.key}
        size="form"
        footer={
          <>
            <button
              type="button"
              className="btn btn-secondary"
              disabled={saving}
              onClick={closeDelete}
            >
              Hủy
            </button>
            <button
              type="button"
              className="btn btn-danger"
              onClick={() => void handleDelete()}
              disabled={saving}
            >
              {saving ? 'Đang xóa…' : 'Xóa quyền'}
            </button>
          </>
        }
      >
        {error && (
          <div className="ui-error-banner" role="alert">
            {error}
          </div>
        )}
        <p>Chỉ xóa được quyền tùy chỉnh chưa gán cho role hoặc tài khoản.</p>
      </Modal>
    </section>
  );
}

function permissionDescription(permission: PermissionDto): string {
  if (permission.description && /[àáảãạăâđêôơưấếệộự]/i.test(permission.description))
    return permission.description;
  const labels: Record<string, string> = {
    read: 'Xem',
    manage: 'Quản lý',
    approve: 'Phê duyệt',
    execute: 'Thực hiện',
    create: 'Tạo',
    update: 'Cập nhật',
    delete: 'Xóa',
    refund: 'Hoàn tiền',
    review: 'Rà soát',
    override: 'Ghi đè ngoại lệ',
  };
  const parts = permission.key.split('.');
  const action = parts.find((part) => labels[part]);
  return `${action ? labels[action] : 'Quyền truy cập'} · ${permission.module} · ${identityScopeLabel(permission.scope)}`;
}
