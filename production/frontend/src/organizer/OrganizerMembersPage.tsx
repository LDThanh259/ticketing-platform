import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import * as DialogPrimitive from '@radix-ui/react-dialog';
import { History, Info, Plus, ShieldCheck, X } from 'lucide-react';
import OrganizerLayout, { ORGANIZER_NAV_ROUTES } from './OrganizerLayout';
import { OcButton, PageHeader, StateBlock, StatusBadge } from './ui';
import { apiFetch } from '../shared/apiClient.v2';
import { operationError } from '../shared/operationErrors';
import { useAuth } from '../shared/auth';
import { getCurrentOrganizationId, organizationHeaders } from '../shared/organizationContext';
import type { BadgeTone } from '../components/arc/badge/badge';

/**
 * Thành viên tổ chức trong Trung tâm ban tổ chức.
 *
 * Luồng nghiệp vụ (xem AdminOrgsController): quản trị viên hệ thống thêm, tạm ngưng hoặc xoá
 * người khỏi tổ chức. Ban tổ chức chỉ gán vai trò và quyền riêng cho người đã là thành viên
 * (`identity.roles.manage.org`). Vì vậy màn này không có nút "Thêm" hay "Mời".
 */

type Member = {
  id: string;
  orgId: string;
  userId: string;
  email?: string | null;
  displayName?: string | null;
  status: 'active' | 'suspended' | 'left';
  joinedAt?: string | null;
  rowVersion: number;
};
type Role = { id: string; name: string; scope: string; description?: string | null };
type Permission = { id: string; key: string; description?: string | null; scope: string };
type RoleAssignment = { roleId: string; roleName: string; orgId?: string | null };
type PermissionAssignment = { permissionId: string; permissionKey: string; effect: 'allow' | 'deny' };

const ROLE_INFO: Record<string, { label: string; hint: string }> = {
  org_owner: { label: 'Chủ sở hữu', hint: 'Toàn quyền trong tổ chức, kể cả phân quyền cho người khác' },
  org_admin: { label: 'Quản trị tổ chức', hint: 'Quản lý sự kiện, đơn hàng và phân quyền thành viên' },
  organizer: { label: 'Nhà tổ chức', hint: 'Tạo và vận hành sự kiện của tổ chức' },
  org_staff: { label: 'Nhân viên', hint: 'Soát vé tại cổng được phân công' },
};
/** Vai trò mà người dùng tự gỡ khỏi chính mình sẽ mất quyền vào lại màn này. */
const SELF_LOCKED_ROLES = new Set(['org_owner', 'org_admin']);
/** `customer` được seed với scope organization nhưng không phải vai trò làm việc trong tổ chức. */
const HIDDEN_ROLES = new Set(['customer']);

const roleLabel = (name: string) => ROLE_INFO[name]?.label ?? name;

const STATUS: Record<Member['status'], { label: string; tone: BadgeTone }> = {
  active: { label: 'Đang hoạt động', tone: 'success' },
  suspended: { label: 'Tạm ngưng', tone: 'warning' },
  left: { label: 'Đã rời', tone: 'neutral' },
};

function formatDate(value?: string | null) {
  if (!value) return '';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '' : date.toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric' });
}

const selectClass = 'h-9 min-w-0 flex-1 rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface)] px-3 text-sm text-[var(--tbx-ink)] outline-none focus:border-[var(--tbx-border-strong)] [&>option]:bg-[var(--tbx-surface)]';

export default function OrganizerMembersPage() {
  const navigate = useNavigate();
  const { hasPermission, session, reloadSession, logout } = useAuth();
  const canManage = hasPermission('identity.roles.manage.org');
  const orgId = getCurrentOrganizationId() ?? '';
  const orgIdRef = useRef(orgId);
  orgIdRef.current = orgId;
  const base = `/api/v1/orgs/${encodeURIComponent(orgId)}`;

  const [members, setMembers] = useState<Member[]>([]);
  const [memberRoles, setMemberRoles] = useState<Record<string, RoleAssignment[]>>({});
  const [roles, setRoles] = useState<Role[]>([]);
  const [permissions, setPermissions] = useState<Permission[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [reloadKey, setReloadKey] = useState(0);

  const [selected, setSelected] = useState<Member | null>(null);
  const [overrides, setOverrides] = useState<PermissionAssignment[]>([]);
  const [panelLoading, setPanelLoading] = useState(false);
  const [panelError, setPanelError] = useState('');
  const [notice, setNotice] = useState('');
  const [busy, setBusy] = useState(false);
  const [roleId, setRoleId] = useState('');
  const [permissionId, setPermissionId] = useState('');
  const [effect, setEffect] = useState<'allow' | 'deny'>('allow');
  const [showOverrideForm, setShowOverrideForm] = useState(false);

  const headers = useMemo(() => organizationHeaders(), []);

  // Danh sách thành viên + vai trò của từng người (để hiện chip trên bảng).
  useEffect(() => {
    if (!orgId) { setLoading(false); return; }
    const controller = new AbortController();
    const { signal } = controller;
    setLoading(true);
    setError('');
    (async () => {
      try {
        const list = await apiFetch<Member[]>(`${base}/members`, { signal, headers });
        let rolesByUser: Record<string, RoleAssignment[]> = {};
        if (canManage) {
          const [nextRoles, nextPermissions, assignments] = await Promise.all([
            apiFetch<Role[]>(`${base}/roles`, { signal, headers }),
            apiFetch<Permission[]>(`${base}/permissions`, { signal, headers }),
            Promise.all(list.filter((m) => m.status !== 'left').map(async (m) =>
              [m.userId, await apiFetch<RoleAssignment[]>(`${base}/members/${encodeURIComponent(m.userId)}/roles`, { signal, headers })] as const)),
          ]);
          setRoles(nextRoles.filter((role) => role.scope === 'organization' && !HIDDEN_ROLES.has(role.name)));
          setPermissions(nextPermissions);
          rolesByUser = Object.fromEntries(assignments);
        }
        if (signal.aborted) return;
        setMembers(list);
        setMemberRoles(rolesByUser);
      } catch (cause) {
        if (!signal.aborted) setError(operationError(cause));
      } finally {
        if (!signal.aborted) setLoading(false);
      }
    })();
    return () => controller.abort();
  }, [base, canManage, headers, orgId, reloadKey]);

  const loadPanel = useCallback(async (member: Member) => {
    setPanelLoading(true);
    setPanelError('');
    try {
      const path = `${base}/members/${encodeURIComponent(member.userId)}`;
      const [nextRoles, nextOverrides] = await Promise.all([
        apiFetch<RoleAssignment[]>(`${path}/roles`, { headers }),
        apiFetch<PermissionAssignment[]>(`${path}/permissions`, { headers }),
      ]);
      if (orgIdRef.current !== member.orgId) return;
      setMemberRoles((current) => ({ ...current, [member.userId]: nextRoles }));
      setOverrides(nextOverrides);
    } catch (cause) {
      setPanelError(operationError(cause));
    } finally {
      setPanelLoading(false);
    }
  }, [base, headers]);

  const openPanel = (member: Member) => {
    setSelected(member);
    setNotice('');
    setRoleId('');
    setPermissionId('');
    setShowOverrideForm(false);
    setOverrides([]);
    void loadPanel(member);
  };

  const mutate = async (path: string, method: 'POST' | 'DELETE', body?: unknown, done?: string) => {
    if (!selected || selected.status !== 'active' || !canManage) return;
    setBusy(true);
    setPanelError('');
    setNotice('');
    try {
      await apiFetch(`${base}/members/${encodeURIComponent(selected.userId)}/${path}`, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      setNotice(done ?? 'Đã lưu thay đổi.');
      if (selected.userId === session?.subject) await reloadSession();
      await loadPanel(selected);
    } catch (cause) {
      setPanelError(operationError(cause));
    } finally {
      setBusy(false);
    }
  };

  const assignRole = (event: FormEvent) => {
    event.preventDefault();
    if (!roleId) return;
    const role = roles.find((item) => item.id === roleId);
    setRoleId('');
    void mutate('roles', 'POST', { roleId, orgId }, `Đã gán vai trò ${role ? roleLabel(role.name) : ''}.`);
  };

  const addOverride = (event: FormEvent) => {
    event.preventDefault();
    if (!permissionId) return;
    setPermissionId('');
    setShowOverrideForm(false);
    void mutate('permissions', 'POST', { permissionId, effect }, effect === 'allow' ? 'Đã cho phép quyền riêng.' : 'Đã từ chối quyền riêng.');
  };

  const isSelf = (member: Member) => member.userId === session?.subject;
  const assigned = selected ? memberRoles[selected.userId] ?? [] : [];
  const assignable = roles.filter((role) => !assigned.some((item) => item.roleId === role.id));
  const overridable = permissions.filter((permission) => !overrides.some((item) => item.permissionId === permission.id));
  const editable = Boolean(selected && selected.status === 'active' && canManage);

  return (
    <OrganizerLayout
      activeItem="members"
      title={<span className="font-medium text-[var(--tbx-ink)]">Thành viên</span>}
      onNavigate={(item) => navigate(ORGANIZER_NAV_ROUTES[item])}
      onNavigateAccount={() => navigate('/admin')}
      onLogout={() => { void logout().then(() => navigate('/')); }}
    >
      <div className="mx-auto max-w-[1200px] space-y-5 px-4 py-6 sm:px-8 sm:py-8">
        <PageHeader
          title="Thành viên"
          description="Quản trị viên hệ thống thêm người vào tổ chức. Bạn gán vai trò để quyết định mỗi người làm được gì."
          actions={(
            <p className="flex items-center gap-2 rounded-[10px] border border-[var(--tbx-border)] px-3 py-2 text-[13px] text-[var(--tbx-text-secondary)]">
              <Info className="h-4 w-4 text-[var(--tbx-muted)]" aria-hidden="true" />
              Cần thêm người? Liên hệ quản trị viên hệ thống
            </p>
          )}
        />

        {!orgId ? (
          <StateBlock kind="empty" title="Chưa chọn tổ chức" hint="Chọn tổ chức ở thanh bên để xem thành viên." />
        ) : loading ? (
          <StateBlock kind="loading" title="Đang tải thành viên…" />
        ) : error ? (
          <StateBlock kind="error" title={error} action={<OcButton size="sm" onClick={() => setReloadKey((key) => key + 1)}>Thử lại</OcButton>} />
        ) : members.length === 0 ? (
          <StateBlock kind="empty" title="Tổ chức chưa có thành viên" hint="Quản trị viên hệ thống thêm người vào tổ chức, sau đó bạn gán vai trò tại đây." />
        ) : (
          <div className="oc-panel overflow-x-auto" role="region" aria-label="Danh sách thành viên" tabIndex={0}>
            <table className="oc-table">
              <caption className="sr-only">Thành viên tổ chức</caption>
              <thead>
                <tr>
                  <th scope="col">Thành viên</th>
                  {canManage && <th scope="col">Vai trò</th>}
                  <th scope="col">Trạng thái</th>
                  <th scope="col">Tham gia</th>
                  {canManage && <th scope="col"><span className="sr-only">Thao tác</span></th>}
                </tr>
              </thead>
              <tbody>
                {members.map((member) => {
                  const name = member.displayName || member.email || member.userId.slice(0, 8);
                  const memberRoleList = memberRoles[member.userId] ?? [];
                  return (
                    <tr key={member.id} aria-selected={selected?.id === member.id || undefined}>
                      <td>
                        <div className="flex items-center gap-3">
                          <span className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-[var(--tbx-surface-muted)] text-xs font-medium" aria-hidden="true">{name.slice(0, 1).toUpperCase()}</span>
                          <div className="min-w-0">
                            <p className="truncate font-medium">{name}{isSelf(member) && <span className="text-[var(--tbx-muted)]"> · Bạn</span>}</p>
                            {member.email && <p className="truncate text-xs text-[var(--tbx-muted)]">{member.email}</p>}
                          </div>
                        </div>
                      </td>
                      {canManage && (
                        <td className="min-w-[12rem]">
                          <div className="flex flex-wrap gap-1">
                            {memberRoleList.length === 0
                              ? <span className="whitespace-nowrap text-xs text-[var(--tbx-muted)]">{member.status === 'left' ? '—' : 'Chưa có vai trò'}</span>
                              : memberRoleList.map((role) => (
                                <span key={role.roleId} className="inline-flex h-6 items-center whitespace-nowrap rounded-md bg-[var(--tbx-surface-muted)] px-2 text-xs text-[var(--tbx-text-secondary)]">{roleLabel(role.roleName)}</span>
                              ))}
                          </div>
                        </td>
                      )}
                      <td><StatusBadge tone={STATUS[member.status].tone}>{STATUS[member.status].label}</StatusBadge></td>
                      <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-muted)]">{formatDate(member.joinedAt)}</td>
                      {canManage && (
                        <td className="whitespace-nowrap text-right">
                          {member.status === 'active' && (
                            <OcButton size="sm" onClick={() => openPanel(member)} aria-label={`Phân quyền cho ${name}`}>
                              Phân quyền
                              <ShieldCheck className="h-3.5 w-3.5" aria-hidden="true" />
                            </OcButton>
                          )}
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <DialogPrimitive.Root open={selected !== null} onOpenChange={(open) => { if (!open && !busy) setSelected(null); }}>
        <DialogPrimitive.Portal>
          <DialogPrimitive.Overlay className="fixed inset-0 z-40 bg-black/50" />
          <DialogPrimitive.Content className="oc fixed inset-y-0 right-0 z-50 flex w-full max-w-[420px] flex-col border-l border-[var(--tbx-border)] bg-[var(--tbx-surface)] text-[var(--tbx-ink)] shadow-[0_8px_32px_rgba(0,0,0,0.5)] focus:outline-none">
            {selected && (
              <>
                <div className="flex items-start justify-between gap-3 border-b border-[var(--tbx-border)] p-5">
                  <div className="min-w-0">
                    <p className="text-xs text-[var(--tbx-muted)]">Phân quyền</p>
                    <DialogPrimitive.Title className="mt-1 truncate text-lg font-medium">{selected.displayName || selected.email || 'Thành viên'}</DialogPrimitive.Title>
                    <DialogPrimitive.Description className="mt-1 truncate text-xs text-[var(--tbx-muted)]">
                      {[selected.email, selected.joinedAt && `Tham gia ${formatDate(selected.joinedAt)}`].filter(Boolean).join(' · ')}
                    </DialogPrimitive.Description>
                  </div>
                  <DialogPrimitive.Close aria-label="Đóng phân quyền" disabled={busy} className="grid h-8 w-8 shrink-0 place-items-center rounded-lg border border-[var(--tbx-border)] text-[var(--tbx-text-secondary)] hover:bg-[var(--tbx-surface-elevated)]">
                    <X className="h-4 w-4" aria-hidden="true" />
                  </DialogPrimitive.Close>
                </div>

                <div className="min-h-0 flex-1 overflow-y-auto">
                  {(notice || panelError) && (
                    <p role={panelError ? 'alert' : 'status'} className={`mx-5 mt-4 rounded-[10px] border px-3 py-2 text-xs ${panelError ? 'border-[var(--tbx-danger-soft)] bg-[var(--tbx-danger-soft)] text-[var(--tbx-danger)]' : 'border-[var(--tbx-border)] text-[var(--tbx-text-secondary)]'}`}>
                      {panelError || notice}
                    </p>
                  )}

                  <section aria-labelledby="member-roles-title" className="space-y-3 border-b border-[var(--tbx-border)] p-5">
                    <div className="flex items-center justify-between">
                      <div>
                        <h3 id="member-roles-title" className="text-sm font-medium">Vai trò</h3>
                        <p className="text-xs text-[var(--tbx-muted)]">Áp dụng cho mọi sự kiện của tổ chức</p>
                      </div>
                      <span className="oc-mono text-xs text-[var(--tbx-muted)]">{assigned.length}</span>
                    </div>
                    {panelLoading ? (
                      <p className="text-xs text-[var(--tbx-muted)]" aria-live="polite">Đang tải…</p>
                    ) : assigned.length === 0 ? (
                      <p className="rounded-[10px] border border-[var(--tbx-border)] p-3 text-xs text-[var(--tbx-muted)]">Chưa có vai trò. Người này chưa làm được việc gì trong tổ chức.</p>
                    ) : (
                      <ul className="space-y-2">
                        {assigned.map((role) => {
                          const locked = isSelf(selected) && SELF_LOCKED_ROLES.has(role.roleName);
                          return (
                            <li key={role.roleId} className="flex items-center gap-3 rounded-[10px] bg-[var(--tbx-surface-elevated)] p-3">
                              <div className="min-w-0 flex-1">
                                <p className="text-sm font-medium">{roleLabel(role.roleName)}</p>
                                {ROLE_INFO[role.roleName] && <p className="text-xs text-[var(--tbx-muted)]">{ROLE_INFO[role.roleName].hint}</p>}
                              </div>
                              <OcButton
                                size="sm"
                                variant="ghost"
                                disabled={!editable || busy || locked}
                                title={locked ? 'Bạn không thể tự gỡ vai trò quản trị của chính mình' : undefined}
                                aria-label={`Gỡ vai trò ${roleLabel(role.roleName)}`}
                                onClick={() => void mutate(`roles/${encodeURIComponent(role.roleId)}`, 'DELETE', undefined, `Đã gỡ vai trò ${roleLabel(role.roleName)}.`)}
                              >
                                Gỡ
                              </OcButton>
                            </li>
                          );
                        })}
                      </ul>
                    )}
                    {editable && assignable.length > 0 && (
                      <form className="flex gap-2" onSubmit={assignRole}>
                        <label htmlFor="member-role-select" className="sr-only">Thêm vai trò</label>
                        <select id="member-role-select" value={roleId} onChange={(e) => setRoleId(e.target.value)} className={selectClass}>
                          <option value="">Chọn vai trò</option>
                          {assignable.map((role) => <option key={role.id} value={role.id}>{roleLabel(role.name)}</option>)}
                        </select>
                        <OcButton type="submit" size="sm" disabled={!roleId || busy}>Gán<Plus className="h-3.5 w-3.5" aria-hidden="true" /></OcButton>
                      </form>
                    )}
                    <p className="text-xs text-[var(--tbx-muted)]">Tổ chức luôn cần ít nhất một Chủ sở hữu đang hoạt động.</p>
                  </section>

                  <section aria-labelledby="member-overrides-title" className="space-y-3 p-5">
                    <div className="flex items-center justify-between">
                      <div>
                        <h3 id="member-overrides-title" className="text-sm font-medium">Quyền riêng</h3>
                        <p className="text-xs text-[var(--tbx-muted)]">Nâng cao: ghi đè quyền của vai trò cho riêng người này</p>
                      </div>
                      <span className="oc-mono text-xs text-[var(--tbx-muted)]">{overrides.length}</span>
                    </div>
                    {!panelLoading && overrides.length === 0 && (
                      <p className="rounded-[10px] border border-[var(--tbx-border)] p-3 text-xs text-[var(--tbx-muted)]">Chưa có quyền riêng. Quyền hiện tại lấy hoàn toàn từ vai trò.</p>
                    )}
                    {overrides.length > 0 && (
                      <ul className="space-y-2">
                        {overrides.map((item) => {
                          const permission = permissions.find((p) => p.id === item.permissionId);
                          return (
                            <li key={item.permissionId} className="flex items-center gap-3 rounded-[10px] bg-[var(--tbx-surface-elevated)] p-3">
                              <div className="min-w-0 flex-1">
                                <p className="oc-mono truncate text-xs" title={item.permissionKey}>{item.permissionKey}</p>
                                {permission?.description && <p className="truncate text-xs text-[var(--tbx-muted)]" title={permission.description}>{permission.description}</p>}
                              </div>
                              <StatusBadge tone={item.effect === 'allow' ? 'success' : 'danger'}>{item.effect === 'allow' ? 'Cho phép' : 'Từ chối'}</StatusBadge>
                              <OcButton size="sm" variant="ghost" disabled={!editable || busy} aria-label={`Bỏ quyền riêng ${item.permissionKey}`} onClick={() => void mutate(`permissions/${encodeURIComponent(item.permissionId)}`, 'DELETE', undefined, 'Đã bỏ quyền riêng.')}>Bỏ</OcButton>
                            </li>
                          );
                        })}
                      </ul>
                    )}
                    {editable && (showOverrideForm ? (
                      <form className="space-y-2" onSubmit={addOverride}>
                        <label htmlFor="member-permission-select" className="sr-only">Quyền</label>
                        <select id="member-permission-select" value={permissionId} onChange={(e) => setPermissionId(e.target.value)} className={`${selectClass} w-full`}>
                          <option value="">Chọn quyền</option>
                          {overridable.map((permission) => <option key={permission.id} value={permission.id}>{permission.key}</option>)}
                        </select>
                        <div className="flex gap-2">
                          <label htmlFor="member-permission-effect" className="sr-only">Tác động</label>
                          <select id="member-permission-effect" value={effect} onChange={(e) => setEffect(e.target.value as 'allow' | 'deny')} className={selectClass}>
                            <option value="allow">Cho phép</option>
                            <option value="deny">Từ chối</option>
                          </select>
                          <OcButton type="button" size="sm" variant="ghost" onClick={() => setShowOverrideForm(false)}>Huỷ</OcButton>
                          <OcButton type="submit" size="sm" disabled={!permissionId || busy}>Thêm</OcButton>
                        </div>
                      </form>
                    ) : (
                      <OcButton size="sm" onClick={() => setShowOverrideForm(true)}>Thêm quyền riêng<Plus className="h-3.5 w-3.5" aria-hidden="true" /></OcButton>
                    ))}
                  </section>
                </div>

                <p className="flex items-center gap-2 border-t border-[var(--tbx-border)] px-5 py-4 text-xs text-[var(--tbx-muted)]">
                  <History className="h-3.5 w-3.5" aria-hidden="true" />
                  Mỗi thay đổi được ghi vào nhật ký của tổ chức
                </p>
              </>
            )}
          </DialogPrimitive.Content>
        </DialogPrimitive.Portal>
      </DialogPrimitive.Root>
    </OrganizerLayout>
  );
}
