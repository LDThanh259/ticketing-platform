import React, { useCallback, useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  Ban,
  KeyRound,
  LockKeyhole,
  Pencil,
  RefreshCw,
  ShieldOff,
  UserRound,
  UserRoundPlus,
  UserRoundX,
  UserRoundCheck,
  DoorOpen,
} from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { Modal, Pagination, StatusBadge, type Tone } from '../ui';
import { AdminButton, AdminTextArea, AdminTextField } from '../ui/arc';
import '../workspace-identity.css';

const USER_PAGE_SIZE = 20;
type UserSortKey = 'name' | 'failed' | 'lastLogin' | 'created';

export interface UserDto {
  id: string;
  email: string;
  displayName: string;
  status: 'active' | 'locked' | 'banned' | 'disabled' | 'pending';
  lockedUntil?: string;
  lastLoginAt?: string;
  failedLoginCount: number;
  rowVersion: number;
  createdAt: string;
  emailConfirmed?: boolean;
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
  pending: { tone: 'warning', label: 'Chờ xác thực email' },
};

type ActionModal = 'details' | 'create' | 'edit' | 'lock' | 'ban' | 'disable' | 'assignments';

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
  const pageRef = useRef<HTMLElement>(null);
  const actionMenuRef = useRef<HTMLDivElement>(null);
  const actionTriggerRef = useRef<HTMLButtonElement | null>(null);
  const confirm = useConfirm();
  const [users, setUsers] = useState<UserDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [totalCount, setTotalCount] = useState(0);
  const [matchedCount, setMatchedCount] = useState(0);
  const [statusCounts, setStatusCounts] = useState({ active: 0, locked: 0, banned: 0 });
  const [searchDraft, setSearchDraft] = useState('');
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState('');
  const [sortBy, setSortBy] = useState<UserSortKey>('created');
  const [descending, setDescending] = useState(true);
  const [page, setPage] = useState(1);
  const usersRequestSequence = useRef(0);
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
  const [creatingUser, setCreatingUser] = useState(false);
  const [createDisplayName, setCreateDisplayName] = useState('');
  const [createEmail, setCreateEmail] = useState('');
  const [createPassword, setCreatePassword] = useState('');

  // Assignments
  const [userRoles, setUserRoles] = useState<UserRoleAssignment[]>([]);
  const [userPermissions, setUserPermissions] = useState<UserPermissionAssignment[]>([]);
  const [allRoles, setAllRoles] = useState<{ id: string; name: string }[]>([]);
  const [allPermissions, setAllPermissions] = useState<{ id: string; key: string }[]>([]);
  const [assignRoleId, setAssignRoleId] = useState('');
  const [assignPermId, setAssignPermId] = useState('');
  const [assignPermEffect, setAssignPermEffect] = useState<'allow' | 'deny'>('allow');

  const loadUsers = useCallback(async () => {
    const sequence = ++usersRequestSequence.current;
    setLoading(true);
    setError(null);
    try {
      const params = new URLSearchParams({
        query,
        sort: sortBy,
        descending: String(descending),
        page: String(page),
        pageSize: String(USER_PAGE_SIZE),
      });
      if (statusFilter) params.set('status', statusFilter);
      const data = await apiFetch<{
        items: UserDto[];
        matched: number;
        page: number;
        total: number;
        active: number;
        locked: number;
        banned: number;
      }>(`/api/v1/identity/users/search?${params.toString()}`);
      if (sequence !== usersRequestSequence.current) return;
      setUsers(data.items);
      setMatchedCount(data.matched);
      setPage(data.page);
      setTotalCount(data.total);
      setStatusCounts({ active: data.active, locked: data.locked, banned: data.banned });
    } catch (err) {
      if (sequence === usersRequestSequence.current) {
        setError(err instanceof Error ? err.message : 'Không tải được danh sách người dùng');
      }
    } finally {
      if (sequence === usersRequestSequence.current) setLoading(false);
    }
  }, [descending, page, query, sortBy, statusFilter]);

  useEffect(() => {
    loadUsers();
  }, [loadUsers]);

  useEffect(() => {
    const timeout = window.setTimeout(() => {
      setPage(1);
      setQuery(searchDraft.trim());
    }, 250);
    return () => window.clearTimeout(timeout);
  }, [searchDraft]);

  const toggleSort = useCallback(
    (key: UserSortKey) => {
      setPage(1);
      if (sortBy === key) {
        setDescending((current) => !current);
      } else {
        setSortBy(key);
        setDescending(false);
      }
    },
    [sortBy]
  );

  const sortHeader = (key: UserSortKey, label: string) => (
    <th
      key={key}
      scope="col"
      aria-sort={sortBy === key ? (descending ? 'descending' : 'ascending') : undefined}
    >
      <button
        type="button"
        className="t-user-sort"
        onClick={() => toggleSort(key)}
        aria-label={`Sắp xếp theo ${label}${sortBy === key ? (descending ? ' giảm dần' : ' tăng dần') : ''}`}
      >
        {label}
        {sortBy === key ? <span aria-hidden="true">{descending ? ' ↓' : ' ↑'}</span> : null}
      </button>
    </th>
  );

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
    setCreatePassword('');
    setError(null);
    setNotice(null);
  }, [resetActionForm]);

  const openCreateUserModal = useCallback(() => {
    setCreateDisplayName('');
    setCreateEmail('');
    setCreatePassword('');
    setError(null);
    setNotice(null);
    setActiveModal('create');
  }, []);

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
    actionMenuRef.current?.querySelector<HTMLButtonElement>('[role="menuitem"]')?.focus();
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' || event.key === 'Tab') {
        if (event.key === 'Escape') event.preventDefault();
        setActionMenu(null);
        actionTriggerRef.current?.focus();
        return;
      }
      const items = [
        ...(actionMenuRef.current?.querySelectorAll<HTMLButtonElement>(
          '[role="menuitem"]:not(:disabled)'
        ) ?? []),
      ];
      if (!items.includes(document.activeElement as HTMLButtonElement)) return;
      const current = items.indexOf(document.activeElement as HTMLButtonElement);
      const next =
        event.key === 'ArrowDown'
          ? (current + 1) % items.length
          : event.key === 'ArrowUp'
            ? (current - 1 + items.length) % items.length
            : event.key === 'Home'
              ? 0
              : event.key === 'End'
                ? items.length - 1
                : null;
      if (next !== null) {
        event.preventDefault();
        items[next]?.focus();
      }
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

  const handleCreateUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (creatingUser) return;
    setCreatingUser(true);
    try {
      const created = await apiFetch<UserDto>('/api/v1/identity/users', {
        method: 'POST',
        body: JSON.stringify({
          email: createEmail.trim(),
          password: createPassword,
          displayName: createDisplayName.trim() || null,
        }),
      });
      setCreatePassword('');
      setActiveModal(null);
      setNotice(
        `Đã tạo người dùng ${created.email}. Tài khoản đang chờ xác thực email được gửi tới người dùng.`
      );
      resetActionForm();
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không tạo được người dùng');
    } finally {
      setCreatingUser(false);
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
    if (
      !(await confirm({
        title: 'Mở khóa người dùng?',
        description: `Mở khóa ${user.email}?`,
        confirmLabel: 'Mở khóa',
      }))
    )
      return;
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
    if (
      !(await confirm({
        title: 'Bỏ cấm người dùng?',
        description: `Bỏ cấm ${user.email}?`,
        confirmLabel: 'Bỏ cấm',
      }))
    )
      return;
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
    if (
      !(await confirm({
        title: 'Kích hoạt người dùng?',
        description: `Kích hoạt ${user.email}?`,
        confirmLabel: 'Kích hoạt',
      }))
    )
      return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/enable`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Kích hoạt thất bại');
    }
  };

  const handleConfirmEmailManually = async (user: UserDto) => {
    if (
      !(await confirm({
        title: 'Kích hoạt thủ công người dùng?',
        description: `Đánh dấu ${user.email} là đã xác thực email và cho phép đăng nhập mà không cần bấm link kích hoạt?`,
        confirmLabel: 'Kích hoạt thủ công',
      }))
    )
      return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/confirm-email`, { method: 'POST' });
      setNotice(`Đã kích hoạt thủ công ${user.email}`);
      loadUsers();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Kích hoạt thủ công thất bại');
    }
  };

  const handleRevokeSessions = async (user: UserDto) => {
    if (
      !(await confirm({
        title: 'Thu hồi các phiên đang hoạt động?',
        description: `Đăng xuất ${user.email} khỏi tất cả phiên đang hoạt động?`,
        confirmLabel: 'Thu hồi phiên',
        tone: 'danger',
      }))
    )
      return;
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
            <div className="t-cell-dim">
              Đến {new Date(u.lockedUntil).toLocaleTimeString('vi-VN')}
            </div>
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
      render: (u) =>
        u.lastLoginAt ? new Date(u.lastLoginAt).toLocaleString('vi-VN') : 'Chưa từng',
    },
    {
      key: 'created',
      header: 'Ngày tạo',
      render: (u) => new Date(u.createdAt).toLocaleDateString('vi-VN'),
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
            actionTriggerRef.current = event.currentTarget;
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
    <section ref={pageRef} className="t-stack ws-identity ws-users" aria-labelledby="users-title">
      <div className="page-header">
        <div>
          <h1 className="page-title" id="users-title">
            Người dùng
          </h1>
          <p className="page-subtitle">Quản lý tài khoản, trạng thái và quyền truy cập.</p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <AdminButton variant="primary" type="button" onClick={openCreateUserModal}>
            <UserRoundPlus className="t-ic t-ic-s" aria-hidden="true" /> Thêm người dùng
          </AdminButton>
          <AdminButton variant="secondary" type="button" onClick={loadUsers} disabled={loading}>
            <RefreshCw className={`t-ic t-ic-s${loading ? ' t-spin' : ''}`} aria-hidden="true" />
            {loading ? 'Đang tải…' : 'Làm mới'}
          </AdminButton>
        </div>
      </div>

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng người dùng</span>
          <strong className="t-kpi-v">{totalCount.toLocaleString()}</strong>
          <span className="t-kpi-d">Tài khoản hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang hoạt động</span>
          <strong className="t-kpi-v">{statusCounts.active.toLocaleString()}</strong>
          <span className="t-kpi-d">Có thể đăng nhập</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Tạm khóa</span>
          <strong className="t-kpi-v">{statusCounts.locked.toLocaleString()}</strong>
          <span className="t-kpi-d">Có thể mở khóa</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Bị cấm</span>
          <strong className="t-kpi-v">{statusCounts.banned.toLocaleString()}</strong>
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
            <div className="t-panel-x">
              {matchedCount === totalCount ? totalCount : `${matchedCount} / ${totalCount}`} tài
              khoản
            </div>
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            <AdminButton variant="primary" type="button" onClick={openCreateUserModal}>
              <UserRoundPlus className="t-ic t-ic-s" aria-hidden="true" /> Thêm người dùng
            </AdminButton>
            <AdminButton
              variant="secondary"
              type="button"
              onClick={loadUsers}
              disabled={loading}
            >
              <RefreshCw className={`t-ic t-ic-s${loading ? ' t-spin' : ''}`} aria-hidden="true" />
              {loading ? 'Đang tải…' : 'Làm mới'}
            </AdminButton>
          </div>
        </div>
        <div className="t-filters">
          <div className="t-fcell">
            <AdminTextField
              id="users-search"
              label="Tìm người dùng"
              type="search"
              value={searchDraft}
              onChange={(event) => setSearchDraft(event.target.value)}
              placeholder="Nhập email hoặc tên hiển thị…"
              autoComplete="off"
            />
          </div>
          <div className="t-fcell">
            <label className="t-lab" htmlFor="users-status-filter">
              Trạng thái
            </label>
            <select
              id="users-status-filter"
              className="form-select"
              value={statusFilter}
              onChange={(event) => {
                setStatusFilter(event.target.value);
                setPage(1);
              }}
            >
              <option value="">Mọi trạng thái</option>
              {Object.entries(STATUS_META).map(([value, meta]) =>
                meta ? (
                  <option key={value} value={value}>
                    {meta.label}
                  </option>
                ) : null
              )}
            </select>
          </div>
          <div className="t-fcell">
            <label className="t-lab" htmlFor="users-sort-order">
              Sắp xếp
            </label>
            <select
              id="users-sort-order"
              className="form-select"
              value={`${sortBy}:${descending ? 'desc' : 'asc'}`}
              onChange={(event) => {
                const [key, direction] = event.target.value.split(':') as [
                  UserSortKey,
                  'asc' | 'desc',
                ];
                setSortBy(key);
                setDescending(direction === 'desc');
                setPage(1);
              }}
            >
              <option value="created:desc">Ngày tạo: mới nhất</option>
              <option value="created:asc">Ngày tạo: cũ nhất</option>
              <option value="name:asc">Tên: A → Z</option>
              <option value="name:desc">Tên: Z → A</option>
              <option value="failed:desc">Đăng nhập lỗi: nhiều nhất</option>
              <option value="lastLogin:desc">Đăng nhập gần nhất</option>
            </select>
          </div>
          <div className="t-fcell t-fcell-act">
            <AdminButton
              variant="secondary"
              size="sm"
              type="button"
              disabled={!searchDraft && !statusFilter}
              onClick={() => {
                setSearchDraft('');
                setQuery('');
                setStatusFilter('');
                setPage(1);
              }}
            >
              Xóa bộ lọc
            </AdminButton>
          </div>
        </div>
        <div className="t-tbl-wrap">
          <table className="t-tbl t-users-table">
            <caption className="t-sr">Danh sách tài khoản người dùng</caption>
            <thead>
              <tr>
                {sortHeader('name', 'Người dùng')}
                <th scope="col">Trạng thái</th>
                {sortHeader('failed', 'Đăng nhập lỗi')}
                {sortHeader('lastLogin', 'Đăng nhập gần nhất')}
                {sortHeader('created', 'Ngày tạo')}
                <th scope="col">Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                <tr>
                  <td colSpan={columns.length}>
                    <div className="t-loading" role="status">
                      Đang tải người dùng…
                    </div>
                  </td>
                </tr>
              ) : users.length === 0 ? (
                <tr>
                  <td colSpan={columns.length}>
                    <div className="t-empty">
                      <UserRound className="t-ic" aria-hidden="true" />
                      <p className="t-empty-t">
                        {query || statusFilter
                          ? 'Không tìm thấy người dùng phù hợp'
                          : 'Chưa có người dùng'}
                      </p>
                      <AdminButton
                        variant="secondary"
                        size="sm"
                        type="button"
                        onClick={loadUsers}
                      >
                        <RefreshCw className="t-ic t-ic-s" aria-hidden="true" />
                        Làm mới
                      </AdminButton>
                    </div>
                  </td>
                </tr>
              ) : (
                users.map((user) => (
                  <tr key={user.id}>
                    <td data-label="Người dùng">{columns[0].render(user)}</td>
                    <td data-label="Trạng thái">{columns[1].render(user)}</td>
                    <td data-label="Đăng nhập lỗi">{columns[2].render(user)}</td>
                    <td data-label="Đăng nhập gần nhất">{columns[3].render(user)}</td>
                    <td data-label="Ngày tạo">{columns[4].render(user)}</td>
                    <td data-label="Thao tác">
                      <div className="ws-user-record-actions">
                        <AdminButton
                          variant="secondary"
                          className="ws-user-view-details"
                          type="button"
                          aria-label={`Xem chi tiết ${user.displayName || user.email}`}
                          onClick={() => openActionModal('details', user)}
                        >
                          Xem chi tiết
                        </AdminButton>
                        {columns[5].render(user)}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
        {!loading && !error ? (
          <div className="t-panel-bd">
            <Pagination
              page={page}
              pageCount={Math.ceil(matchedCount / USER_PAGE_SIZE)}
              onChange={setPage}
              summary={`Hiển thị ${matchedCount === 0 ? 0 : (page - 1) * USER_PAGE_SIZE + 1}–${Math.min(page * USER_PAGE_SIZE, matchedCount)} / ${matchedCount} người dùng`}
            />
          </div>
        ) : null}
      </div>

      <Modal
        open={activeModal === 'details' && selectedUser !== null}
        onClose={closeModal}
        title="Chi tiết người dùng"
        description={selectedUser?.email}
        size="form"
        footer={
          <AdminButton variant="secondary" type="button" onClick={closeModal}>
            Đóng
          </AdminButton>
        }
      >
        {selectedUser && (
          <dl className="ws-user-details">
            <div>
              <dt>Tên hiển thị</dt>
              <dd>{selectedUser.displayName || 'Chưa có tên'}</dd>
            </div>
            <div>
              <dt>Email</dt>
              <dd>{selectedUser.email}</dd>
            </div>
            <div>
              <dt>Xác thực email</dt>
              <dd>{selectedUser.emailConfirmed ? 'Đã xác thực' : 'Chưa xác thực'}</dd>
            </div>
            <div>
              <dt>Trạng thái</dt>
              <dd>{getStatusBadge(selectedUser)}</dd>
            </div>
            <div>
              <dt>Đăng nhập lỗi</dt>
              <dd>{selectedUser.failedLoginCount}</dd>
            </div>
            <div>
              <dt>Đăng nhập gần nhất</dt>
              <dd>
                {selectedUser.lastLoginAt
                  ? new Date(selectedUser.lastLoginAt).toLocaleString('vi-VN')
                  : 'Chưa từng'}
              </dd>
            </div>
            <div>
              <dt>Ngày tạo</dt>
              <dd>{new Date(selectedUser.createdAt).toLocaleString('vi-VN')}</dd>
            </div>
            {selectedUser.lockedUntil && (
              <div>
                <dt>Khóa đến</dt>
                <dd>{new Date(selectedUser.lockedUntil).toLocaleString('vi-VN')}</dd>
              </div>
            )}
          </dl>
        )}
      </Modal>

      {/* Create User Modal */}
      <Modal
        open={activeModal === 'create'}
        onClose={closeModal}
        title="Thêm người dùng mới"
        description="Tài khoản mới sẽ ở trạng thái chờ xác thực email."
        size="form"
        footer={
          <>
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton
              variant="primary"
              type="submit"
              form="users-create-form"
              loading={creatingUser}
            >
              {creatingUser ? 'Đang tạo…' : 'Tạo người dùng'}
            </AdminButton>
          </>
        }
      >
        <form id="users-create-form" onSubmit={handleCreateUser} autoComplete="off">
          <InlineFeedback error={error} notice={notice} />
          <AdminTextField
            id="user-create-email"
            label="Địa chỉ email"
            type="email"
            value={createEmail}
            onChange={(e) => setCreateEmail(e.target.value)}
            required
            autoComplete="off"
          />
          <AdminTextField
            id="user-create-display-name"
            label="Tên hiển thị (không bắt buộc)"
            value={createDisplayName}
            onChange={(e) => setCreateDisplayName(e.target.value)}
          />
          <AdminTextField
            id="user-create-password"
            label="Mật khẩu tạm"
            type="password"
            value={createPassword}
            onChange={(e) => setCreatePassword(e.target.value)}
            required
            minLength={8}
            autoComplete="new-password"
            placeholder="Ít nhất 8 ký tự, gồm chữ số và ký tự đặc biệt"
          />
        </form>
      </Modal>

      {/* Edit User Modal */}
      <Modal
        open={activeModal === 'edit' && selectedUser !== null}
        onClose={closeModal}
        title="Sửa hồ sơ người dùng"
        description={selectedUser?.email}
        size="form"
        footer={
          <>
            <AdminButton variant="secondary" type="button" onClick={closeModal}>
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="submit" form="users-edit-form">
              Lưu thay đổi
            </AdminButton>
          </>
        }
      >
        <form id="users-edit-form" onSubmit={handleEdit}>
          <InlineFeedback error={error} notice={notice} />
          <AdminTextField
            id="user-edit-display-name"
            label="Tên hiển thị"
            value={editDisplayName}
            onChange={(e) => setEditDisplayName(e.target.value)}
            required
          />
          <AdminTextField
            id="user-edit-email"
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
        initialFocus="[data-modal-cancel]"
        footer={
          <>
            <AdminButton
              data-modal-cancel=""
              variant="secondary"
              type="button"
              onClick={closeModal}
            >
              Hủy
            </AdminButton>
            <AdminButton variant="primary" type="button" onClick={handleLock}>
              Khóa tài khoản
            </AdminButton>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
        <AdminTextField
          id="user-lock-minutes"
          label="Thời lượng khóa (phút)"
          type="number"
          value={lockMinutes}
          onChange={(e) => setLockMinutes(Number(e.target.value))}
          min={1}
        />
        <AdminTextArea
          id="user-lock-reason"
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
        initialFocus="[data-modal-cancel]"
        footer={
          <>
            <AdminButton
              data-modal-cancel=""
              variant="secondary"
              type="button"
              onClick={closeModal}
            >
              Hủy
            </AdminButton>
            <AdminButton variant="danger" type="button" onClick={handleBan}>
              Cấm tài khoản
            </AdminButton>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
        <AdminTextArea
          id="user-ban-reason"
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
        initialFocus="[data-modal-cancel]"
        footer={
          <>
            <AdminButton
              data-modal-cancel=""
              variant="secondary"
              type="button"
              onClick={closeModal}
            >
              Hủy
            </AdminButton>
            <AdminButton variant="danger" type="button" onClick={handleDisable}>
              Vô hiệu hóa
            </AdminButton>
          </>
        }
      >
        <InlineFeedback error={error} notice={notice} />
        <AdminTextArea
          id="user-disable-reason"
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
          <AdminButton variant="secondary" type="button" onClick={closeModal}>
            Đóng
          </AdminButton>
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
            <AdminButton variant="primary" type="button" onClick={handleAssignRole}>
              Gán vai trò
            </AdminButton>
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
            <AdminButton variant="primary" type="button" onClick={handleAssignPermission}>
              Gán quyền
            </AdminButton>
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
              ref={actionMenuRef}
              className="t-user-action-popover"
              style={{ top: actionMenu.top, right: actionMenu.right }}
              role="menu"
              aria-label={`Thao tác với ${actionMenu.user.displayName}`}
              onClickCapture={() => actionTriggerRef.current?.focus()}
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
              {actionMenu.user.emailConfirmed === false && (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  role="menuitem"
                  onClick={() => {
                    handleConfirmEmailManually(actionMenu.user);
                    setActionMenu(null);
                  }}
                >
                  <UserRoundCheck className="t-ic t-ic-s" aria-hidden="true" /> Kích hoạt thủ công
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
          pageRef.current?.closest('.admin-layout') ?? document.body
        )}
    </section>
  );
}
