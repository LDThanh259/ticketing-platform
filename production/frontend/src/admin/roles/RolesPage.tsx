import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';
import { Card } from '../../components/card/Card';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
import { InputField } from '../../components/fields/InputField';
import { SwitchField } from '../../components/fields/SwitchField';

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
  if (keys.length === 0) return <div className="admin-tree-empty admin-tree-nested-empty">{emptyText}</div>;

  const byModule = new Map<string, PermissionDto[]>();
  for (const permission of permissions) {
    if (!keys.includes(permission.key)) continue;
    const modulePermissions = byModule.get(permission.module) ?? [];
    modulePermissions.push(permission);
    byModule.set(permission.module, modulePermissions);
  }
  const unknownKeys = keys.filter((key) => !permissions.some((permission) => permission.key === key));

  return (
    <div className="admin-tree admin-tree-permission-tree">
      {[...byModule.entries()]
        .sort(([left], [right]) => left.localeCompare(right))
        .map(([moduleName, modulePermissions]) => (
          <div className="admin-tree-module" key={moduleName}>
            <div className="admin-tree-node admin-tree-module-node">
              <span className="admin-tree-icon" aria-hidden="true">▦</span>
              <span className="admin-tree-label">{moduleName}</span>
              <span className="admin-tree-count">{modulePermissions.length} quyền</span>
            </div>
            <ul className="admin-tree-list">
              {modulePermissions
                .sort((left, right) => left.key.localeCompare(right.key))
                .map((permission) => (
                  <li className="admin-tree-leaf" key={permission.id}>
                    <span className="admin-tree-leaf-icon" aria-hidden="true">🔑</span>
                    <div className="admin-tree-leaf-copy">
                      <code className="admin-tree-key">{permission.key}</code>
                      {permission.description && <span>{permission.description}</span>}
                    </div>
                    <span className="admin-tree-scope-badge">{permission.scope}</span>
                  </li>
                ))}
            </ul>
          </div>
        ))}
      {unknownKeys.length > 0 && (
        <div className="admin-tree-unknown">
          <span>{unknownKeys.length} permission không còn trong catalog:</span>
          {unknownKeys.map((key) => <code className="admin-tree-key" key={key}>{key}</code>)}
        </div>
      )}
    </div>
  );
}

export function RolesPage() {
  const [roles, setRoles] = useState<RoleDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selectedRole, setSelectedRole] = useState<RoleDto | null>(null);
  const [activeModal, setActiveModal] = useState<'create' | 'edit' | 'permissions' | null>(null);

  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [scope, setScope] = useState('global');
  const [isSystem, setIsSystem] = useState(false);
  const [rolePermissionStates, setRolePermissionStates] = useState<Record<string, RolePermissionState>>({});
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
    if (!window.confirm(`Delete role ${role.name}?`)) return;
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
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}/permissions/${permission.id}`, { method: 'DELETE' });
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
    <div className="admin-page-stack">
      <div className="page-header">
        <div>
          <h2 className="page-title">Role & permission tree</h2>
          <p className="page-subtitle">Mở rộng role để xem permission theo module, scope và key.</p>
        </div>
        <button
          className="btn btn-primary"
          type="button"
          onClick={() => {
            setName('');
            setDescription('');
            setScope('global');
            setIsSystem(false);
            setActiveModal('create');
          }}
        >
          ➕ Tạo role
        </button>
      </div>

      <div className="stat-grid">
        <MiniStatistics name="Tổng roles" value={roles.length.toLocaleString()} startContent={<IconBox>🛡️</IconBox>} />
        <MiniStatistics name="System roles" value={systemRoleCount.toLocaleString()} startContent={<IconBox>⚙️</IconBox>} />
        <MiniStatistics name="Org-scoped" value={orgScopeCount.toLocaleString()} startContent={<IconBox>🏢</IconBox>} />
      </div>

      {error && <div className="ui-error-banner" role="alert">{error}</div>}

      <Card className="admin-tree-card">
        <div className="admin-tree-header">
          <div>
            <h3 className="card-heading">Phân cấp truy cập</h3>
            <p className="page-subtitle">Scope → Role → Module → Permission key</p>
          </div>
          <span className="admin-tree-legend">Nhấn để mở/đóng nhánh</span>
        </div>

        {loading ? (
          <div className="admin-tree-empty">Đang tải cây role…</div>
        ) : roles.length === 0 ? (
          <div className="admin-tree-empty">Chưa có role nào.</div>
        ) : (
          <div className="admin-tree" role="tree" aria-label="Cây role và permission">
            {roleGroups.map(([scopeName, scopeRoles]) => (
              <details className="admin-tree-scope" key={scopeName} open>
                <summary className="admin-tree-node admin-tree-scope-node">
                  <span className="admin-tree-chevron" aria-hidden="true">▾</span>
                  <span className="admin-tree-icon" aria-hidden="true">◈</span>
                  <span className="admin-tree-label">{scopeName}</span>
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
                              setExpandedRoleIds((current) => ({ ...current, [role.id]: isOpen }));
                              if (isOpen && !state?.loading && !state?.loaded) {
                                void loadRolePermissions(role);
                              }
                            }}
                          >
                            <summary className="admin-tree-node admin-tree-role-node">
                              <span className="admin-tree-chevron" aria-hidden="true">▾</span>
                              <span className="admin-tree-icon" aria-hidden="true">🛡️</span>
                              <span className="admin-tree-label">{role.name}</span>
                              {role.isSystem && <span className="admin-tree-tag">system</span>}
                              <span className="admin-tree-count">{state?.keys.length ?? '—'} quyền</span>
                            </summary>
                            <div className="admin-tree-children admin-tree-role-children">
                              {state?.loading && <div className="admin-tree-empty admin-tree-nested-empty">Đang tải permission…</div>}
                              {state?.error && <div className="admin-tree-error">{state.error}</div>}
                              {state && !state.loading && !state.error && (
                                <PermissionTree permissions={allPermissions} keys={state.keys} emptyText="Role chưa được gán permission." />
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
                            <button className="btn btn-secondary btn-sm" type="button" onClick={() => openPermissions(role)}>
                              Phân quyền
                            </button>
                            {!role.isSystem && (
                              <button className="btn btn-danger btn-sm" type="button" onClick={() => void handleDelete(role)}>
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
      </Card>

      {activeModal === 'create' && (
        <div className="modal-backdrop">
          <div className="modal" role="dialog" aria-modal="true" aria-labelledby="create-role-title">
            <h3 id="create-role-title">Tạo role</h3>
            <form onSubmit={handleCreate}>
              <InputField label="Role Name" value={name} onChange={(event) => setName(event.target.value)} required placeholder="e.g. organizer_admin" />
              <InputField label="Description" value={description} onChange={(event) => setDescription(event.target.value)} placeholder="Mô tả role" />
              <div className="form-group">
                <label className="form-label" htmlFor="role-scope">Scope</label>
                <select id="role-scope" className="form-select" value={scope} onChange={(event) => setScope(event.target.value)}>
                  <option value="global">global</option>
                  <option value="organization">organization</option>
                </select>
              </div>
              <div className="form-group"><SwitchField id="role-system" label="System Role" checked={isSystem} onChange={setIsSystem} /></div>
              <div className="modal-actions">
                <button type="button" className="btn btn-secondary" onClick={() => setActiveModal(null)}>Hủy</button>
                <button type="submit" className="btn btn-primary">Tạo role</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {activeModal === 'edit' && selectedRole && (
        <div className="modal-backdrop">
          <div className="modal" role="dialog" aria-modal="true" aria-labelledby="edit-role-title">
            <h3 id="edit-role-title">Sửa role ({selectedRole.name})</h3>
            <form onSubmit={handleEdit}>
              <InputField label="Role Name" value={name} onChange={(event) => setName(event.target.value)} required />
              <InputField label="Description" value={description} onChange={(event) => setDescription(event.target.value)} />
              <div className="modal-actions">
                <button type="button" className="btn btn-secondary" onClick={() => setActiveModal(null)}>Hủy</button>
                <button type="submit" className="btn btn-primary">Lưu thay đổi</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {activeModal === 'permissions' && selectedRole && (
        <div className="modal-backdrop">
          <div className="modal admin-permissions-modal" role="dialog" aria-modal="true" aria-labelledby="role-permissions-title">
            <h3 id="role-permissions-title">Permission của role: {selectedRole.name}</h3>
            {selectedPermissionState?.loading && <div className="admin-tree-empty">Đang tải permission…</div>}
            {selectedPermissionState?.error && <div className="admin-tree-error">{selectedPermissionState.error}</div>}
            {selectedPermissionState && !selectedPermissionState.loading && !selectedPermissionState.error && (
              <PermissionTree permissions={allPermissions} keys={selectedPermissionState.keys} emptyText="Role chưa được gán permission." />
            )}
            <div className="admin-tree-add-row">
              <select className="form-select" value={addPermissionId} onChange={(event) => setAddPermissionId(event.target.value)}>
                <option value="">Chọn permission để thêm…</option>
                {allPermissions.map((permission) => <option key={permission.id} value={permission.id}>{permission.key} ({permission.scope})</option>)}
              </select>
              <button className="btn btn-primary" type="button" onClick={() => void handleAddPermission()} disabled={!addPermissionId}>Thêm</button>
            </div>
            {selectedPermissionState?.keys.map((key) => {
              const permission = allPermissions.find((item) => item.key === key);
              return permission ? (
                <button className="admin-tree-remove" type="button" key={key} onClick={() => void handleRemovePermission(key)}>
                  <span>{key}</span><span aria-hidden="true">×</span>
                </button>
              ) : null;
            })}
            <div className="modal-actions"><button className="btn btn-secondary" type="button" onClick={() => setActiveModal(null)}>Đóng</button></div>
          </div>
        </div>
      )}
    </div>
  );
}
