import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Ban, Check, Info, Lock, Plus, ShieldCheck, Trash2, X } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError, useAuth } from '../../shared/auth';
import { identityScopeLabel } from '../identityLabels';
import { DataState, Modal, PageHeader, StatusBadge } from '../ui';
import { AdminButton, AdminTextArea, AdminTextField } from '../ui/arc';
import '../workspace-identity.css';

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
  const { session } = useAuth();
  const privilegedMfaRequired = session?.privilegedMfaRequired !== false;
  const [roles, setRoles] = useState<RoleDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [query, setQuery] = useState('');
  const [scopeFilter, setScopeFilter] = useState('all');
  const [typeFilter, setTypeFilter] = useState('all');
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
      const term = query.trim().toLocaleLowerCase('vi-VN');
      if (scopeFilter !== 'all' && role.scope !== scopeFilter) continue;
      if (typeFilter !== 'all' && role.isSystem !== (typeFilter === 'system')) continue;
      if (
        term &&
        ![role.name, role.description ?? ''].some((value) =>
          value.toLocaleLowerCase('vi-VN').includes(term)
        )
      )
        continue;
      const items = groups.get(role.scope) ?? [];
      items.push(role);
      groups.set(role.scope, items);
    }
    return [...groups.entries()].sort(([left], [right]) => left.localeCompare(right));
  }, [roles, query, scopeFilter, typeFilter]);
  const selectedPermissionState = selectedRole ? rolePermissionStates[selectedRole.id] : undefined;

  return (
    <section className="t-stack ws-identity ws-roles">
      <PageHeader
        eyebrow="Identity"
        title="Vai trò"
        description={
          <>
            Ma trận vai trò × quyền dùng đúng key của hệ thống. Mọi thao tác gán quyền đều ghi vào
            nhật ký kiểm toán.
            <span className="t-hint block">
              Do seed catalog quản lý · tạo role tùy chỉnh để thay đổi quyền
            </span>
          </>
        }
        actions={
          <AdminButton
            variant="primary"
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
            Tạo role
          </AdminButton>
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
        <div className="t-fcell">
          <AdminTextField
            id="role-search"
            label="Tìm vai trò"
            type="search"
            placeholder="Tên hoặc mô tả vai trò"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
          />
        </div>
        <div className="t-fcell">
          <label className="t-lab" htmlFor="role-scope-filter">
            Phạm vi
          </label>
          <select
            id="role-scope-filter"
            className="form-select"
            value={scopeFilter}
            onChange={(event) => setScopeFilter(event.target.value)}
          >
            <option value="all">Mọi phạm vi</option>
            {[...new Set(roles.map((role) => role.scope))].map((value) => (
              <option key={value} value={value}>
                {identityScopeLabel(value)}
              </option>
            ))}
          </select>
        </div>
        <div className="t-fcell">
          <label className="t-lab" htmlFor="role-type-filter">
            Loại vai trò
          </label>
          <select
            id="role-type-filter"
            className="form-select"
            value={typeFilter}
            onChange={(event) => setTypeFilter(event.target.value)}
          >
            <option value="all">Mọi loại</option>
            <option value="system">Hệ thống</option>
            <option value="custom">Tùy chỉnh</option>
          </select>
        </div>
        {(query || scopeFilter !== 'all' || typeFilter !== 'all') && (
          <div className="t-fcell t-fcell-act">
            <AdminButton
              variant="secondary"
              type="button"
              onClick={() => {
                setQuery('');
                setScopeFilter('all');
                setTypeFilter('all');
              }}
            >
              Xóa bộ lọc
            </AdminButton>
          </div>
        )}
      </div>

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
              <DataState tone="loading" title="Đang tải cây role…" />
            ) : roleGroups.length === 0 ? (
              <DataState
                tone="empty"
                icon={<Info className="t-ic" />}
                title={roles.length ? 'Không tìm thấy vai trò phù hợp' : 'Chưa có role nào'}
                description={
                  roles.length
                    ? 'Đổi từ khóa hoặc bộ lọc để tìm lại.'
                    : 'Tạo role đầu tiên để bắt đầu phân quyền.'
                }
              />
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
                                  {role.isSystem && <StatusBadge tone="info">Hệ thống</StatusBadge>}
                                  {/* Chưa tải xong thì ẩn số, đừng vẽ "— quyền" như thể là 0. */}
                                  {state && !state.loading && !state.error && (
                                    <span className="admin-tree-count">
                                      {state.keys.length} quyền
                                    </span>
                                  )}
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
                              {!role.isSystem && (
                                <div className="admin-tree-role-actions">
                                  <AdminButton
                                    variant="secondary"
                                    size="sm"
                                    type="button"
                                    onClick={() => {
                                      setSelectedRole(role);
                                      setName(role.name);
                                      setDescription(role.description || '');
                                      setError(null);
                                      setActiveModal('edit');
                                    }}
                                  >
                                    Sửa
                                  </AdminButton>
                                  <AdminButton
                                    variant="secondary"
                                    size="sm"
                                    type="button"
                                    onClick={() => openPermissions(role)}
                                  >
                                    Phân quyền
                                  </AdminButton>
                                  <AdminButton
                                    variant="danger"
                                    size="sm"
                                    type="button"
                                    onClick={() => void handleDelete(role)}
                                  >
                                    <Trash2 className="t-ic t-ic-s" aria-hidden="true" />
                                    Xóa
                                  </AdminButton>
                                </div>
                              )}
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

        <div className="t-panel t-c5">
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
                  {privilegedMfaRequired
                    ? 'Duyệt sự kiện bắt buộc có MFA'
                    : 'Policy MFA khi duyệt đang tắt'}
                </div>
                <div className="t-rule-d">
                  {privilegedMfaRequired ? (
                    <>
                      Quyền <code>catalog.events.approve.global</code> chỉ chạy trên phiên đã xác
                      thực hai lớp.
                    </>
                  ) : (
                    <>
                      Quyền <code>catalog.events.approve.global</code> không yêu cầu MFA theo cấu
                      hình máy chủ hiện tại.
                    </>
                  )}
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

        {/* Ma trận rộng 1000px nên phải chiếm cả hàng (t-c12), không nhét vào
            cột 470px của t-c5 — nếu không nửa phải chỉ tới được bằng cuộn ngang. */}
        <div className="t-panel t-c12">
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
              <DataState tone="loading" title="Đang tải ma trận…" />
            )}
            {selectedPermissionState?.error && (
              <DataState
                tone="error"
                title="Không dựng được ma trận"
                description={selectedPermissionState.error}
              />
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
              <DataState
                tone="empty"
                icon={<Info className="t-ic" />}
                title="Chưa chọn role"
                description="Bấm “Phân quyền” ở một role để dựng ma trận module × scope."
              />
            )}
          </div>
        </div>
      </div>

      <Modal open={activeModal === 'create'} onClose={closeModal} title="Tạo role" size="form">
        <form onSubmit={handleCreate}>
          <ModalError message={error} />
          <AdminTextField
            id="role-name"
            label="Tên vai trò"
            value={name}
            onChange={(event) => setName(event.target.value)}
            required
            placeholder="Ví dụ: organizer_admin"
          />
          <AdminTextArea
            id="role-description"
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
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="submit">
              Tạo role
            </AdminButton>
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
          <AdminTextField
            id="role-edit-name"
            label="Tên vai trò"
            value={name}
            onChange={(event) => setName(event.target.value)}
            required
          />
          <AdminTextArea
            id="role-edit-description"
            label="Mô tả"
            value={description}
            onChange={(event) => setDescription(event.target.value)}
          />
          <div className="modal-actions">
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="submit">
              Lưu thay đổi
            </AdminButton>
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
          <AdminButton variant="secondary" type="button" onClick={closeModal}>
            Đóng
          </AdminButton>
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
                  <option value="">Chọn permission để thêm…</option>
                  {allPermissions.map((permission) => (
                    <option key={permission.id} value={permission.id}>
                      {permission.key} ({identityScopeLabel(permission.scope)})
                    </option>
                  ))}
                </select>
                <AdminButton
                  variant="primary"
                  type="button"
                  onClick={() => void handleAddPermission()}
                  disabled={!addPermissionId}
                >
                  Thêm
                </AdminButton>
              </div>
              {/* Danh sách chip là phần thao tác được; cây đọc trước đây
                  hiển thị lại đúng những key này nên đã bỏ. */}
              {selectedPermissionState.keys.length === 0 ? (
                <div className="admin-tree-empty">Role chưa được gán permission.</div>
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
