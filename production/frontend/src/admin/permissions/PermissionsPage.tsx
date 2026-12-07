import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Info, Pencil, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { identityScopeLabel } from '../identityLabels';
import { DataState, Field, Modal, PageHeader, StatusBadge, hintId } from '../ui';
import '../workspace-identity.css';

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
  const [moduleFilter, setModuleFilter] = useState('all');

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
      if (moduleFilter !== 'all' && permission.module !== moduleFilter) continue;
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
  const filterActive = query.trim() !== '' || scopeFilter !== 'all' || moduleFilter !== 'all';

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

  const modules = new Set(permissions.map((permission) => permission.module)).size;
  const scopes = new Set(permissions.map((permission) => permission.scope)).size;

  return (
    <section className="t-stack ws-identity ws-permissions">
      <PageHeader
        eyebrow="Identity"
        title="Danh mục quyền"
        description="Xem quyền theo module và scope dưới dạng cây trực quan. Key là hợp đồng với backend — không hiển thị mã enum thô."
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

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng quyền</span>
          <strong className="t-kpi-v">{permissions.length.toLocaleString()}</strong>
          <span className="t-kpi-d">Trong catalog</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Modules</span>
          <strong className="t-kpi-v">{modules.toLocaleString()}</strong>
          <span className="t-kpi-d">Nhóm chức năng</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Phạm vi</span>
          <strong className="t-kpi-v">{scopes.toLocaleString()}</strong>
          <span className="t-kpi-d">Phạm vi áp dụng</span>
        </div>
      </div>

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
            onChange={(event) => setQuery(event.target.value)}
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
            onChange={(event) => setScopeFilter(event.target.value)}
          >
            <option value="all">Mọi phạm vi</option>
            <option value="global">Toàn hệ thống</option>
            <option value="organization">Tổ chức</option>
            <option value="both">Toàn hệ thống và tổ chức</option>
          </select>
        </div>
        <div className="t-fcell">
          <label className="t-lab" htmlFor="permission-module-filter">
            Module
          </label>
          <select
            id="permission-module-filter"
            className="form-select"
            value={moduleFilter}
            onChange={(event) => setModuleFilter(event.target.value)}
          >
            <option value="all">Mọi module</option>
            {knownModules.map((value) => (
              <option key={value} value={value}>
                {value}
              </option>
            ))}
          </select>
        </div>
        <div className="t-fcell">
          <span className="t-lab">Kết quả</span>
          <p className="t-hint t-num" style={{ margin: 0, lineHeight: '26px' }}>
            {filteredCount}
            {filterActive ? ` / ${permissions.length}` : ''} quyền
          </p>
        </div>
        <div className="t-fcell t-fcell-act">
          <button
            className="btn btn-sm"
            type="button"
            disabled={!filterActive}
            onClick={() => {
              setQuery('');
              setScopeFilter('all');
              setModuleFilter('all');
            }}
          >
            Xoá lọc
          </button>
        </div>
      </div>

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Cây quyền</div>
            <div className="t-panel-x">Module → Phạm vi → Mã quyền.</div>
          </div>
        </div>
        <div className="t-panel-bd t-panel-bd-tight">
          {loading ? (
            <DataState tone="loading" title="Đang tải danh mục quyền…" />
          ) : permissionGroups.length === 0 ? (
            <DataState
              tone="empty"
              icon={<Info className="t-ic" />}
              title="Không có permission phù hợp bộ lọc."
              description="Thử xoá từ khoá hoặc chọn scope khác."
            />
          ) : (
            <div className="admin-tree" role="tree" aria-label="Cây quyền">
              {permissionGroups.map(([moduleName, scopesByModule]) => {
                const moduleCount = scopesByModule.reduce(
                  (total, [, items]) => total + items.length,
                  0
                );
                return (
                  <details className="admin-tree-module" key={moduleName} open>
                    <summary className="admin-tree-node admin-tree-module-node">
                      <span className="admin-tree-label">{moduleName}</span>
                      <span className="admin-tree-count">{moduleCount} quyền</span>
                    </summary>
                    <div className="admin-tree-children">
                      {scopesByModule.map(([scopeName, items]) => (
                        <details className="admin-tree-scope" key={scopeName} open>
                          <summary className="admin-tree-node admin-tree-scope-node">
                            <span className="t-lab t-lab-d">{identityScopeLabel(scopeName)}</span>
                            <span className="admin-tree-count">{items.length} quyền</span>
                          </summary>
                          <ul className="admin-tree-list">
                            {items.map((permission) => (
                              <li className="admin-tree-leaf" key={permission.id} role="treeitem">
                                <div className="admin-tree-leaf-copy">
                                  <code className="admin-tree-key">{permission.key}</code>
                                  {permission.description && <span>{permission.description}</span>}
                                </div>
                                <div className="admin-tree-leaf-actions">
                                  <span className="admin-tree-scope-badge">
                                    {identityScopeLabel(permission.scope)}
                                  </span>
                                  {permission.isBuiltIn ? (
                                    <StatusBadge tone="neutral">Quyền chuẩn</StatusBadge>
                                  ) : (
                                    <>
                                      <button
                                        type="button"
                                        className="btn btn-secondary btn-sm"
                                        onClick={() => openEdit(permission)}
                                        aria-label={`Sửa quyền ${permission.key}`}
                                      >
                                        <Pencil className="t-ic t-ic-s" aria-hidden="true" />
                                        Sửa
                                      </button>
                                      <button
                                        type="button"
                                        className="btn btn-danger btn-sm"
                                        onClick={() => {
                                          setSelectedPermission(permission);
                                          setError(null);
                                          setShowDeleteModal(true);
                                        }}
                                        aria-label={`Xóa quyền ${permission.key}`}
                                      >
                                        <Trash2 className="t-ic t-ic-s" aria-hidden="true" />
                                        Xóa
                                      </button>
                                    </>
                                  )}
                                </div>
                              </li>
                            ))}
                          </ul>
                        </details>
                      ))}
                    </div>
                  </details>
                );
              })}
            </div>
          )}
        </div>
      </div>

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
        initialFocus="#permission-delete-cancel"
        footer={
          <>
            <button
              id="permission-delete-cancel"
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
