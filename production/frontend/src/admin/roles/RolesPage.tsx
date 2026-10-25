import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Ban, Check, Info, Lock, Plus, ShieldCheck, Trash2, X } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError, useAuth } from '../../shared/auth';
import { InputField } from '../../components/fields/InputField';
import { SwitchField } from '../../components/fields/SwitchField';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { identityScopeLabel } from '../identityLabels';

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
                  return (
                    <td className="c" key={scope}>
                      <span
                        className="t-cbx"
                        role="img"
                        aria-label={
                          granted === total && total > 0
                            ? `${moduleName} · ${scope}: đã cấp đủ ${total} quyền`
                            : `${moduleName} · ${scope}: ${granted} trên ${total} quyền`
                        }
                        aria-checked={
                          granted > 0 && granted === total
                            ? 'true'
                            : granted > 0
                              ? 'mixed'
                              : 'false'
                        }
                      >
                        {granted > 0 ? <Check className="t-ic t-ic-s" aria-hidden="true" /> : null}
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
  );
}

export function RolesPage() {
  const confirm = useConfirm();
  const { session } = useAuth();
  const privilegedMfaRequired = session?.privilegedMfaRequired !== false;
  const [roles, setRoles] = useState<RoleDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selectedRole, setSelectedRole] = useState<RoleDto | null>(null);
  const [activeModal, setActiveModal] = useState<'create' | 'edit' | 'permissions' | null>(null);

  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [scope, setScope] = useState('global');
  const [isSystem, setIsSystem] = useState(false);
  const [rolePermissionStates, setRolePermissionStates] = useState<
    Record<string, RolePermissionState>
  >({});
  const [expandedRoleIds, setExpandedRoleIds] = useState<Record<string, boolean>>({});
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
    setExpandedRoleIds((current) => ({ ...current, [role.id]: true }));
    setAddPermissionId('');
    setActiveModal('permissions');
    void loadRolePermissions(role);
  };

  const handleCreate = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    try {
      await apiFetch('/api/v1/identity/roles', {
        method: 'POST',
        body: JSON.stringify({ name, description, scope, isSystem }),
      });
      setActiveModal(null);
      setName('');
      setDescription('');
      setScope('global');
      setIsSystem(false);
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
    if (!(await confirm({ title: 'Delete role?', description: `Delete the role “${role.name}”?`, confirmLabel: 'Delete role', tone: 'danger' }))) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${role.id}`, { method: 'DELETE' });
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
  const roleGroups = useMemo(() => {
    const groups = new Map<string, RoleDto[]>();
    for (const role of roles) {
      const items = groups.get(role.scope) ?? [];
      items.push(role);
      groups.set(role.scope, items);
    }
    return [...groups.entries()].sort(([left], [right]) => left.localeCompare(right));
  }, [roles]);
  const selectedPermissionState = selectedRole ? rolePermissionStates[selectedRole.id] : undefined;

  return (
    <section className="t-stack" aria-labelledby="roles-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="roles-title">
            Cài đặt &amp; phân quyền
          </h2>
          <p className="page-subtitle">
            Ma trận vai trò × quyền dùng đúng key của hệ thống. Mọi thao tác gán quyền đều ghi vào
            nhật ký kiểm toán.
          </p>
        </div>
        <button
          className="btn btn-accent"
          type="button"
          onClick={() => {
            setName('');
            setDescription('');
            setScope('global');
            setIsSystem(false);
            setActiveModal('create');
          }}
        >
          <Plus className="t-ic t-ic-s" aria-hidden="true" />
          Tạo role
        </button>
      </div>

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

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-grid12">
        <div className="t-panel t-c7">
          <div className="t-panel-hd">
            <div>
              <div className="t-panel-t">Phân cấp truy cập</div>
              <div className="t-panel-x">Phạm vi → Vai trò → Module → Mã quyền.</div>
            </div>
            <span className="t-lab t-lab-d">Nhấn để mở/đóng nhánh</span>
          </div>
          <div className="t-panel-bd t-panel-bd-tight">
            {loading ? (
              <div className="admin-tree-empty">Đang tải cây role…</div>
            ) : roles.length === 0 ? (
              <div className="t-empty">
                <Info className="t-ic" aria-hidden="true" />
                <h2>Chưa có role nào</h2>
                <p>Tạo role đầu tiên để bắt đầu phân quyền.</p>
              </div>
            ) : (
              <div className="admin-tree" role="tree" aria-label="Cây role và permission">
                {roleGroups.map(([scopeName, scopeRoles]) => (
                  <details className="admin-tree-scope" key={scopeName} open>
                    <summary className="admin-tree-node admin-tree-scope-node">
                      <span className="t-lab">{identityScopeLabel(scopeName)}</span>
                      <span className="admin-tree-count">{scopeRoles.length} role</span>
                    </summary>
                    <div className="admin-tree-children">
                      {scopeRoles.map((role) => {
                        const state = rolePermissionStates[role.id];
                        const isExpanded = expandedRoleIds[role.id] ?? false;
                        return (
                          <div className="admin-tree-role" key={role.id}>
                            <div className="admin-tree-role-line">
                              <details
                                className="admin-tree-role-details"
                                open={isExpanded}
                                onToggle={(event) => {
                                  const isOpen = event.currentTarget.open;
                                  setExpandedRoleIds((current) => ({
                                    ...current,
                                    [role.id]: isOpen,
                                  }));
                                  if (isOpen && !state?.loading && !state?.loaded) {
                                    void loadRolePermissions(role);
                                  }
                                }}
                              >
                                <summary className="admin-tree-node admin-tree-role-node">
                                  <span className="admin-tree-label">{role.name}</span>
                                  {role.isSystem && (
                                    <span className="admin-tree-tag">Hệ thống</span>
                                  )}
                                  <span className="admin-tree-count">
                                    {state?.keys.length ?? '—'} quyền
                                  </span>
                                </summary>
                                <div className="admin-tree-children admin-tree-role-children">
                                  {state?.loading && (
                                    <div className="admin-tree-empty admin-tree-nested-empty">
                                      Đang tải permission…
                                    </div>
                                  )}
                                  {state?.error && (
                                    <div className="admin-tree-error">{state.error}</div>
                                  )}
                                  {state && !state.loading && !state.error && (
                                    <PermissionTree
                                      permissions={allPermissions}
                                      keys={state.keys}
                                      emptyText="Role chưa được gán permission."
                                    />
                                  )}
                                </div>
                              </details>
                              <div className="admin-tree-role-actions">
                                <button
                                  className="btn btn-secondary btn-sm"
                                  type="button"
                                  onClick={() => {
                                    setSelectedRole(role);
                                    setName(role.name);
                                    setDescription(role.description || '');
                                    setActiveModal('edit');
                                  }}
                                >
                                  Sửa
                                </button>
                                <button
                                  className="btn btn-secondary btn-sm"
                                  type="button"
                                  onClick={() => openPermissions(role)}
                                >
                                  Phân quyền
                                </button>
                                {!role.isSystem && (
                                  <button
                                    className="btn btn-danger btn-sm"
                                    type="button"
                                    onClick={() => void handleDelete(role)}
                                  >
                                    <Trash2 className="t-ic t-ic-s" aria-hidden="true" />
                                    Xóa
                                  </button>
                                )}
                              </div>
                            </div>
                          </div>
                        );
                      })}
                    </div>
                  </details>
                ))}
              </div>
            )}
          </div>
        </div>

        <div className="t-stack t-c5">
          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Nguyên tắc nghiệp vụ</div>
                <div className="t-panel-x">Trạng thái policy đang áp dụng trên máy chủ.</div>
              </div>
            </div>
            <div className="t-panel-bd">
              <div className="t-rule-row">
                <span className="t-rule-i" aria-hidden="true">
                  <ShieldCheck className="t-ic t-ic-s" />
                </span>
                <div>
                  <div className="t-rule-t">
                    {privilegedMfaRequired ? 'Duyệt sự kiện bắt buộc có MFA' : 'Policy MFA khi duyệt đang tắt'}
                  </div>
                  <div className="t-rule-d">
                    {privilegedMfaRequired
                      ? <>Quyền <code>catalog.events.approve.global</code> chỉ chạy trên phiên đã xác thực hai lớp.</>
                      : <>Quyền <code>catalog.events.approve.global</code> không yêu cầu MFA theo cấu hình máy chủ hiện tại.</>}
                  </div>
                </div>
                <span
                  className="t-sw t-sw-strong"
                  role="switch"
                  aria-checked={privilegedMfaRequired}
                  aria-disabled="true"
                  aria-label="Bắt buộc MFA"
                  tabIndex={-1}
                />
              </div>
              <div className="t-rule-row">
                <span className="t-rule-i" aria-hidden="true">
                  <Ban className="t-ic t-ic-s" />
                </span>
                <div>
                  <div className="t-rule-t">Từ chối bắt buộc phải nhập lý do</div>
                  <div className="t-rule-d">
                    Lý do được gửi kèm thông báo cho ban tổ chức khi trả sự kiện về nháp.
                  </div>
                </div>
                <span
                  className="t-sw"
                  role="switch"
                  aria-checked="true"
                  aria-label="Bắt buộc nhập lý do"
                  tabIndex={-1}
                />
              </div>
              <div className="t-rule-row">
                <span className="t-rule-i" aria-hidden="true">
                  <Lock className="t-ic t-ic-s" />
                </span>
                <div>
                  <div className="t-rule-t">Mọi thao tác phân quyền vào audit log</div>
                  <div className="t-rule-d">
                    Ghi <code>identity.audit.read.global</code>, không xoá được.
                  </div>
                </div>
                <span
                  className="t-bd t-bd-plain"
                  style={{ borderColor: 'var(--t-dim)', color: 'var(--t-dim)' }}
                >
                  Cố định
                </span>
              </div>
            </div>
          </div>

          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Ma trận quyền của role</div>
                <div className="t-panel-x">
                  {selectedRole
                    ? `${selectedRole.name} · ${allPermissions.length} quyền trong catalog`
                    : 'Chọn một role để xem ma trận.'}
                </div>
              </div>
            </div>
            <div className="t-panel-bd t-panel-bd-tight">
              {selectedPermissionState?.loading && (
                <div className="admin-tree-empty">Đang tải ma trận…</div>
              )}
              {selectedPermissionState?.error && (
                <div className="admin-tree-error">{selectedPermissionState.error}</div>
              )}
              {selectedPermissionState &&
                !selectedPermissionState.loading &&
                !selectedPermissionState.error && (
                  <PermissionMatrix
                    permissions={allPermissions}
                    keys={selectedPermissionState.keys}
                    roleName={selectedRole!.name}
                  />
                )}
              {!selectedPermissionState && (
                <div className="t-empty">
                  <Info className="t-ic" aria-hidden="true" />
                  <h2>Chưa chọn role</h2>
                  <p>Bấm “Phân quyền” ở một role để dựng ma trận module × scope.</p>
                </div>
              )}
            </div>
          </div>
        </div>
      </div>

      {activeModal === 'create' && (
        <div className="modal-backdrop">
          <div
            className="modal t-modal-form"
            style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}
            role="dialog"
            aria-modal="true"
            aria-labelledby="create-role-title"
          >
            <h3 id="create-role-title">Tạo role</h3>
            <form onSubmit={handleCreate}>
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
              <div className="form-group">
                <SwitchField
                  id="role-system"
                  label="Vai trò hệ thống"
                  checked={isSystem}
                  onChange={setIsSystem}
                />
              </div>
              <div className="modal-actions">
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setActiveModal(null)}
                >
                  Hủy
                </button>
                <button type="submit" className="btn btn-primary">
                  Tạo role
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {activeModal === 'edit' && selectedRole && (
        <div className="modal-backdrop">
          <div
            className="modal t-modal-form"
            role="dialog"
            aria-modal="true"
            aria-labelledby="edit-role-title"
          >
            <h3 id="edit-role-title">Sửa vai trò · {selectedRole.name}</h3>
            <form onSubmit={handleEdit}>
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
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setActiveModal(null)}
                >
                  Hủy
                </button>
                <button type="submit" className="btn btn-primary">
                  Lưu thay đổi
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {activeModal === 'permissions' && selectedRole && (
        <div className="modal-backdrop">
          <div
            className="modal admin-permissions-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="role-permissions-title"
          >
            <h3 id="role-permissions-title">Quyền của vai trò · {selectedRole.name}</h3>
            {selectedPermissionState?.loading && (
              <div className="admin-tree-empty">Đang tải permission…</div>
            )}
            {selectedPermissionState?.error && (
              <div className="admin-tree-error">{selectedPermissionState.error}</div>
            )}
            {selectedPermissionState &&
              !selectedPermissionState.loading &&
              !selectedPermissionState.error && (
                <PermissionTree
                  permissions={allPermissions}
                  keys={selectedPermissionState.keys}
                  emptyText="Role chưa được gán permission."
                />
              )}
            <div className="admin-tree-add-row">
              <select
                className="form-select"
                value={addPermissionId}
                onChange={(event) => setAddPermissionId(event.target.value)}
              >
                <option value="">Chọn permission để thêm…</option>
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
            {selectedPermissionState?.keys.map((key) => {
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
            })}
            <div className="modal-actions">
              <button
                className="btn btn-secondary"
                type="button"
                onClick={() => setActiveModal(null)}
              >
                Đóng
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
