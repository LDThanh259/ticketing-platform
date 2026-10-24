import { useCallback, useEffect, useState } from 'react';
import { UserPlus, Users, Shield, KeyRound, UserRoundCheck, UserRoundX } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import type { UserDto, UserRoleAssignment, UserPermissionAssignment } from '../users/UsersPage';

type Org = { id: string; displayName: string; slug?: string; status: string };
type Member = {
  userId: string;
  email?: string;
  displayName?: string;
  status: 'active' | 'suspended' | 'left';
  rowVersion: number;
};
type Role = { id: string; name: string; scope: string };
type Permission = { id: string; key: string };

export function OrgMembersPage() {
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [orgId, setOrgId] = useState('');
  const [members, setMembers] = useState<Member[]>([]);
  const [selectedUserId, setSelectedUserId] = useState('');
  const [users, setUsers] = useState<UserDto[]>([]);
  const [roles, setRoles] = useState<Role[]>([]);
  const [permissions, setPermissions] = useState<Permission[]>([]);
  const [memberRoles, setMemberRoles] = useState<UserRoleAssignment[]>([]);
  const [memberPermissions, setMemberPermissions] = useState<UserPermissionAssignment[]>([]);
  const [roleId, setRoleId] = useState('');
  const [permissionId, setPermissionId] = useState('');
  const [effect, setEffect] = useState<'allow' | 'deny'>('allow');
  const [error, setError] = useState<string | null>(null);

  const fail = useCallback((e: unknown) => setError(e instanceof Error ? e.message : 'Yêu cầu API thất bại'), []);
  const loadMembers = useCallback(async (id = orgId) => {
    if (!id) return;
    try {
      setMembers(await apiFetch<Member[]>(`/api/v1/orgs/${id}/members`));
    } catch (e) {
      fail(e);
    }
  }, [orgId, fail]);
  const loadAssignments = useCallback(async (userId = selectedUserId) => {
    if (!orgId || !userId) return;
    try {
      const [nextRoles, nextPermissions] = await Promise.all([
        apiFetch<UserRoleAssignment[]>(`/api/v1/orgs/${orgId}/members/${userId}/roles`),
        apiFetch<UserPermissionAssignment[]>(`/api/v1/orgs/${orgId}/members/${userId}/permissions`),
      ]);
      setMemberRoles(nextRoles);
      setMemberPermissions(nextPermissions);
    } catch (e) {
      fail(e);
    }
  }, [orgId, selectedUserId, fail]);

  useEffect(() => {
    apiFetch<Org[]>('/api/v1/identity/organizations')
      .then((items) => {
        setOrgs(items);
        setOrgId(items[0]?.id ?? '');
      })
      .catch(fail);
  }, [fail]);

  useEffect(() => {
    if (!orgId) return;
    setSelectedUserId('');
    setMemberRoles([]);
    setMemberPermissions([]);
    Promise.all([
      loadMembers(orgId),
      apiFetch<UserDto[]>(`/api/v1/orgs/${orgId}/members/candidates`),
      apiFetch<Role[]>(`/api/v1/orgs/${orgId}/roles`),
      apiFetch<Permission[]>(`/api/v1/orgs/${orgId}/permissions`),
    ])
      .then(([, candidates, nextRoles, nextPermissions]) => {
        setUsers(candidates);
        setRoles(nextRoles);
        setPermissions(nextPermissions);
      })
      .catch(fail);
  }, [orgId, fail, loadMembers]);

  useEffect(() => {
    loadAssignments();
  }, [loadAssignments]);

  const addMember = async (userId: string) => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members`, {
        method: 'POST',
        body: JSON.stringify({ userId, status: 'active' }),
      });
      await loadMembers();
      setSelectedUserId(userId);
    } catch (e) {
      fail(e);
    }
  };

  const changeStatus = async (member: Member, status: Member['status']) => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${member.userId}`, {
        method: 'PATCH',
        body: JSON.stringify({ status, expectedRowVersion: member.rowVersion }),
      });
      await loadMembers();
    } catch (e) {
      fail(e);
    }
  };

  const assignRole = async () => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/roles`, {
        method: 'POST',
        body: JSON.stringify({ roleId }),
      });
      setRoleId('');
      await loadAssignments();
    } catch (e) {
      fail(e);
    }
  };

  const removeRole = async (id: string) => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/roles/${id}`, {
        method: 'DELETE',
      });
      await loadAssignments();
    } catch (e) {
      fail(e);
    }
  };

  const assignPermission = async () => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId, effect }),
      });
      setPermissionId('');
      await loadAssignments();
    } catch (e) {
      fail(e);
    }
  };

  const removePermission = async (id: string) => {
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/permissions/${id}`, {
        method: 'DELETE',
      });
      await loadAssignments();
    } catch (e) {
      fail(e);
    }
  };

  const selected = members.find((member) => member.userId === selectedUserId);
  const active = selected?.status === 'active';
  const availableUsers = users.filter(
    (user) => !members.some((member) => member.userId === user.id)
  );
  const activeCount = members.filter((member) => member.status === 'active').length;
  const suspendedCount = members.filter((member) => member.status === 'suspended').length;

  return (
    <section className="t-stack" aria-labelledby="org-members-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="org-members-title">
            Thành viên tổ chức
          </h2>
          <p className="page-subtitle">
            Quản lý thành viên, vai trò và quyền riêng theo từng tổ chức.
          </p>
        </div>
        <span className="t-bd" data-st="1">
          {members.length.toLocaleString('vi-VN')} thành viên
        </span>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Phạm vi quản lý</div>
            <div className="t-panel-x">Chọn tổ chức để xem thành viên và phân quyền.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          <div className="filter-row">
            <div className="form-group">
              <label className="form-label" htmlFor="org">
                Tổ chức
              </label>
              <select
                id="org"
                className="form-select"
                value={orgId}
                onChange={(event) => setOrgId(event.target.value)}
              >
                <option value="">Chọn tổ chức...</option>
                {orgs.map((org) => (
                  <option key={org.id} value={org.id}>
                    {org.displayName}
                  </option>
                ))}
              </select>
            </div>
            <div className="form-group">
              <label className="form-label" htmlFor="new-member">
                Thêm thành viên
              </label>
              <select
                id="new-member"
                className="form-select"
                value=""
                onChange={(event) => event.target.value && addMember(event.target.value)}
                disabled={!orgId}
              >
                <option value="">Chọn người dùng...</option>
                {availableUsers.map((user) => (
                  <option key={user.id} value={user.id}>
                    {user.displayName || user.email}
                  </option>
                ))}
              </select>
            </div>
          </div>
        </div>
      </div>

      {orgId && (
        <>
          <div className="t-kpis" aria-label="Thống kê thành viên">
            <div className="t-kpi acc">
              <span className="t-kpi-l">Tổng thành viên</span>
              <strong className="t-kpi-v">{members.length.toLocaleString('vi-VN')}</strong>
              <span className="t-kpi-d">Trong tổ chức đã chọn</span>
            </div>
            <div className="t-kpi">
              <span className="t-kpi-l">Đang hoạt động</span>
              <strong className="t-kpi-v">{activeCount.toLocaleString('vi-VN')}</strong>
              <span className="t-kpi-d">Có thể nhận phân quyền</span>
            </div>
            <div className="t-kpi">
              <span className="t-kpi-l">Tạm đình chỉ</span>
              <strong className="t-kpi-v">{suspendedCount.toLocaleString('vi-VN')}</strong>
              <span className="t-kpi-d">Chưa rời tổ chức</span>
            </div>
          </div>

          <div className="t-panel">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t">Danh sách thành viên</div>
                <div className="t-panel-x">Chọn một thành viên để quản lý trạng thái và quyền.</div>
              </div>
              {selected && (
                <div className="t-panel-actions">
                  <button
                    className="btn btn-secondary btn-sm"
                    onClick={() => changeStatus(selected, 'active')}
                    disabled={active}
                  >
                    <UserRoundCheck className="t-ic t-ic-s" aria-hidden="true" /> Kích hoạt
                  </button>
                  <button
                    className="btn btn-secondary btn-sm"
                    onClick={() => changeStatus(selected, 'suspended')}
                    disabled={!active}
                  >
                    <UserRoundX className="t-ic t-ic-s" aria-hidden="true" /> Tạm đình chỉ
                  </button>
                  <button
                    className="btn btn-danger btn-sm"
                    onClick={() => changeStatus(selected, 'left')}
                    disabled={selected.status === 'left'}
                  >
                    Rời tổ chức
                  </button>
                </div>
              )}
            </div>
            {members.length === 0 ? (
              <div className="t-empty">
                <Users className="t-ic" aria-hidden="true" />
                <h2>Chưa có thành viên</h2>
                <p>Thêm người dùng vào tổ chức bằng danh sách phía trên.</p>
              </div>
            ) : (
              <div className="t-tbl-wrap">
                <table className="t-tbl">
                  <thead>
                    <tr>
                      <th>Thành viên</th>
                      <th>Email / mã người dùng</th>
                      <th>Trạng thái</th>
                      <th>Vai trò</th>
                      <th>Quyền riêng</th>
                    </tr>
                  </thead>
                  <tbody>
                    {members.map((member) => (
                      <tr
                        key={member.userId}
                        data-sel={member.userId === selectedUserId ? '1' : undefined}
                      >
                        <td>
                          <button
                            type="button"
                            className="t-member-select"
                            aria-pressed={member.userId === selectedUserId}
                            onClick={() => setSelectedUserId(member.userId)}
                          >
                            {member.displayName || member.email || member.userId}
                          </button>
                        </td>
                        <td className="t-muted">{member.email || member.userId}</td>
                        <td>
                          <span
                            className="t-bd"
                            data-st={
                              member.status === 'active'
                                ? '1'
                                : member.status === 'suspended'
                                  ? '2'
                                  : '3'
                            }
                          >
                            {member.status === 'active'
                              ? 'Đang hoạt động'
                              : member.status === 'suspended'
                                ? 'Tạm đình chỉ'
                                : 'Đã rời'}
                          </span>
                        </td>
                        <td>{member.userId === selectedUserId ? memberRoles.length : '—'}</td>
                        <td>{member.userId === selectedUserId ? memberPermissions.length : '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      )}

      {orgId && selectedUserId && active && (
        <div className="t-grid12">
          <section className="t-panel t-c6" aria-labelledby="org-roles-title">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t" id="org-roles-title">
                  Vai trò tổ chức
                </div>
                <div className="t-panel-x">Gán hoặc thu hồi vai trò cho thành viên đang chọn.</div>
              </div>
              <span className="t-bd" data-st="1">
                {memberRoles.length} vai trò
              </span>
            </div>
            <div className="t-panel-bd">
              <div className="filter-row">
                <div className="form-group">
                  <label className="form-label" htmlFor="member-role">
                    Vai trò
                  </label>
                  <select
                    id="member-role"
                    className="form-select"
                    value={roleId}
                    onChange={(event) => setRoleId(event.target.value)}
                  >
                    <option value="">Chọn vai trò...</option>
                    {roles
                      .filter((role) => role.scope === 'organization')
                      .map((role) => (
                        <option key={role.id} value={role.id}>
                          {role.name}
                        </option>
                      ))}
                  </select>
                </div>
                <button className="btn btn-accent" onClick={assignRole} disabled={!roleId}>
                  <Shield className="t-ic t-ic-s" aria-hidden="true" /> Gán vai trò
                </button>
              </div>
              <div className="t-assignment-list">
                {memberRoles.length === 0 ? (
                  <p className="t-hint">Thành viên chưa có vai trò riêng.</p>
                ) : (
                  memberRoles.map((role) => (
                    <button
                      className="t-assignment-chip"
                      key={role.roleId}
                      onClick={() => removeRole(role.roleId)}
                      aria-label={`Thu hồi vai trò ${role.roleName}`}
                    >
                      {role.roleName}
                      <span aria-hidden="true">×</span>
                    </button>
                  ))
                )}
              </div>
            </div>
          </section>
          <section className="t-panel t-c6" aria-labelledby="org-permissions-title">
            <div className="t-panel-hd">
              <div>
                <div className="t-panel-t" id="org-permissions-title">
                  Ngoại lệ quyền
                </div>
                <div className="t-panel-x">
                  Quyền ALLOW hoặc DENY áp dụng riêng trong tổ chức này.
                </div>
              </div>
              <span className="t-bd" data-st="1">
                {memberPermissions.length} ngoại lệ
              </span>
            </div>
            <div className="t-panel-bd">
              <div className="filter-row">
                <div className="form-group">
                  <label className="form-label" htmlFor="member-permission">
                    Quyền
                  </label>
                  <select
                    id="member-permission"
                    className="form-select"
                    value={permissionId}
                    onChange={(event) => setPermissionId(event.target.value)}
                  >
                    <option value="">Chọn quyền...</option>
                    {permissions.map((permission) => (
                      <option key={permission.id} value={permission.id}>
                        {permission.key}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="form-group">
                  <label className="form-label" htmlFor="member-effect">
                    Hiệu lực
                  </label>
                  <select
                    id="member-effect"
                    className="form-select"
                    value={effect}
                    onChange={(event) => setEffect(event.target.value as 'allow' | 'deny')}
                  >
                    <option value="allow">Cho phép</option>
                    <option value="deny">Từ chối</option>
                  </select>
                </div>
                <button
                  className="btn btn-accent"
                  onClick={assignPermission}
                  disabled={!permissionId}
                >
                  <KeyRound className="t-ic t-ic-s" aria-hidden="true" /> Thêm quyền
                </button>
              </div>
              <div className="t-assignment-list">
                {memberPermissions.length === 0 ? (
                  <p className="t-hint">Chưa có ngoại lệ quyền.</p>
                ) : (
                  memberPermissions.map((permission) => (
                    <button
                      className="t-assignment-chip"
                      data-effect={permission.effect}
                      key={permission.permissionId}
                      onClick={() => removePermission(permission.permissionId)}
                      aria-label={`Gỡ ngoại lệ ${permission.permissionKey}, ${permission.effect}`}
                    >
                      {permission.permissionKey}
                      <span>{permission.effect === 'allow' ? 'Cho phép' : 'Từ chối'} · ×</span>
                    </button>
                  ))
                )}
              </div>
            </div>
          </section>
        </div>
      )}
      {orgId && selected && !active && (
        <div className="t-selection-note" role="status">
          <UserPlus className="t-ic t-ic-s" aria-hidden="true" /> Kích hoạt thành viên để chỉnh sửa
          vai trò và ngoại lệ quyền.
        </div>
      )}
    </section>
  );
}
