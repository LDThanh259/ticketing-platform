import { useCallback, useEffect, useMemo, useState } from 'react';
import { Navigate, useParams } from 'react-router-dom';
import { Plus } from 'lucide-react';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { StatusBadge } from './ui';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { useEventAccess } from '../shared/eventAccess';
import { ForbiddenPage } from '../shared/RouteStates';
import { ApiError } from '../shared/apiTypes';
import {
  ASSIGNABLE_EVENT_ROLES,
  EVENT_PERMISSION_LABELS,
  EVENT_ROLE_LABELS,
  EVENT_ROLE_PERMISSIONS,
  eventStaffApi,
  type EventMemberCandidateDto,
  type EventMemberDto,
  type EventMemberListDto,
} from '../shared/eventStaffApi';

const inputClass = 'mt-1 h-10 w-full rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] px-3 text-sm text-[var(--tbx-ink)] outline-none transition focus:ring-2 focus:ring-[var(--tbx-focus)]/20';
const primaryClass = 'inline-flex min-h-10 items-center justify-center gap-1.5 rounded-lg bg-[var(--tbx-accent)] px-4 text-sm font-medium text-[var(--tbx-on-accent)] transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50';
const secondaryClass = 'inline-flex min-h-9 items-center rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)] transition hover:bg-[var(--tbx-surface-elevated)] disabled:opacity-50';
const dangerClass = 'inline-flex min-h-9 items-center rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-danger)] transition hover:bg-[var(--tbx-danger-soft)] disabled:opacity-50';

function personName(person: { displayName?: string | null; email?: string | null }) {
  return person.displayName?.trim() || person.email || 'Không rõ tên';
}

/** Ngày hết hạn từ ô date: hết ngày theo giờ máy, gửi lên dạng UTC. */
function expiryFromInput(value: string): string | null {
  if (!value) return null;
  const [year, month, day] = value.split('-').map(Number);
  return new Date(year, month - 1, day, 23, 59, 59).toISOString();
}

function expiryToInput(value?: string | null): string {
  if (!value) return '';
  const date = new Date(value);
  const pad = (part: number) => String(part).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 409) return 'Nhân sự này vừa được người khác thay đổi. Tải lại danh sách rồi thử lại.';
    if (error.status === 403) return 'Bạn không có quyền thực hiện thao tác này.';
    return error.message || 'Thao tác không thành công.';
  }
  return 'Thao tác không thành công. Kiểm tra kết nối rồi thử lại.';
}

function RolePicker({ value, onChange, idPrefix }: { value: string[]; onChange: (roles: string[]) => void; idPrefix: string }) {
  return (
    <fieldset className="flex flex-wrap gap-4">
      <legend className="sr-only">Vai trò</legend>
      {ASSIGNABLE_EVENT_ROLES.map((role) => (
        <label key={role} htmlFor={`${idPrefix}-${role}`} className="flex items-center gap-2 text-sm text-[var(--tbx-ink)]">
          <input
            id={`${idPrefix}-${role}`}
            type="checkbox"
            checked={value.includes(role)}
            onChange={(event) => onChange(event.target.checked ? [...value, role] : value.filter((item) => item !== role))}
          />
          {EVENT_ROLE_LABELS[role]}
        </label>
      ))}
    </fieldset>
  );
}

function PermissionPreview({ roles }: { roles: string[] }) {
  const permissions = [...new Set(roles.flatMap((role) => EVENT_ROLE_PERMISSIONS[role] ?? []))];
  if (permissions.length === 0) return <p className="text-xs text-[var(--tbx-muted)]">Chọn ít nhất một vai trò.</p>;
  return (
    <p className="text-xs text-[var(--tbx-muted)]">
      Sẽ có quyền: {permissions.map((permission) => EVENT_PERMISSION_LABELS[permission] ?? permission).join(', ')}.
      {' '}Không gồm tài khoản nhận tiền, đơn hàng hay tài chính.
    </p>
  );
}

function AddMemberPanel({ eventId, candidates, onDone, onCancel }: {
  eventId: string;
  candidates: EventMemberCandidateDto[];
  onDone: (message: string) => void;
  onCancel: () => void;
}) {
  const [userId, setUserId] = useState('');
  const [roles, setRoles] = useState<string[]>(['event_manager']);
  const [expiry, setExpiry] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const created = await eventStaffApi.assign(eventId, { userId, roles, expiresAt: expiryFromInput(expiry) });
      onDone(`Đã thêm ${personName(created)} vào nhân sự sự kiện.`);
    } catch (caught) {
      setError(errorMessage(caught));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section aria-labelledby="add-staff-title" className="oc-panel space-y-4 p-5">
      <div>
        <h2 id="add-staff-title" className="text-sm font-semibold text-[var(--tbx-ink)]">Thêm nhân sự · Chọn từ BTC</h2>
        <p className="mt-1 text-xs text-[var(--tbx-muted)]">Chỉ thành viên đang hoạt động của ban tổ chức. Mời người ngoài qua email có ở đợt sau.</p>
      </div>
      {error && <p role="alert" className="text-sm text-[var(--tbx-danger)]">{error}</p>}
      <form
        className="space-y-4"
        onSubmit={(event) => { event.preventDefault(); if (userId && roles.length > 0) void submit(); }}
      >
        <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_200px]">
          <div>
            <label htmlFor="add-staff-user" className="text-xs text-[var(--tbx-muted)]">Thành viên BTC</label>
            <select id="add-staff-user" className={inputClass} value={userId} onChange={(event) => setUserId(event.target.value)} required>
              <option value="">{candidates.length === 0 ? 'Không còn thành viên để thêm' : 'Chọn thành viên'}</option>
              {candidates.map((candidate) => (
                <option key={candidate.userId} value={candidate.userId}>
                  {personName(candidate)}{candidate.email && candidate.displayName ? ` · ${candidate.email}` : ''}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label htmlFor="add-staff-expiry" className="text-xs text-[var(--tbx-muted)]">Hết hạn (tùy chọn)</label>
            <input id="add-staff-expiry" type="date" className={inputClass} value={expiry} onChange={(event) => setExpiry(event.target.value)} />
          </div>
        </div>
        <RolePicker idPrefix="add-role" value={roles} onChange={setRoles} />
        <PermissionPreview roles={roles} />
        <div className="flex gap-2">
          <button type="submit" className={primaryClass} disabled={busy || !userId || roles.length === 0}>Thêm nhân sự</button>
          <button type="button" className={secondaryClass} onClick={onCancel} disabled={busy}>Hủy</button>
        </div>
      </form>
    </section>
  );
}

function MemberRow({ eventId, member, busy, onSaved, onRevoke, onError }: {
  eventId: string;
  member: EventMemberDto;
  busy: boolean;
  onSaved: (message: string) => void;
  onRevoke: (member: EventMemberDto) => void;
  onError: (message: string) => void;
}) {
  const [editing, setEditing] = useState(false);
  const [roles, setRoles] = useState(member.roles);
  const [expiry, setExpiry] = useState(expiryToInput(member.expiresAt));
  const [saving, setSaving] = useState(false);
  const suspended = member.status === 'suspended';

  const save = async () => {
    setSaving(true);
    try {
      const expiresAt = expiryFromInput(expiry);
      await eventStaffApi.update(eventId, member.id, {
        roles,
        expiresAt,
        clearExpiry: !expiresAt && !!member.expiresAt,
        rowVersion: member.rowVersion,
      });
      setEditing(false);
      onSaved(`Đã cập nhật ${personName(member)}.`);
    } catch (caught) {
      onError(errorMessage(caught));
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <tr>
        <th scope="row" className="font-normal">
          <span className="block text-sm text-[var(--tbx-ink)]">{personName(member)}</span>
          {member.displayName && member.email && <span className="block text-xs text-[var(--tbx-muted)]">{member.email}</span>}
        </th>
        <td className="text-[var(--tbx-text-secondary)]">{member.source === 'external' ? 'Bên ngoài' : 'BTC'}</td>
        <td>
          <div className="flex flex-wrap gap-1.5">
            {member.roles.map((role) => <StatusBadge key={role} tone="info">{EVENT_ROLE_LABELS[role] ?? role}</StatusBadge>)}
          </div>
        </td>
        <td className="text-[var(--tbx-text-secondary)]">
          {member.expiresAt ? new Date(member.expiresAt).toLocaleDateString('vi-VN') : 'Không giới hạn'}
        </td>
        <td>{suspended ? <StatusBadge tone="warning">Tạm khóa</StatusBadge> : member.status === 'expired' ? <StatusBadge tone="neutral">Hết hạn</StatusBadge> : <StatusBadge tone="success">Đang hoạt động</StatusBadge>}</td>
        <td>
          <div className="flex justify-end gap-2">
            <button type="button" className={secondaryClass} disabled={busy || saving} onClick={() => { setRoles(member.roles); setExpiry(expiryToInput(member.expiresAt)); setEditing((value) => !value); }}>
              {editing ? 'Đóng' : 'Sửa'}
            </button>
            <button type="button" className={dangerClass} disabled={busy || saving} onClick={() => onRevoke(member)}>Thu hồi</button>
          </div>
        </td>
      </tr>
      {editing && (
        <tr>
          <td colSpan={6} className="bg-[var(--tbx-surface)]">
            <form className="space-y-3 py-2" onSubmit={(event) => { event.preventDefault(); if (roles.length > 0) void save(); }}>
              <RolePicker idPrefix={`edit-${member.id}`} value={roles} onChange={setRoles} />
              <PermissionPreview roles={roles} />
              <div className="flex flex-wrap items-end gap-3">
                <div className="w-[200px]">
                  <label htmlFor={`edit-expiry-${member.id}`} className="text-xs text-[var(--tbx-muted)]">Hết hạn (để trống là không giới hạn)</label>
                  <input id={`edit-expiry-${member.id}`} type="date" className={inputClass} value={expiry} onChange={(event) => setExpiry(event.target.value)} />
                </div>
                <button type="submit" className={primaryClass} disabled={saving || roles.length === 0}>Lưu thay đổi</button>
              </div>
            </form>
          </td>
        </tr>
      )}
    </>
  );
}

function isStaffDisabled(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404 && String(error.problem?.code ?? '') === '3040';
}

function OrganizationMembersRedirect({ orgId }: { orgId?: string }) {
  if (orgId) setCurrentOrganizationId(orgId);
  return <Navigate to="/my-events/members" replace />;
}

/** Nhân sự của một sự kiện (Đợt 1: thành viên BTC). Flag tắt thì giữ trang thành viên BTC cũ. */
export default function EventTeamPage() {
  const { orgId, eventId = '' } = useParams();
  const access = useEventAccess();
  const [list, setList] = useState<EventMemberListDto | null>(null);
  const [candidates, setCandidates] = useState<EventMemberCandidateDto[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [adding, setAdding] = useState(false);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  // GET /members trả 404 (code 3040) khi flag EventMembershipV1 tắt. /access thì vẫn trả quyền
  // của người tạo nên không dùng được để biết flag.
  const [staffDisabled, setStaffDisabled] = useState(false);

  const canManage = access?.status === 'ready' && access.has('event.staff.manage');

  useEffect(() => {
    if (!canManage) return undefined;
    const controller = new AbortController();
    setLoadError(null);
    Promise.all([
      eventStaffApi.listMembers(eventId, controller.signal),
      eventStaffApi.listCandidates(eventId, controller.signal),
    ])
      .then(([members, people]) => {
        if (controller.signal.aborted) return;
        setList(members);
        setCandidates(people);
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return;
        if (isStaffDisabled(caught)) setStaffDisabled(true);
        else setLoadError(errorMessage(caught));
      });
    return () => controller.abort();
  }, [canManage, eventId, reloadKey]);

  const reload = useCallback((message?: string) => {
    if (message) setNotice(message);
    setError(null);
    setAdding(false);
    setReloadKey((key) => key + 1);
  }, []);

  const revoke = async (member: EventMemberDto) => {
    setBusy(true);
    setError(null);
    try {
      const preview = await eventStaffApi.revoke(eventId, member.id, member.rowVersion, true);
      const shifts = preview.affectedShifts > 0 ? `\n${preview.affectedShifts} ca trực đang mở sẽ kết thúc ngay.` : '';
      if (!window.confirm(`Thu hồi ${personName(member)} khỏi nhân sự sự kiện?${shifts}\nQuyền từ vai trò ban tổ chức (nếu có) vẫn giữ nguyên.`)) return;
      await eventStaffApi.revoke(eventId, member.id, member.rowVersion);
      reload(`Đã thu hồi ${personName(member)}.`);
    } catch (caught) {
      setError(errorMessage(caught));
    } finally {
      setBusy(false);
    }
  };

  const memberIds = useMemo(() => new Set(list?.members.map((member) => member.userId) ?? []), [list]);
  const freeCandidates = candidates.filter((candidate) => !memberIds.has(candidate.userId));
  const needle = query.trim().toLowerCase();
  const members = (list?.members ?? []).filter((member) => !needle || personName(member).toLowerCase().includes(needle) || member.email?.toLowerCase().includes(needle));

  // Không quản lý được nhân sự sự kiện (flag tắt, hoặc chỉ có quyền thành viên cấp tổ chức):
  // giữ hành vi cũ, mở trang thành viên BTC. Route guard đã bảo đảm có quyền tổ chức
  // hoặc event.staff.manage, nên thiếu event.staff.manage ở đây nghĩa là có quyền tổ chức.
  const fallback = staffDisabled || access?.status === 'disabled' || (access?.status === 'ready' && !canManage);
  if (fallback) return <OrganizationMembersRedirect orgId={orgId} />;
  if (access?.status === 'error') return <ForbiddenPage />;

  return (
    <EventWorkspace
      eventId={eventId}
      title={access?.access?.title ?? 'Đang tải sự kiện…'}
      activeTab="team"
      subtitle="Ai được làm gì trên sự kiện này. Vai trò ban tổ chức vẫn quản lý ở trang Thành viên BTC."
    >
      <WorkspaceState
        loading={!list && !loadError}
        error={loadError}
        isEmpty={false}
        emptyTitle=""
        onRetry={() => reload()}
      >
        <div className="space-y-5">
          {notice && <div role="status" className="rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-surface)] px-4 py-3 text-sm text-[var(--tbx-ink)]">{notice}</div>}
          {error && <div role="alert" className="rounded-lg bg-[var(--tbx-danger-soft)] px-4 py-3 text-sm text-[var(--tbx-danger)]">{error}</div>}

          {list && list.inheritedManagers.length > 0 && (
            <section aria-labelledby="inherited-title">
              <h2 id="inherited-title" className="text-xs font-medium uppercase tracking-wide text-[var(--tbx-muted)]">Kế thừa từ BTC</h2>
              <ul className="mt-2 flex flex-wrap gap-2">
                {list.inheritedManagers.map((manager) => (
                  <li key={manager.userId} className="flex items-center gap-2 rounded-lg border border-[var(--tbx-border)] px-3 py-2 text-sm text-[var(--tbx-ink)]">
                    {personName(manager)}
                    <StatusBadge tone="neutral">Quản lý</StatusBadge>
                  </li>
                ))}
              </ul>
              <p className="mt-2 text-xs text-[var(--tbx-muted)]">Chủ và quản trị BTC có quyền trên mọi sự kiện của tổ chức; không thu hồi ở đây.</p>
            </section>
          )}

          <div className="flex flex-wrap items-center justify-between gap-3">
            <input
              type="search"
              aria-label="Tìm kiếm nhân sự"
              placeholder="Tìm kiếm nhân sự..."
              className={`${inputClass} mt-0 max-w-xs`}
              value={query}
              onChange={(event) => setQuery(event.target.value)}
            />
            {!adding && (
              <button type="button" className={primaryClass} onClick={() => { setAdding(true); setNotice(null); }}>
                <Plus className="h-4 w-4" aria-hidden="true" /> Thêm nhân sự
              </button>
            )}
          </div>

          {adding && <AddMemberPanel eventId={eventId} candidates={freeCandidates} onDone={reload} onCancel={() => setAdding(false)} />}

          <section aria-label={`Thành viên (${list?.members.length ?? 0})`} className="overflow-x-auto">
            {members.length === 0 ? (
              <p className="border-y border-[var(--tbx-border)] py-8 text-center text-sm text-[var(--tbx-muted)]">
                {needle ? 'Không có nhân sự khớp tìm kiếm.' : 'Sự kiện chưa có nhân sự được phân công.'}
              </p>
            ) : (
              <table className="oc-table min-w-[720px]">
                <caption className="sr-only">Nhân sự sự kiện</caption>
                <thead>
                  <tr>
                    <th scope="col">Họ tên</th>
                    <th scope="col">Nguồn</th>
                    <th scope="col">Vai trò</th>
                    <th scope="col">Thời hạn</th>
                    <th scope="col">Trạng thái</th>
                    <th scope="col"><span className="sr-only">Thao tác</span></th>
                  </tr>
                </thead>
                <tbody>
                  {members.map((member) => (
                    <MemberRow
                      key={`${member.id}:${member.rowVersion}`}
                      eventId={eventId}
                      member={member}
                      busy={busy}
                      onSaved={reload}
                      onRevoke={(target) => void revoke(target)}
                      onError={setError}
                    />
                  ))}
                </tbody>
              </table>
            )}
          </section>
        </div>
      </WorkspaceState>
    </EventWorkspace>
  );
}
