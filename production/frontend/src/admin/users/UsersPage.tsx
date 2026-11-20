import React, { useCallback, useEffect, useState } from 'react';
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
import { Modal, StatusBadge, type Tone } from '../ui';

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

/** Giá trị mặc định của ô "Thời lượng khóa"; reset về đây mỗi lần mở hộp thoại. */
const DEFAULT_LOCK_MINUTES = 30;

/**
 * Nhãn + tone của từng trạng thái. Status lạ (backend thêm giá trị mới)
 * rơi về badge trung tính có in giá trị thô, không phải ô trống.
 */
const STATUS_META: Record<string, { tone: Tone; label: string } | undefined> = {
  active: { tone: 'success', label: 'Đang hoạt động' },
  locked: { tone: 'warning', label: 'Tạm khóa' },
  banned: { tone: 'danger', label: 'Bị cấm' },
  disabled: { tone: 'neutral', label: 'Đã vô hiệu hóa' },
};

type ActionModal = 'edit' | 'lock' | 'ban' | 'disable' | 'assignments';

/**
 * Phản hồi inline cho thân modal. Trước đây trang dùng alert() (chặn luồng,
 * không đọc được) và banner của trang lại nằm DƯỚI backdrop của modal.
 */
function InlineFeedback({ error, notice }: { error: string | null; notice: string | null }) {
  if (!error && !notice) return null;
  return (
    <>
      {error ? (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      ) : null}
      {notice ? (
        <div className="ui-success-banner" role="status">
          {notice}
        </div>
      ) : null}
    </>
  );
}

export function UsersPage() {
  const confirm = useConfirm();
  const [users, setUsers] = useState<UserDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [selectedUser, setSelectedUser] = useState<UserDto | null>(null);
  const [actionMenu, setActionMenu] = useState<{
    user: UserDto;
    top: number;
    right: number;
  } | null>(null);

  // Action Modals
  const [activeModal, setActiveModal] = useState<ActionModal | null>(null);
  const [lockMinutes, setLockMinutes] = useState(DEFAULT_LOCK_MINUTES);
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
      setError(err instanceof Error ? err.message : 'Không tải được danh sách người dùng');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadUsers();
  }, [loadUsers]);

  /**
   * `reason` và `lockMinutes` dùng chung cho cả ba hộp thoại khóa/cấm/vô hiệu
   * hóa. Trước đây chúng chỉ được set ở trang nên lý do đã gõ rồi bấm Hủy vẫn
   * còn đó và bị điền sẵn (rồi ghi vào audit log) ở hộp thoại kế tiếp.
   */
  const resetActionForm = useCallback(() => {
    setReason('');
    setLockMinutes(DEFAULT_LOCK_MINUTES);
  }, []);

  const closeModal = useCallback(() => {
    setActiveModal(null);
    resetActionForm();
    setError(null);
    setNotice(null);
  }, [resetActionForm]);

  const openActionModal = useCallback(
    (modal: ActionModal, user: UserDto) => {
      setSelectedUser(user);
      resetActionForm();
      setError(null);
      setNotice(null);
      if (modal === 'edit') {
        setEditDisplayName(user.displayName);
        setEditEmail(user.email);
      }
      setActiveModal(modal);
    },
    [resetActionForm]
  );

  // Popover row-action: Esc đóng được như một menu thật.
  useEffect(() => {
    if (!actionMenu) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setActionMenu(null);
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [actionMenu]);

  const loadAssignments = async (user: UserDto) => {
    setError(null);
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
      setError(
        'Không tải được phân quyền: ' + (err instanceof Error ? err.message : 'lỗi không xác định')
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
      closeModal();
      loadUsers();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        // loadUsers() xoá error trước, nên set sau để thông báo xung đột còn hiện.
        loadUsers();
        setError('Dữ liệu người dùng đã bị thay đổi bởi thao tác khác. Đang tải lại…');
      } else {
        setError('Lỗi: ' + (err instanceof Error ? err.message : 'Không sửa được người dùng'));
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
      closeModal();
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Khóa tài khoản thất bại');
    }
  };

  const handleUnlock = async (user: UserDto) => {
    if (!(await confirm({ title: 'Mở khóa người dùng?', description: `Mở khóa ${user.email}?`, confirmLabel: 'Mở khóa' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unlock`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Mở khóa thất bại');
    }
  };

  const handleBan = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/ban`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      closeModal();
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Cấm tài khoản thất bại');
    }
  };

  const handleUnban = async (user: UserDto) => {
    if (!(await confirm({ title: 'Bỏ cấm người dùng?', description: `Bỏ cấm ${user.email}?`, confirmLabel: 'Bỏ cấm' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unban`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Bỏ cấm thất bại');
    }
  };

  const handleDisable = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/disable`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      closeModal();
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Vô hiệu hóa thất bại');
    }
  };

  const handleEnable = async (user: UserDto) => {
    if (!(await confirm({ title: 'Kích hoạt người dùng?', description: `Kích hoạt ${user.email}?`, confirmLabel: 'Kích hoạt' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/enable`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Kích hoạt thất bại');
    }
  };

  const handleRevokeSessions = async (user: UserDto) => {
    if (!(await confirm({ title: 'Thu hồi các phiên đang hoạt động?', description: `Đăng xuất ${user.email} khỏi tất cả phiên đang hoạt động?`, confirmLabel: 'Thu hồi phiên', tone: 'danger' }))) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/revoke-sessions`, { method: 'POST' });
      setNotice(`Đã thu hồi phiên của ${user.email}`);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Thu hồi phiên thất bại');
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
      setError(err instanceof Error ? err.message : 'Gán vai trò thất bại');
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
      setError(err instanceof Error ? err.message : 'Gỡ vai trò thất bại');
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
      setError(err instanceof Error ? err.message : 'Gán quyền thất bại');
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
      setError(err instanceof Error ? err.message : 'Gỡ quyền thất bại');
    }
  };

  const getStatusBadge = (user: UserDto) => {
    const meta = STATUS_META[user.status];
    if (!meta) return <StatusBadge tone="neutral">{user.status}</StatusBadge>;
    return <StatusBadge tone={meta.tone}>{meta.label}</StatusBadge>;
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
          <div className="t-cell-main">{u.displayName || 'Chưa có tên'}</div>
          <div className="t-cell-sub">{u.email}</div>
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Trạng thái',
      render: (u) => (
        <div>
          {getStatusBadge(u)}
          {u.lockedUntil ? (
            <div className="t-cell-dim">Đến {new Date(u.lockedUntil).toLocaleTimeString()}</div>
          ) : null}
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
          aria-haspopup="menu"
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
          <RefreshCw className={`t-ic t-ic-s${loading ? ' t-spin' : ''}`} aria-hidden="true" />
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

      {/* Cấp trang: lỗi tải danh sách và phản hồi thành công (không có hộp thoại nào mở). */}
      {!activeModal && error ? (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      ) : null}
      {!activeModal && notice ? (
        <div className="ui-success-banner" role="status">
          {notice}
        </div>
      ) : null}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Danh sách người dùng</div>
            <div className="t-panel-x">{users.length.toLocaleString()} tài khoản</div>
          </div>
        </div>
        {/* TODO: bảng chưa có ô tìm kiếm / sắp xếp / phân trang — danh sách
            render một lần từ /api/v1/identity/users. Tách thành feature riêng. */}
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
                      <p className="t-empty-t">Chưa có người dùng</p>
                      <button className="btn btn-secondary btn-sm" type="button" onClick={loadUsers}>
                        <RefreshCw className="t-ic t-ic-s" aria-hidden="true" />
                        Làm mới
                      </button>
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
      <Modal
        open={activeModal === 'edit' && selectedUser !== null}
        onClose={closeModal}
        title="Sửa hồ sơ người dùng"
        description={selectedUser?.email}
        size="form"
        footer={
          <>
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="submit" form="users-edit-form" className="btn btn-primary">
              Lưu thay đổi
            </button>
          </>
        }
      >
        <form id="users-edit-form" onSubmit={handleEdit}>
          <InlineFeedback error={error} notice={notice} />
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
        </form>
      </Modal>

      {/* Lock User Modal */}
      <Modal
        open={activeModal === 'lock' && selectedUser !== null}
        onClose={closeModal}
        title="Khóa tài khoản"
        description={selectedUser?.email}
        size="form"
        footer={
          <>
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="button" className="btn btn-primary" onClick={handleLock}>
              Khóa tài khoản
            </button>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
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
      </Modal>

      {/* Ban User Modal */}
      <Modal
        open={activeModal === 'ban' && selectedUser !== null}
        onClose={closeModal}
        title="Cấm tài khoản"
        description={selectedUser?.email}
        size="form"
        footer={
          <>
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="button" className="btn btn-danger" onClick={handleBan}>
              Cấm tài khoản
            </button>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
        <InputField
          label="Lý do"
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          placeholder="Vi phạm chính sách"
        />
      </Modal>

      {/* Disable User Modal */}
      <Modal
        open={activeModal === 'disable' && selectedUser !== null}
        onClose={closeModal}
        title="Vô hiệu hóa tài khoản"
        description={selectedUser?.email}
        size="form"
        footer={
          <>
            <button type="button" className="btn btn-secondary" onClick={closeModal}>
              Hủy
            </button>
            <button type="button" className="btn btn-danger" onClick={handleDisable}>
              Vô hiệu hóa
            </button>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
        <InputField
          label="Lý do"
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          placeholder="Tài khoản không hoạt động"
        />
      </Modal>

      {/* User Assignments Modal */}
      <Modal
        open={activeModal === 'assignments' && selectedUser !== null}
        onClose={closeModal}
        title="Vai trò và quyền"
        description={selectedUser?.email}
        size="form"
        footer={
          <button type="button" className="btn btn-secondary" onClick={closeModal}>
            Đóng
          </button>
        }
      >
        <InlineFeedback error={error} notice={notice} />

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
      </Modal>

      {actionMenu &&
        createPortal(
          <div className="t-user-action-layer" onMouseDown={() => setActionMenu(null)}>
            <div
              className="t-user-action-popover"
              style={{ top: actionMenu.top, right: actionMenu.right }}
              role="menu"
              aria-label={`Thao tác với ${actionMenu.user.displayName}`}
              onMouseDown={(event) => event.stopPropagation()}
            >
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                role="menuitem"
                onClick={() => {
                  openActionModal('edit', actionMenu.user);
                  setActionMenu(null);
                }}
              >
                <Pencil className="t-ic t-ic-s" aria-hidden="true" /> Sửa
              </button>
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                role="menuitem"
                onClick={() => {
                  loadAssignments(actionMenu.user);
                  openActionModal('assignments', actionMenu.user);
                  setActionMenu(null);
                }}
              >
                <KeyRound className="t-ic t-ic-s" aria-hidden="true" /> Phân quyền
              </button>
              {actionMenu.user.status === 'locked' ? (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  role="menuitem"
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
                  role="menuitem"
                  onClick={() => {
                    openActionModal('lock', actionMenu.user);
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
                  role="menuitem"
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
                  role="menuitem"
                  onClick={() => {
                    openActionModal('ban', actionMenu.user);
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
                  role="menuitem"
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
                  role="menuitem"
                  onClick={() => {
                    openActionModal('disable', actionMenu.user);
                    setActionMenu(null);
                  }}
                >
                  <UserRoundX className="t-ic t-ic-s" aria-hidden="true" /> Vô hiệu hóa
                </button>
              )}
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                role="menuitem"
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