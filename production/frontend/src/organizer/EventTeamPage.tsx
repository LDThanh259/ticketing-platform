import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import EventWorkspace from './EventWorkspace';
import { apiFetch } from '../shared/apiClient.v2';
import { operationError } from '../shared/operationErrors';
import { useAuth } from '../shared/auth';
import { useConfirm } from '../components/ui/ConfirmDialog';
import type { UserPermissionAssignment, UserRoleAssignment } from '../admin/users/UsersPage';
import { getCurrentOrganizationId } from '../shared/organizationContext';
import OrganizerLayout from './OrganizerLayout';

type Member = {
  userId: string;
  email?: string;
  displayName?: string;
  status: 'active' | 'suspended' | 'left';
  rowVersion: number;
};
type Role = { id: string; name: string };
type Permission = { id: string; key: string; description?: string };
const field =
  'min-h-11 rounded-lg border border-border bg-base px-3 py-2 text-sm text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent';
const button =
  'min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent disabled:opacity-50';

export default function EventTeamPage() {
  const confirm = useConfirm();
  const { hasPermission } = useAuth();
  const canManageOrg = hasPermission('identity.roles.manage.org');
  const canManageGlobally = hasPermission('identity.organizations.manage.global');
  const { orgId: routeOrgId = '', eventId = '' } = useParams();
  const [currentOrganizationId, setCurrentOrganizationId] = useState(() => getCurrentOrganizationId() ?? '');
  const orgId = routeOrgId || currentOrganizationId;
  const [members, setMembers] = useState<Member[]>([]);
  const [roles, setRoles] = useState<Role[]>([]);
  const [permissions, setPermissions] = useState<Permission[]>([]);
  const [assigned, setAssigned] = useState<UserRoleAssignment[]>([]);
  const [memberPermissions, setMemberPermissions] = useState<UserPermissionAssignment[]>([]);
  const [selected, setSelected] = useState<Member | null>(null);
  const [roleId, setRoleId] = useState('');
  const [permissionId, setPermissionId] = useState('');
  const [effect, setEffect] = useState<'allow' | 'deny'>('allow');
  const [loading, setLoading] = useState(true);
  const [assignmentsLoading, setAssignmentsLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [change, setChange] = useState<{ member: Member; status: Member['status'] } | null>(null);
  const base = `/api/v1/orgs/${encodeURIComponent(orgId)}`;

  useEffect(() => {
    const onOrganizationChanged = () => setCurrentOrganizationId(getCurrentOrganizationId() ?? '');
    window.addEventListener('ticketing:organization-changed', onOrganizationChanged);
    return () => window.removeEventListener('ticketing:organization-changed', onOrganizationChanged);
  }, []);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      if (!orgId) {
        setMembers([]);
        setRoles([]);
        setPermissions([]);
        setLoading(false);
        return;
      }
      setLoading(true);
      setError('');
      try {
        const nextMembers = await apiFetch<Member[]>(`${base}/members`, { signal });
        if (signal?.aborted) return;
        setMembers(nextMembers);

        if (!canManageOrg) {
          setRoles([]);
          setPermissions([]);
          return;
        }

        const [availableRoles, availablePermissions] = await Promise.all([
          apiFetch<Role[]>(`${base}/roles`, { signal }),
          apiFetch<Permission[]>(`${base}/permissions`, { signal }),
        ]);
        if (!signal?.aborted) {
          setMembers(nextMembers);
          setRoles(availableRoles);
          setPermissions(availablePermissions);
        }
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [base, canManageOrg, orgId]
  );

  const loadAssignments = useCallback(
    async (userId: string, signal?: AbortSignal) => {
      try {
        const [nextRoles, nextPermissions] = await Promise.all([
          apiFetch<UserRoleAssignment[]>(`${base}/members/${userId}/roles`, { signal }),
          apiFetch<UserPermissionAssignment[]>(`${base}/members/${userId}/permissions`, { signal }),
        ]);
        if (!signal?.aborted) {
          setAssigned(nextRoles);
          setMemberPermissions(nextPermissions);
        }
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setAssignmentsLoading(false);
      }
    },
    [base]
  );

  useEffect(() => {
    const controller = new AbortController();
    setSelected(null);
    setAssigned([]);
    setMemberPermissions([]);
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    setAssigned([]);
    setMemberPermissions([]);
    setRoleId('');
    setPermissionId('');
    if (!selected) {
      setAssignmentsLoading(false);
      return;
    }
    const controller = new AbortController();
    setAssignmentsLoading(true);
    void loadAssignments(selected.userId, controller.signal);
    return () => controller.abort();
  }, [loadAssignments, selected]);

  const mutate = async (path: string, method: string, body?: unknown, keepSelection = false) => {
    if (lock.current) return;
    lock.current = true;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await apiFetch(`${base}/${path}`, {
        method,
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      setNotice('Đã lưu thay đổi.');
      setChange(null);
      if (!keepSelection) {
        setSelected(null);
        setAssigned([]);
        setMemberPermissions([]);
        await load();
      } else if (selected) {
        setAssignmentsLoading(true);
        await loadAssignments(selected.userId);
      }
    } catch (e) {
      setError(operationError(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  };

  const selectedName = selected?.displayName ?? selected?.email ?? selected?.userId;

  const content = (
      <section className="space-y-5 text-ink">
        <header className="flex flex-wrap items-start justify-between gap-3">
          <div>
            <h1 className="text-2xl font-bold">Đội ngũ tổ chức</h1>
            <p className="mt-2 text-sm text-muted">
              Danh sách chỉ gồm thành viên của ban tổ chức này. Quản lý vai trò và quyền riêng cho
              từng thành viên tại đây; việc thêm thành viên và xử lý người đã rời do quản trị viên toàn cục thực hiện.
            </p>
          </div>
          <button
            type="button"
            className={button}
            disabled={busy || loading}
            onClick={() => {
              setSelected(null);
              setChange(null);
              void load();
            }}
          >
            Tải lại
          </button>
        </header>

        {error && (
          <p className="ui-error-banner" role="alert">
            {error}
          </p>
        )}
        {notice && <p role="status">{notice}</p>}

        {change && (
          <form
            className="space-y-3 rounded-xl border border-border bg-surface p-4"
            onSubmit={(event) => {
              event.preventDefault();
              void mutate(`members/${change.member.userId}`, 'PATCH', {
                status: change.status,
                expectedRowVersion: change.member.rowVersion,
              });
            }}
          >
            <h2 className="font-semibold">Xác nhận đổi trạng thái thành viên</h2>
            <p className="text-sm">
              {change.member.displayName ?? change.member.email ?? change.member.userId} →{' '}
              {change.status === 'active'
                ? 'Hoạt động'
                : change.status === 'suspended'
                  ? 'Tạm ngừng'
                  : 'Rời tổ chức'}
            </p>
            <div className="flex gap-3">
              <button className={button} disabled={busy}>
                Xác nhận
              </button>
              <button
                type="button"
                className={button}
                disabled={busy}
                onClick={() => setChange(null)}
              >
                Hủy
              </button>
            </div>
          </form>
        )}

        {loading ? (
          <p role="status">Đang tải thành viên…</p>
        ) : members.length === 0 ? (
          <p>Chưa có thành viên. Hãy liên hệ quản trị viên để thêm user vào ban tổ chức.</p>
        ) : (
          <div className="space-y-3">
            {members.map((member) => (
              <article
                key={member.userId}
                className="space-y-3 rounded-xl border border-border bg-surface p-4"
              >
                <h2 className="font-semibold">
                  {member.displayName ?? member.email ?? member.userId}
                </h2>
                <p className="text-sm text-muted">
                  {member.email || member.userId} ·{' '}
                  {member.status === 'active'
                    ? 'Hoạt động'
                    : member.status === 'suspended'
                      ? 'Tạm ngừng'
                      : 'Đã rời tổ chức'}
                </p>
                <div className="flex flex-wrap gap-3">
                  {canManageOrg && <button
                    type="button"
                    className={button}
                    disabled={busy || member.status === 'left'}
                    title={
                      member.status === 'left'
                        ? 'Kích hoạt thành viên để quản lý quyền.'
                        : undefined
                    }
                    aria-pressed={selected?.userId === member.userId}
                    onClick={() => setSelected(member)}
                  >
                    {selected?.userId === member.userId
                      ? 'Đang quản lý quyền'
                      : 'Quản lý vai trò và quyền'}
                  </button>}
                  {(['active', 'suspended', 'left'] as const)
                    .filter((status) => status !== member.status)
                    .filter((status) =>
                      member.status === 'left' || status === 'left'
                        ? canManageGlobally
                        : canManageOrg || canManageGlobally
                    )
                    .map((status) => (
                      <button
                        type="button"
                        className={button}
                        key={status}
                        disabled={busy}
                        onClick={() => setChange({ member, status })}
                      >
                        {status === 'active'
                          ? 'Kích hoạt'
                          : status === 'suspended'
                            ? 'Tạm ngừng'
                            : 'Rời tổ chức'}
                      </button>
                    ))}
                </div>
              </article>
            ))}
          </div>
        )}

        {selected && canManageOrg && (
          <section
            className="space-y-5 rounded-xl border border-border bg-surface p-4"
            aria-labelledby="member-access-title"
          >
            <h2 className="text-lg font-bold" id="member-access-title">
              Quyền truy cập: {selectedName}
            </h2>
            {assignmentsLoading ? (
              <p role="status">Đang tải vai trò và quyền…</p>
            ) : (
              <>
                <div className="space-y-3">
                  <div>
                    <h3 className="font-semibold">Vai trò tổ chức</h3>
                    <p className="text-sm text-muted">Vai trò cấp quyền theo nhóm chức năng.</p>
                  </div>
                  {assigned.length === 0 ? (
                    <p className="text-sm text-muted">Thành viên chưa được gán vai trò.</p>
                  ) : (
                    assigned.map((role) => (
                      <div
                        key={role.roleId}
                        className="flex flex-wrap items-center justify-between gap-3"
                      >
                        <span>{role.roleName}</span>
                        <button
                          type="button"
                          className={button}
                          disabled={busy}
                          onClick={async () => {
                            if (
                              await confirm({
                                title: 'Gỡ vai trò thành viên?',
                                description: `Gỡ vai trò “${role.roleName}” của thành viên này?`,
                                confirmLabel: 'Gỡ vai trò',
                                tone: 'danger',
                              })
                            )
                              await mutate(
                                `members/${selected.userId}/roles/${role.roleId}`,
                                'DELETE',
                                undefined,
                                true
                              );
                          }}
                        >
                          Gỡ vai trò
                        </button>
                      </div>
                    ))
                  )}
                  <form
                    className="flex flex-wrap items-end gap-3"
                    onSubmit={(event) => {
                      event.preventDefault();
                      if (!roleId || selected.status !== 'active') return;
                      const nextRoleId = roleId;
                      setRoleId('');
                      void mutate(
                        `members/${selected.userId}/roles`,
                        'POST',
                        { roleId: nextRoleId },
                        true
                      );
                    }}
                  >
                    <label className="grid min-w-0 flex-1 gap-1 text-sm" htmlFor="member-role">
                      Vai trò mới
                      <select
                        id="member-role"
                        className={field}
                        required
                        value={roleId}
                        disabled={busy || selected.status !== 'active'}
                        onChange={(event) => setRoleId(event.target.value)}
                      >
                        <option value="">Chọn vai trò</option>
                        {roles
                          .filter((role) => !assigned.some((current) => current.roleId === role.id))
                          .map((role) => (
                            <option value={role.id} key={role.id}>
                              {role.name}
                            </option>
                          ))}
                      </select>
                    </label>
                    <button
                      className={button}
                      disabled={busy || !roleId || selected.status !== 'active'}
                    >
                      Gán vai trò
                    </button>
                  </form>
                </div>

                <div className="space-y-3 border-t border-border pt-4">
                  <div>
                    <h3 className="font-semibold">Quyền riêng</h3>
                    <p className="text-sm text-muted">
                      Cho phép hoặc từ chối một quyền cụ thể của thành viên trong tổ chức này.
                    </p>
                  </div>
                  {memberPermissions.length === 0 ? (
                    <p className="text-sm text-muted">
                      Chưa có quyền riêng. Quyền hiện tại được kế thừa từ vai trò.
                    </p>
                  ) : (
                    memberPermissions.map((permission) => (
                      <div
                        key={permission.permissionId}
                        className="flex flex-wrap items-center justify-between gap-3"
                      >
                        <span className="min-w-0 break-all">
                          <code>{permission.permissionKey}</code>{' '}
                          <span className="font-medium">
                            ({permission.effect === 'allow' ? 'Cho phép' : 'Từ chối'})
                          </span>
                        </span>
                        <button
                          type="button"
                          className={button}
                          disabled={busy}
                          onClick={async () => {
                            if (
                              await confirm({
                                title: 'Gỡ quyền riêng?',
                                description: `Gỡ quyền “${permission.permissionKey}” khỏi thành viên này?`,
                                confirmLabel: 'Gỡ quyền',
                                tone: 'danger',
                              })
                            )
                              await mutate(
                                `members/${selected.userId}/permissions/${permission.permissionId}`,
                                'DELETE',
                                undefined,
                                true
                              );
                          }}
                        >
                          Gỡ quyền
                        </button>
                      </div>
                    ))
                  )}
                  <form
                    className="flex flex-wrap items-end gap-3"
                    onSubmit={(event) => {
                      event.preventDefault();
                      if (!permissionId || selected.status !== 'active') return;
                      const nextPermissionId = permissionId;
                      setPermissionId('');
                      void mutate(
                        `members/${selected.userId}/permissions`,
                        'POST',
                        { permissionId: nextPermissionId, effect },
                        true
                      );
                    }}
                  >
                    <label
                      className="grid min-w-0 flex-1 gap-1 text-sm"
                      htmlFor="member-permission"
                    >
                      Quyền
                      <select
                        id="member-permission"
                        className={field}
                        required
                        value={permissionId}
                        disabled={busy || selected.status !== 'active'}
                        onChange={(event) => setPermissionId(event.target.value)}
                      >
                        <option value="">Chọn quyền</option>
                        {permissions
                          .filter(
                            (permission) =>
                              !memberPermissions.some(
                                (current) => current.permissionId === permission.id
                              )
                          )
                          .map((permission) => (
                            <option value={permission.id} key={permission.id}>
                              {permission.key}
                              {permission.description ? ` — ${permission.description}` : ''}
                            </option>
                          ))}
                      </select>
                    </label>
                    <label className="grid gap-1 text-sm" htmlFor="member-permission-effect">
                      Áp dụng
                      <select
                        id="member-permission-effect"
                        className={field}
                        value={effect}
                        disabled={busy || selected.status !== 'active'}
                        onChange={(event) => setEffect(event.target.value as 'allow' | 'deny')}
                      >
                        <option value="allow">Cho phép</option>
                        <option value="deny">Từ chối</option>
                      </select>
                    </label>
                    <button
                      className={button}
                      disabled={busy || !permissionId || selected.status !== 'active'}
                    >
                      Gán quyền
                    </button>
                  </form>
                </div>
              </>
            )}
          </section>
        )}
      </section>
  );

  if (!eventId) {
    return (
      <OrganizerLayout activeItem="members" title="Thành viên tổ chức">
        <div className="w-full px-5 py-6 sm:px-7">{content}</div>
      </OrganizerLayout>
    );
  }

  return (
    <EventWorkspace eventId={eventId} title="Thành viên tổ chức" activeTab="team">
      {content}
    </EventWorkspace>
  );
}
