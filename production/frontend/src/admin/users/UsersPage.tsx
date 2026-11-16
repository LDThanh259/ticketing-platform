import React, { useEffect, useState, useCallback } from 'react';
import { createPortal } from 'react-dom';
import {
  Ban,
  KeyRound,
  LockKeyhole,
  Pencil,
  RefreshCw,
  ShieldOff,
  UserRound,
  UserRoundX,
  UserRoundCheck,
  DoorOpen,
} from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';
import { InputField } from '../../components/fields/InputField';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { LoadingState } from '../../components/ui/LoadingState';
import { useConfirm } from '../../components/ui/ConfirmDialog';

export interface UserDto {
  id: string;
  email: string;
  displayName: string;
  status: 'active' | 'locked' | 'banned' | 'disabled';
  lockedUntil?: string;
  lastLoginAt?: string;
  failedLoginCount: number;
  rowVersion: number;
  createdAt: string;
}

export interface UserRoleAssignment {
  userId: string;
  roleId: string;
  roleName: string;
  orgId?: string;
}

export interface UserPermissionAssignment {
  userId: string;
  permissionId: string;
  permissionKey: string;
  effect: 'allow' | 'deny';
  orgId?: string;
}

export function UsersPage() {
  const confirm = useConfirm();
  const [users, setUsers] = useState<UserDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selectedUser, setSelectedUser] = useState<UserDto | null>(null);
  const [actionMenu, setActionMenu] = useState<{
    user: UserDto;
    top: number;
    right: number;
  } | null>(null);

  // Action Modals
  const [activeModal, setActiveModal] = useState<
    'edit' | 'lock' | 'ban' | 'disable' | 'assignments' | null
  >(null);
  const [lockMinutes, setLockMinutes] = useState(30);
  const [reason, setReason] = useState('');
  const [editDisplayName, setEditDisplayName] = useState('');
  const [editEmail, setEditEmail] = useState('');

  // Assignments
  const [userRoles, setUserRoles] = useState<UserRoleAssignment[]>([]);
  const [userPermissions, setUserPermissions] = useState<UserPermissionAssignment[]>([]);
  const [allRoles, setAllRoles] = useState<{ id: string; name: string }[]>([]);
  const [allPermissions, setAllPermissions] = useState<{ id: string; key: string }[]>([]);
  const [assignRoleId, setAssignRoleId] = useState('');
  const [assignPermId, setAssignPermId] = useState('');
  const [assignPermEffect, setAssignPermEffect] = useState<'allow' | 'deny'>('allow');

  const loadUsers = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<UserDto[]>('/api/v1/identity/users');
      setUsers(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load users');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadUsers();
  }, [loadUsers]);

  const loadAssignments = async (user: UserDto) => {
    try {
      const [roles, perms, availableRoles, availablePerms] = await Promise.all([
        apiFetch<UserRoleAssignment[]>(`/api/v1/identity/users/${user.id}/roles`),
        apiFetch<UserPermissionAssignment[]>(`/api/v1/identity/users/${user.id}/permissions`),
        apiFetch<{ id: string; name: string }[]>('/api/v1/identity/roles?scope=global'),
        apiFetch<{ id: string; key: string }[]>('/api/v1/identity/permissions'),
      ]);
      setUserRoles(roles);
      setUserPermissions(perms);
      setAllRoles(availableRoles);
      setAllPermissions(availablePerms);
    } catch (err) {
      alert(
        'Failed to load assignments: ' + (err instanceof Error ? err.message : 'Unknown error')
      );
    }
  };

  const handleEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}`, {
        method: 'PATCH',
        body: JSON.stringify({
          displayName: editDisplayName,
          email: editEmail,
          expectedRowVersion: selectedUser.rowVersion,
        }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        alert('Conflict: Dữ liệu User đã bị thay đổi bởi thao tác khác. Đang tải lại...');
        loadUsers();
      } else {
        alert('Error: ' + (err instanceof Error ? err.message : 'Failed to edit user'));
      }
    }
  };

  const handleLock = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/lock`, {
        method: 'POST',
        body: JSON.stringify({ durationMinutes: lockMinutes, reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Lock failed');
    }
  };

  const handleUnlock = async (user: UserDto) => {
    if (!(await confirm({ title: 'Unlock user?', description: `Unlock ${user.email}?`, confirmLabel: 'Unlock' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unlock`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Unlock failed');
    }
  };

  const handleBan = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/ban`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Ban failed');
    }
  };

  const handleUnban = async (user: UserDto) => {
    if (!(await confirm({ title: 'Unban user?', description: `Remove the ban for ${user.email}?`, confirmLabel: 'Unban' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unban`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Unban failed');
    }
  };

  const handleDisable = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/disable`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Disable failed');
    }
  };

  const handleEnable = async (user: UserDto) => {
    if (!(await confirm({ title: 'Enable user?', description: `Enable ${user.email}?`, confirmLabel: 'Enable' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/enable`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Enable failed');
    }
  };

  const handleRevokeSessions = async (user: UserDto) => {
    if (!(await confirm({ title: 'Revoke active sessions?', description: `Sign ${user.email} out of all active sessions?`, confirmLabel: 'Revoke sessions', tone: 'danger' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/revoke-sessions`, { method: 'POST' });
      alert(`Sessions revoked for ${user.email}`);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Revoke failed');
    }
  };

  const handleAssignRole = async () => {
    if (!selectedUser || !assignRoleId) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/roles`, {
        method: 'POST',
        body: JSON.stringify({ roleId: assignRoleId }),
      });
      setAssignRoleId('');
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Assign role failed');
    }
  };

  const handleRemoveRole = async (roleId: string) => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/roles/${roleId}`, {
        method: 'DELETE',
      });
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Remove role failed');
    }
  };

  const handleAssignPermission = async () => {
    if (!selectedUser || !assignPermId) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId: assignPermId, effect: assignPermEffect }),
      });
      setAssignPermId('');
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Assign permission failed');
    }
  };

  const handleRemovePermission = async (permissionId: string) => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/permissions/${permissionId}`, {
        method: 'DELETE',
      });
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Remove permission failed');
    }
  };

  const getStatusBadge = (user: UserDto) => {
    switch (user.status) {
      case 'active':
        return <span className="badge badge-active">Đang hoạt động</span>;
      case 'locked':
        return <span className="badge badge-locked">Tạm khóa</span>;
      case 'banned':
        return <span className="badge badge-banned">Bị cấm</span>;
      case 'disabled':
        return <span className="badge badge-disabled">Đã vô hiệu hóa</span>;
    }
  };

  const activeCount = users.filter((u) => u.status === 'active').length;
  const lockedCount = users.filter((u) => u.status === 'locked').length;
  const bannedCount = users.filter((u) => u.status === 'banned').length;

  const columns: DataTableColumn<UserDto>[] = [
    {
      key: 'user',
      header: 'Người dùng',
      render: (u) => (
        <div>
          <div style={{ fontWeight: 600 }}>{u.displayName || 'Chưa có tên'}</div>
          <div style={{ fontSize: '0.8rem', color: 'var(--text-muted)' }}>{u.email}</div>
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Trạng thái',
      render: (u) => (
        <div>
          {getStatusBadge(u)}
          {u.lockedUntil && (
            <div style={{ fontSize: '0.75rem', color: 'var(--text-dim)', marginTop: '0.2rem' }}>
              Đến {new Date(u.lockedUntil).toLocaleTimeString()}
            </div>
          )}
        </div>
      ),
    },
    {
      key: 'failed',
      header: 'Đăng nhập lỗi',
      render: (u) => u.failedLoginCount,
    },
    {
      key: 'lastLogin',
      header: 'Đăng nhập gần nhất',
      render: (u) => (u.lastLoginAt ? new Date(u.lastLoginAt).toLocaleString() : 'Chưa từng'),
    },
    {
      key: 'created',
      header: 'Ngày tạo',
      render: (u) => new Date(u.createdAt).toLocaleDateString(),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (u) => (
        <button
          className="t-user-action-trigger"
          type="button"
          aria-label={`Thao tác với ${u.displayName}`}
          title="Thao tác"
          aria-expanded={actionMenu?.user.id === u.id}
          onClick={(event) => {
            const rect = event.currentTarget.getBoundingClientRect();
            const menuHeight = 270;
            const top =
              rect.bottom + menuHeight > window.innerHeight
                ? Math.max(8, rect.top - menuHeight - 4)
                : rect.bottom + 4;
            setActionMenu(
              actionMenu?.user.id === u.id
                ? null
                : { user: u, top, right: Math.max(8, window.innerWidth - rect.right) }
            );
          }}
        >
          <span aria-hidden="true">⋯</span>
        </button>
      ),
    },
  ];

  return (
    <section className="t-stack" aria-labelledby="users-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="users-title">
            Người dùng
          </h2>
          <p className="page-subtitle">Quản lý tài khoản, trạng thái và quyền truy cập.</p>
        </div>
        <button className="btn btn-secondary" type="button" onClick={loadUsers} disabled={loading}>
          <RefreshCw className="t-ic t-ic-s" aria-hidden="true" />
          {loading ? 'Đang tải…' : 'Làm mới'}
        </button>
      </div>

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng người dùng</span>
          <strong className="t-kpi-v">{users.length.toLocaleString()}</strong>
          <span className="t-kpi-d">Tài khoản hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang hoạt động</span>
          <strong className="t-kpi-v">{activeCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Có thể đăng nhập</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Tạm khóa</span>
          <strong className="t-kpi-v">{lockedCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Có thể mở khóa</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Bị cấm</span>
          <strong className="t-kpi-v">{bannedCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Trạng thái cấm đăng nhập</span>
        </div>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Danh sách người dùng</div>
            <div className="t-panel-x">{users.length.toLocaleString()} tài khoản</div>
          </div>
        </div>
        <div className="t-tbl-wrap">
          <table className="t-tbl t-users-table">
            <caption className="t-sr">Danh sách tài khoản người dùng</caption>
            <thead>
              <tr>
                {columns.map((column) => (
                  <th key={column.key} scope="col">
                    {column.header}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {loading ? (
                <tr>
                  <td colSpan={columns.length}>
                    <LoadingState label="Đang tải người dùng…" />
                  </td>
                </tr>
              ) : users.length === 0 ? (
                <tr>
                  <td colSpan={columns.length}>
                    <div className="t-empty">
                      <UserRound className="t-ic" aria-hidden="true" />
                      <h2>Chưa có người dùng</h2>
                    </div>
                  </td>
                </tr>
              ) : (
                users.map((user) => (
                  <tr key={user.id}>
                    {columns.map((column) => (
                      <td key={column.key}>{column.render(user)}</td>
                    ))}
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Edit User Modal */}
      {activeModal === 'edit' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}>
            <h3>Sửa hồ sơ người dùng</h3>
            <form onSubmit={handleEdit}>
              <InputField
                label="Tên hiển thị"
                value={editDisplayName}
                onChange={(e) => setEditDisplayName(e.target.value)}
                required
              />
              <InputField
                label="Địa chỉ email"
                type="email"
                value={editEmail}
                onChange={(e) => setEditEmail(e.target.value)}
                required
              />
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'flex-end',
                  gap: '0.5rem',
                  marginTop: '1.5rem',
                }}
              >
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

      {/* Lock User Modal */}
      {activeModal === 'lock' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}>
            <h3>Khóa tài khoản · {selectedUser.email}</h3>
            <InputField
              label="Thời lượng khóa (phút)"
              type="number"
              value={lockMinutes}
              onChange={(e) => setLockMinutes(Number(e.target.value))}
              min={1}
            />
            <InputField
              label="Lý do"
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              placeholder="Hoạt động đáng ngờ"
            />
            <div
              style={{
                display: 'flex',
                justifyContent: 'flex-end',
                gap: '0.5rem',
                marginTop: '1.5rem',
              }}
            >
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Hủy
              </button>
              <button className="btn btn-primary" onClick={handleLock}>
                Khóa tài khoản
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Ban User Modal */}
      {activeModal === 'ban' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}>
            <h3>Cấm tài khoản · {selectedUser.email}</h3>
            <InputField
              label="Lý do"
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              placeholder="Vi phạm chính sách"
            />
            <div
              style={{
                display: 'flex',
                justifyContent: 'flex-end',
                gap: '0.5rem',
                marginTop: '1.5rem',
              }}
            >
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Hủy
              </button>
              <button className="btn btn-danger" onClick={handleBan}>
                Cấm tài khoản
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Disable User Modal */}
      {activeModal === 'disable' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}>
            <h3>Vô hiệu hóa tài khoản · {selectedUser.email}</h3>
            <InputField
              label="Lý do"
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              placeholder="Tài khoản không hoạt động"
            />
            <div
              style={{
                display: 'flex',
                justifyContent: 'flex-end',
                gap: '0.5rem',
                marginTop: '1.5rem',
              }}
            >
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Hủy
              </button>
              <button className="btn btn-secondary" onClick={handleDisable}>
                Vô hiệu hóa
              </button>
            </div>
          </div>
        </div>
      )}

      {/* User Assignments Modal */}
      {activeModal === 'assignments' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}>
            <h3>Vai trò và quyền · {selectedUser.email}</h3>

            <div style={{ marginBottom: '1.5rem' }}>
              <h4>Vai trò toàn hệ thống</h4>
              <div className="filter-row" style={{ marginBottom: '1rem' }}>
                <select
                  className="form-select"
                  value={assignRoleId}
                  onChange={(e) => setAssignRoleId(e.target.value)}
                >
                  <option value="">Chọn vai trò để gán…</option>
                  {allRoles.map((r) => (
                    <option key={r.id} value={r.id}>
                      {r.name}
                    </option>
                  ))}
                </select>
                <button className="btn btn-primary" type="button" onClick={handleAssignRole}>
                  Gán vai trò
                </button>
              </div>

              <div className="badge-list">
                {userRoles.length === 0 ? (
                  <span className="empty-hint">Chưa gán vai trò toàn hệ thống</span>
                ) : (
                  userRoles.map((ur) => (
                    <button
                      key={ur.roleId}
                      className="badge badge-active badge-removable"
                      type="button"
                      aria-label={`Gỡ vai trò ${ur.roleName}`}
                      onClick={() => handleRemoveRole(ur.roleId)}
                    >
                      {ur.roleName} <span aria-hidden="true">×</span>
                    </button>
                  ))
                )}
              </div>
            </div>

            <div>
              <h4>Quyền gán riêng</h4>
              <div className="filter-row" style={{ marginBottom: '1rem' }}>
                <select
                  className="form-select"
                  value={assignPermId}
                  onChange={(e) => setAssignPermId(e.target.value)}
                >
                  <option value="">Chọn quyền…</option>
                  {allPermissions.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.key}
                    </option>
                  ))}
                </select>
                <select
                  className="form-select"
                  style={{ width: '120px' }}
                  value={assignPermEffect}
                  onChange={(e) => setAssignPermEffect(e.target.value as 'allow' | 'deny')}
                >
                  <option value="allow">Cho phép</option>
                  <option value="deny">Từ chối</option>
                </select>
                <button className="btn btn-primary" type="button" onClick={handleAssignPermission}>
                  Gán quyền
                </button>
              </div>

              <div className="badge-list">
                {userPermissions.length === 0 ? (
                  <span className="empty-hint">Chưa có quyền gán riêng</span>
                ) : (
                  userPermissions.map((up) => (
                    <button
                      key={up.permissionId}
                      className={`badge ${up.effect === 'allow' ? 'badge-active' : 'badge-banned'} badge-removable`}
                      type="button"
                      aria-label={`Gỡ quyền ${up.permissionKey}`}
                      onClick={() => handleRemovePermission(up.permissionId)}
                    >
                      {up.permissionKey} ({up.effect === 'allow' ? 'Cho phép' : 'Từ chối'}){' '}
                      <span aria-hidden="true">×</span>
                    </button>
                  ))
                )}
              </div>
            </div>

            <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '1.5rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>
                Đóng
              </button>
            </div>
          </div>
        </div>
      )}

      {actionMenu &&
        createPortal(
          <div className="t-user-action-layer" onMouseDown={() => setActionMenu(null)}>
            <div
              className="t-user-action-popover"
              style={{ top: actionMenu.top, right: actionMenu.right }}
              aria-label={`Thao tác với ${actionMenu.user.displayName}`}
              onMouseDown={(event) => event.stopPropagation()}
            >
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                onClick={() => {
                  setSelectedUser(actionMenu.user);
                  setEditDisplayName(actionMenu.user.displayName);
                  setEditEmail(actionMenu.user.email);
                  setActiveModal('edit');
                  setActionMenu(null);
                }}
              >
                <Pencil className="t-ic t-ic-s" aria-hidden="true" /> Sửa
              </button>
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                onClick={() => {
                  setSelectedUser(actionMenu.user);
                  loadAssignments(actionMenu.user);
                  setActiveModal('assignments');
                  setActionMenu(null);
                }}
              >
                <KeyRound className="t-ic t-ic-s" aria-hidden="true" /> Phân quyền
              </button>
              {actionMenu.user.status === 'locked' ? (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => {
                    handleUnlock(actionMenu.user);
                    setActionMenu(null);
                  }}
                >
                  <ShieldOff className="t-ic t-ic-s" aria-hidden="true" /> Mở khóa
                </button>
              ) : (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => {
                    setSelectedUser(actionMenu.user);
                    setActiveModal('lock');
                    setActionMenu(null);
                  }}
                >
                  <LockKeyhole className="t-ic t-ic-s" aria-hidden="true" /> Khóa
                </button>
              )}
              {actionMenu.user.status === 'banned' ? (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => {
                    handleUnban(actionMenu.user);
                    setActionMenu(null);
                  }}
                >
                  <UserRoundCheck className="t-ic t-ic-s" aria-hidden="true" /> Bỏ cấm
                </button>
              ) : (
                <button
                  className="btn btn-danger btn-sm"
                  type="button"
                  onClick={() => {
                    setSelectedUser(actionMenu.user);
                    setActiveModal('ban');
                    setActionMenu(null);
                  }}
                >
                  <Ban className="t-ic t-ic-s" aria-hidden="true" /> Cấm
                </button>
              )}
              {actionMenu.user.status === 'disabled' ? (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => {
                    handleEnable(actionMenu.user);
                    setActionMenu(null);
                  }}
                >
                  <UserRoundCheck className="t-ic t-ic-s" aria-hidden="true" /> Kích hoạt
                </button>
              ) : (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => {
                    setSelectedUser(actionMenu.user);
                    setActiveModal('disable');
                    setActionMenu(null);
                  }}
                >
                  <UserRoundX className="t-ic t-ic-s" aria-hidden="true" /> Vô hiệu hóa
                </button>
              )}
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                onClick={() => {
                  handleRevokeSessions(actionMenu.user);
                  setActionMenu(null);
                }}
              >
                <DoorOpen className="t-ic t-ic-s" aria-hidden="true" /> Thu hồi phiên
              </button>
            </div>
          </div>,
          document.body
        )}
    </section>
  );
}
