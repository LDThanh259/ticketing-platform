import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Check, Plus, Trash2, X } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';
import { InputField } from '../../components/fields/InputField';
import { identityScopeLabel } from '../identityLabels';
import { DataState, Modal, PageHeader, Pagination, StatusBadge } from '../ui';

export interface RoleDto {
  id: string;
  name: string;
  description?: string;
  scope: string;
  isSystem: boolean;
  permissionVersion: number;
  rowVersion: number;
}

export interface PermissionDto {
  id: string;
  key: string;
  module: string;
  scope: string;
  description?: string;
}

type RolePermissionState = {
  loading: boolean;
  loaded: boolean;
  keys: string[];
  error?: string;
};

/** Lỗi của thao tác trong modal phải nằm trong thân modal, không phải banner
 *  của trang: banner nằm dưới `.t-modal-backdrop` (z-index 1000) nên không đọc được. */
function ModalError({ message }: { message: string | null }) {
  if (!message) return null;
  return (
    <div className="ui-error-banner" role="alert">
      {message}
    </div>
  );
}

function PermissionTree({
  permissions,
  keys,
  emptyText = 'Chưa có permission nào.',
}: {
  permissions: PermissionDto[];
  keys: string[];
  emptyText?: string;
}) {
  if (keys.length === 0)
    return <div className="admin-tree-empty admin-tree-nested-empty">{emptyText}</div>;

  const byModule = new Map<string, PermissionDto[]>();
  for (const permission of permissions) {
    if (!keys.includes(permission.key)) continue;
    const modulePermissions = byModule.get(permission.module) ?? [];
    modulePermissions.push(permission);
    byModule.set(permission.module, modulePermissions);
  }
  const unknownKeys = keys.filter(
    (key) => !permissions.some((permission) => permission.key === key)
  );

  return (
    <div className="admin-tree admin-tree-permission-tree">
      {[...byModule.entries()]
        .sort(([left], [right]) => left.localeCompare(right))
        .map(([moduleName, modulePermissions]) => (
          <div className="admin-tree-module" key={moduleName}>
            <div className="admin-tree-node admin-tree-module-node">
              <span className="t-lab t-lab-d">{moduleName}</span>
              <span className="admin-tree-count">{modulePermissions.length} quyền</span>
            </div>
            <ul className="admin-tree-list">
              {modulePermissions
                .sort((left, right) => left.key.localeCompare(right.key))
                .map((permission) => (
                  <li className="admin-tree-leaf" key={permission.id}>
                    <div className="admin-tree-leaf-copy">
                      <code className="admin-tree-key">{permission.key}</code>
                      {permission.description && <span>{permission.description}</span>}
                    </div>
                    <span className="admin-tree-scope-badge">
                      {identityScopeLabel(permission.scope)}
                    </span>
                  </li>
                ))}
            </ul>
          </div>
        ))}
      {unknownKeys.length > 0 && (
        <div className="admin-tree-unknown">
          <span>{unknownKeys.length} permission không còn trong catalog:</span>
          {unknownKeys.map((key) => (
            <code className="admin-tree-key" key={key}>
              {key}
            </code>
          ))}
        </div>
      )}
    </div>
  );
}

/**
 * Ma trận module × scope cho một role.
 *
 * Dùng đúng hai tập dữ liệu vốn đã có sẵn: catalog quyền
 * (`/api/v1/identity/permissions`) và các key đã gán cho role đang mở
 * (`/api/v1/identity/roles/{id}/permissions`). Không phát sinh request nào.
 *
 * Các ô chỉ MÔ TẢ (role="img"), không bấm được: `aria-checked` không hợp lệ
 * trên role="img" nên trạng thái đủ / một phần chuyển sang `data-full` /
 * `data-mixed` (xem ui.css §16) và có dòng chú giải ngay trên bảng.
 */
function PermissionMatrix({
  permissions,
  keys,
  roleName,
}: {
  permissions: PermissionDto[];
  keys: string[];
  roleName: string;
}) {
  const modules = useMemo(
    () =>
      [...new Set(permissions.map((permission) => permission.module))].sort((left, right) =>
        left.localeCompare(right)
      ),
    [permissions]
  );
  const scopes = useMemo(
    () =>
      [...new Set(permissions.map((permission) => permission.scope))].sort((left, right) =>
        left.localeCompare(right)
      ),
    [permissions]
  );

  if (modules.length === 0) {
    return <p className="t-hint">Chưa có quyền nào trong catalog để dựng ma trận.</p>;
  }

  return (
    <div className="t-stack-sm">
      <div className="t-legend">
        <span className="t-lg">
          <span className="t-cbx t-mx-cbx" data-full="true" aria-hidden="true">
            <Check className="t-ic t-ic-s" aria-hidden="true" />
          </span>
          Đã cấp đủ
        </span>
        <span className="t-lg">
          <span className="t-cbx t-mx-cbx" data-mixed="true" aria-hidden="true">
            <Check className="t-ic t-ic-s" aria-hidden="true" />
          </span>
          Cấp một phần
        </span>
        <span className="t-lg">
          <span className="t-cbx t-mx-cbx" aria-hidden="true" />
          Chưa cấp
        </span>
      </div>
      <div className="t-tbl-wrap">
        <table className="t-mx">
          <caption className="t-sr">Ma trận quyền theo module và scope của role {roleName}</caption>
          <thead>
            <tr>
              <th scope="col" className="k">
                Module
              </th>
              {scopes.map((scope) => (
                <th key={scope} scope="col" className="role">
                  <b>{identityScopeLabel(scope)}</b>
                </th>
              ))}
              <th scope="col" className="t-stub" style={{ width: 78 }}>
                Tổng
              </th>
            </tr>
          </thead>
          <tbody>
            {modules.map((moduleName) => {
              const grantedInScope = (scope: string) =>
                permissions.filter(
                  (permission) =>
                    permission.module === moduleName &&
                    permission.scope === scope &&
                    keys.includes(permission.key)
                ).length;
              const grantedInModule = scopes.reduce(
                (total, scope) => total + grantedInScope(scope),
                0
              );
              return (
                <tr key={moduleName}>
                  <td className="k">{moduleName}</td>
                  {scopes.map((scope) => {
                    const granted = grantedInScope(scope);
                    const total = permissions.filter(
                      (permission) => permission.module === moduleName && permission.scope === scope
                    ).length;
                    const full = total > 0 && granted === total;
                    const mixed = granted > 0 && !full;
                    return (
                      <td className="c" key={scope}>
                        <span
                          className="t-cbx t-mx-cbx"
                          role="img"
                          data-full={full ? 'true' : undefined}
                          data-mixed={mixed ? 'true' : undefined}
                          aria-label={
                            full
                              ? `${moduleName} · ${scope}: đã cấp đủ ${total} quyền`
                              : `${moduleName} · ${scope}: ${granted} trên ${total} quyền`
                          }
                        >
                          {granted > 0 ? (
                            <Check className="t-ic t-ic-s" aria-hidden="true" />
                          ) : null}
                        </span>
                      </td>
                    );
                  })}
                  <td className="t-stub t-num t-stub-s">{grantedInModule}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}

export function RolesPage() {
  const [roles, setRoles] = useState<RoleDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selectedRole, setSelectedRole] = useState<RoleDto | null>(null);
  const [activeModal, setActiveModal] = useState<'create' | 'edit' | 'permissions' | null>(null);
  const closeModal = useCallback(() => setActiveModal(null), []);

  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [scope, setScope] = useState('global');
  const [rolePermissionStates, setRolePermissionStates] = useState<
    Record<string, RolePermissionState>
  >({});
  const [query, setQuery] = useState('');
  const [scopeFilter, setScopeFilter] = useState('');
  const [kindFilter, setKindFilter] = useState('');
  const [page, setPage] = useState(1);
  const [viewRole, setViewRole] = useState<RoleDto | null>(null);
  const [allPermissions, setAllPermissions] = useState<PermissionDto[]>([]);
  const [addPermissionId, setAddPermissionId] = useState('');

  const loadRoles = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setRoles(await apiFetch<RoleDto[]>('/api/v1/identity/roles'));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load roles');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadRoles();
  }, [loadRoles]);

  const loadRolePermissions = useCallback(async (role: RoleDto) => {
    setRolePermissionStates((current) => ({
      ...current,
      [role.id]: { loading: true, loaded: false, keys: current[role.id]?.keys ?? [] },
    }));
    try {
      const [keys, available] = await Promise.all([
        apiFetch<string[]>(`/api/v1/identity/roles/${role.id}/permissions`),
        apiFetch<PermissionDto[]>('/api/v1/identity/permissions'),
      ]);
      setAllPermissions(available);
      setRolePermissionStates((current) => ({
        ...current,
        [role.id]: { loading: false, loaded: true, keys },
      }));
    } catch (err) {
      setRolePermissionStates((current) => ({
        ...current,
        [role.id]: {
          loading: false,
          loaded: true,
          keys: current[role.id]?.keys ?? [],
          error: err instanceof Error ? err.message : 'Không thể tải permission.',
        },
      }));
    }
  }, []);

  const openPermissions = (role: RoleDto) => {
    setSelectedRole(role);
    setAddPermissionId('');
    setError(null);
    setActiveModal('permissions');
    void loadRolePermissions(role);
  };

  const handleCreate = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    try {
      await apiFetch('/api/v1/identity/roles', {
        method: 'POST',
        body: JSON.stringify({ name, description, scope }),
      });
      setActiveModal(null);
      setName('');
      setDescription('');
      setScope('global');
      await loadRoles();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to create role');
    }
  };

  const handleEdit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!selectedRole) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}`, {
        method: 'PUT',
        body: JSON.stringify({ name, description, expectedRowVersion: selectedRole.rowVersion }),
      });
      setActiveModal(null);
      setViewRole((current) => (current ? { ...current, name, description } : current));
      await loadRoles();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        setError('Role đã thay đổi. Đang tải lại danh sách…');
        await loadRoles();
      } else {
        setError(err instanceof Error ? err.message : 'Failed to update role');
      }
    }
  };

  const handleDelete = async (role: RoleDto) => {
    if (!window.confirm(`Xoá vai trò “${role.name}”?`)) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${role.id}`, { method: 'DELETE' });
      setViewRole(null);
      await loadRoles();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Delete failed');
    }
  };

  const handleAddPermission = async () => {
    if (!selectedRole || !addPermissionId) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId: addPermissionId }),
      });
      setAddPermissionId('');
      await loadRolePermissions(selectedRole);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Add permission failed');
    }
  };

  const handleRemovePermission = async (permissionKey: string) => {
    if (!selectedRole) return;
    const permission = allPermissions.find((item) => item.key === permissionKey);
    if (!permission) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}/permissions/${permission.id}`, {
        method: 'DELETE',
      });
      await loadRolePermissions(selectedRole);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Remove permission failed');
    }
  };

  const systemRoleCount = roles.filter((role) => role.isSystem).length;
  const orgScopeCount = roles.filter((role) => role.scope === 'organization').length;
  const filteredRoles = roles.filter(
    (role) =>
      (!scopeFilter || role.scope === scopeFilter) &&
      (!kindFilter || (kindFilter === 'system' ? role.isSystem : !role.isSystem)) &&
      `${role.name} ${role.description ?? ''}`
        .toLocaleLowerCase('vi-VN')
        .includes(query.toLocaleLowerCase('vi-VN'))
  );
  const rolePage = Math.min(page, Math.max(1, Math.ceil(filteredRoles.length / 10)));
  const pageRoles = filteredRoles.slice((rolePage - 1) * 10, rolePage * 10);
  const selectedPermissionState = selectedRole ? rolePermissionStates[selectedRole.id] : undefined;

  return (
    <section className="t-stack">
      <PageHeader
        eyebrow="Danh tính"
        title="Vai trò"
        description="Xem phạm vi và tập quyền của từng vai trò."
        actions={
          <button
            className="btn btn-accent"
            type="button"
            onClick={() => {
              setName('');
              setDescription('');
              setScope('global');
              setError(null);
              setActiveModal('create');
            }}
          >
            <Plus className="t-ic t-ic-s" aria-hidden="true" />
            Tạo vai trò
          </button>
        }
      />

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng vai trò</span>
          <strong className="t-kpi-v">{roles.length.toLocaleString()}</strong>
          <span className="t-kpi-d">Toàn hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Vai trò hệ thống</span>
          <strong className="t-kpi-v">{systemRoleCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Không xoá được</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Vai trò trong tổ chức</span>
          <strong className="t-kpi-v">{orgScopeCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Giới hạn trong tổ chức</span>
        </div>
      </div>

      {error && !activeModal && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-filters">
        <label className="t-fcell">
          Tìm kiếm
          <input
            className="form-input"
            placeholder="Tìm tên vai trò"
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setPage(1);
            }}
          />
        </label>
        <label className="t-fcell">
          Phạm vi
          <select
            className="form-select"
            value={scopeFilter}
            onChange={(e) => {
              setScopeFilter(e.target.value);
              setPage(1);
            }}
          >
            <option value="">Mọi phạm vi</option>
            <option value="global">Toàn hệ thống</option>
            <option value="organization">Tổ chức</option>
          </select>
        </label>
        <label className="t-fcell">
          Loại vai trò
          <select
            className="form-select"
            value={kindFilter}
            onChange={(e) => {
              setKindFilter(e.target.value);
              setPage(1);
            }}
          >
            <option value="">Mọi loại vai trò</option>
            <option value="system">Hệ thống</option>
            <option value="custom">Tùy chỉnh</option>
          </select>
        </label>
      </div>
      <section className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Danh sách vai trò</h2>
            <p className="t-panel-x">
              Vai trò hệ thống chỉ đọc. Tạo vai trò tùy chỉnh để thiết lập tập quyền riêng.
            </p>
          </div>
        </div>
        {loading ? (
          <DataState tone="loading" title="Đang tải vai trò…" />
        ) : filteredRoles.length === 0 ? (
          <DataState tone="empty" title="Không có vai trò phù hợp" />
        ) : (
          <table className="t-tbl pen-responsive-table">
            <thead>
              <tr>
                <th>Vai trò</th>
                <th>Phạm vi</th>
                <th>Loại vai trò</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {pageRoles.map((role) => (
                <tr key={role.id}>
                  <td data-label="Vai trò">
                    <span className="t-cell-main">{role.name}</span>
                    <div className="t-cell-sub">{role.description}</div>
                  </td>
                  <td data-label="Phạm vi">{identityScopeLabel(role.scope)}</td>
                  <td data-label="Loại vai trò">
                    <StatusBadge tone={role.isSystem ? 'info' : 'neutral'}>
                      {role.isSystem ? 'Hệ thống · Chỉ đọc' : 'Tùy chỉnh'}
                    </StatusBadge>
                  </td>
                  <td data-label="Thao tác">
                    <button
                      className="pen-detail-link"
                      onClick={() => {
                        setViewRole(role);
                        setSelectedRole(role);
                        void loadRolePermissions(role);
                      }}
                    >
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
        page={rolePage}
        pageCount={Math.ceil(filteredRoles.length / 10)}
        onChange={setPage}
        summary={`${filteredRoles.length} vai trò · Trang ${rolePage}`}
      />
      {viewRole && (
        <section className="pen-detail t-stack" aria-label={`Chi tiết vai trò ${viewRole.name}`}>
          <div className="pen-actions">
            <h2 className="t-panel-t">{viewRole.name}</h2>
            <button className="btn btn-secondary" onClick={() => setViewRole(null)}>
              Đóng chi tiết
            </button>
          </div>
          <p>{viewRole.description || 'Chưa có mô tả'}</p>
          {!viewRole.isSystem && (
            <div className="pen-actions">
              <button
                className="btn btn-secondary"
                onClick={() => {
                  setSelectedRole(viewRole);
                  setName(viewRole.name);
                  setDescription(viewRole.description ?? '');
                  setError(null);
                  setActiveModal('edit');
                }}
              >
                Sửa
              </button>
              <button className="btn btn-secondary" onClick={() => openPermissions(viewRole)}>
                Phân quyền
              </button>
              <button className="btn btn-danger" onClick={() => void handleDelete(viewRole)}>
                <Trash2 size={16} /> Xóa
              </button>
            </div>
          )}
          {selectedPermissionState?.loading ? (
            <DataState tone="loading" />
          ) : selectedPermissionState?.error ? (
            <DataState tone="error" description={selectedPermissionState.error} />
          ) : (
            <>
              <PermissionTree
                permissions={allPermissions}
                keys={selectedPermissionState?.keys ?? []}
                emptyText="Vai trò chưa được gán quyền."
              />
              <details>
                <summary>Ma trận quyền theo mô-đun và phạm vi</summary>
                <PermissionMatrix
                  permissions={allPermissions}
                  keys={selectedPermissionState?.keys ?? []}
                  roleName={viewRole.name}
                />
              </details>
            </>
          )}
        </section>
      )}

      <Modal open={activeModal === 'create'} onClose={closeModal} title="Tạo vai trò" size="form">
        <form onSubmit={handleCreate}>
          <ModalError message={error} />
          <InputField
            label="Tên vai trò"
            value={name}
            onChange={(event) => setName(event.target.value)}
            required
            placeholder="Ví dụ: organizer_admin"
          />
          <InputField
            label="Mô tả"
            value={description}
            onChange={(event) => setDescription(event.target.value)}
            placeholder="Mô tả role"
          />
          <div className="form-group">
            <label className="form-label" htmlFor="role-scope">
              Phạm vi
            </label>
            <select
              id="role-scope"
              className="form-select"
              value={scope}
              onChange={(event) => setScope(event.target.value)}
            >
              <option value="global">Toàn hệ thống</option>
              <option value="organization">Tổ chức</option>
            </select>
          </div>
          <p className="t-hint">
            Vai trò hệ thống do seed catalog quản lý. Tạo vai trò tùy chỉnh để thiết lập tập quyền
            riêng.
          </p>
          <div className="modal-actions">
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="submit" className="btn btn-primary">
              Tạo vai trò
            </button>
          </div>
        </form>
      </Modal>

      <Modal
        open={activeModal === 'edit' && selectedRole !== null}
        onClose={closeModal}
        title={`Sửa vai trò · ${selectedRole?.name ?? ''}`}
        size="form"
      >
        <form onSubmit={handleEdit}>
          <ModalError message={error} />
          <InputField
            label="Tên vai trò"
            value={name}
            onChange={(event) => setName(event.target.value)}
            required
          />
          <InputField
            label="Mô tả"
            value={description}
            onChange={(event) => setDescription(event.target.value)}
          />
          <div className="modal-actions">
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="submit" className="btn btn-primary">
              Lưu thay đổi
            </button>
          </div>
        </form>
      </Modal>

      <Modal
        open={activeModal === 'permissions' && selectedRole !== null}
        onClose={closeModal}
        title={`Quyền của vai trò · ${selectedRole?.name ?? ''}`}
        description="Thêm hoặc gỡ từng mã quyền. Mọi thay đổi đều ghi vào nhật ký kiểm toán."
        size="xl"
        footer={
          <button type="button" className="btn btn-secondary" onClick={closeModal}>
            Đóng
          </button>
        }
      >
        <ModalError message={error} />
        {selectedPermissionState?.loading && (
          <DataState tone="loading" title="Đang tải permission…" />
        )}
        {selectedPermissionState?.error && (
          <div className="admin-tree-error">{selectedPermissionState.error}</div>
        )}
        {selectedPermissionState &&
          !selectedPermissionState.loading &&
          !selectedPermissionState.error && (
            <>
              <div className="admin-tree-add-row">
                <select
                  className="form-select"
                  value={addPermissionId}
                  onChange={(event) => setAddPermissionId(event.target.value)}
                  aria-label="Chọn permission để thêm"
                >
                  <option value="">Chọn quyền để thêm…</option>
                  {allPermissions.map((permission) => (
                    <option key={permission.id} value={permission.id}>
                      {permission.key} ({identityScopeLabel(permission.scope)})
                    </option>
                  ))}
                </select>
                <button
                  className="btn btn-primary"
                  type="button"
                  onClick={() => void handleAddPermission()}
                  disabled={!addPermissionId}
                >
                  Thêm
                </button>
              </div>
              {/* Danh sách chip là phần thao tác được; cây đọc trước đây
                  hiển thị lại đúng những key này nên đã bỏ. */}
              {selectedPermissionState.keys.length === 0 ? (
                <div className="admin-tree-empty">Vai trò chưa được gán quyền.</div>
              ) : (
                selectedPermissionState.keys.map((key) => {
                  const permission = allPermissions.find((item) => item.key === key);
                  return permission ? (
                    <button
                      className="admin-tree-remove"
                      type="button"
                      key={key}
                      onClick={() => void handleRemovePermission(key)}
                    >
                      <span>{key}</span>
                      <X className="t-ic t-ic-s" aria-hidden="true" />
                    </button>
                  ) : null;
                })
              )}
            </>
          )}
      </Modal>
    </section>
  );
}
