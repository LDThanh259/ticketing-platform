import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import EventWorkspace from './EventWorkspace';
import { apiFetch } from '../shared/apiClient.v2';
import { operationError } from '../shared/operationErrors';
import { useConfirm } from '../components/ui/ConfirmDialog';
import type { UserDto, UserRoleAssignment } from '../admin/users/UsersPage';

type Member = {
  userId: string;
  email?: string;
  displayName?: string;
  status: 'active' | 'suspended' | 'left';
  rowVersion: number;
};
type Role = { id: string; name: string };
const field =
  'min-h-11 rounded-lg border border-border bg-base px-3 py-2 text-sm text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent';
const button =
  'min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent disabled:opacity-50';
export default function EventTeamPage() {
  const confirm = useConfirm();
  const { orgId = '', eventId = '' } = useParams();
  const [members, setMembers] = useState<Member[]>([]);
  const [candidates, setCandidates] = useState<UserDto[]>([]);
  const [roles, setRoles] = useState<Role[]>([]);
  const [assigned, setAssigned] = useState<UserRoleAssignment[]>([]);
  const [selected, setSelected] = useState<Member | null>(null);
  const [userId, setUserId] = useState('');
  const [roleId, setRoleId] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [change, setChange] = useState<{ member: Member; status: Member['status'] } | null>(null);
  const base = `/api/v1/orgs/${encodeURIComponent(orgId)}`;
  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError('');
      try {
        const [next, users, availableRoles] = await Promise.all([
          apiFetch<Member[]>(`${base}/members`, { signal }),
          apiFetch<UserDto[]>(`${base}/members/candidates`, { signal }),
          apiFetch<Role[]>(`${base}/roles`, { signal }),
        ]);
        if (!signal?.aborted) {
          setMembers(next);
          setCandidates(users);
          setRoles(availableRoles);
        }
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [base]
  );
  useEffect(() => {
    const c = new AbortController();
    setSelected(null);
    setAssigned([]);
    void load(c.signal);
    return () => c.abort();
  }, [load]);
  useEffect(() => {
    setAssigned([]);
    setRoleId('');
    if (!selected) return;
    const c = new AbortController();
    apiFetch<UserRoleAssignment[]>(`${base}/members/${selected.userId}/roles`, { signal: c.signal })
      .then((items) => {
        if (!c.signal.aborted) setAssigned(items);
      })
      .catch((e) => {
        if (!c.signal.aborted) setError(operationError(e));
      });
    return () => c.abort();
  }, [base, selected]);
  const mutate = async (path: string, method: string, body?: unknown) => {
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
      setNotice('Đã cập nhật thành viên tổ chức.');
      setSelected(null);
      setAssigned([]);
      setChange(null);
      setUserId('');
      await load();
    } catch (e) {
      setError(operationError(e));
    } finally {
      lock.current = false;
      setBusy(false);
    }
  };
  const add = (event: FormEvent) => {
    event.preventDefault();
    if (userId) void mutate('members', 'POST', { userId, status: 'active' });
  };
  return (
    <EventWorkspace eventId={eventId} title="Thành viên tổ chức" activeTab="team">
      <section className="space-y-5 text-ink">
        <header className="flex flex-wrap items-start justify-between gap-3">
          <div>
            <h1 className="text-2xl font-bold">Đội ngũ tổ chức</h1>
            <p className="mt-2 text-sm text-muted">
              Thành viên và vai trò áp dụng cho toàn tổ chức. Phân công quét vé theo suất/cổng nằm
              trong mục Check-in.
            </p>
          </div>
          <button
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
        <form onSubmit={add} className="flex flex-wrap gap-3">
          <label className="grid min-w-0 flex-1 gap-1 text-sm">
            Thêm thành viên
            <select
              className={field}
              required
              value={userId}
              disabled={busy || loading}
              onChange={(e) => setUserId(e.target.value)}
            >
              <option value="">Chọn người dùng</option>
              {candidates
                .filter((u) => !members.some((m) => m.userId === u.id))
                .map((u) => (
                  <option key={u.id} value={u.id}>
                    {u.displayName || u.email}
                  </option>
                ))}
            </select>
          </label>
          <button className={button + ' self-end'} disabled={!userId || busy || loading}>
            Thêm vào tổ chức
          </button>
        </form>
        {change && (
          <form
            className="space-y-3 rounded-xl border border-border bg-surface p-4"
            onSubmit={(e) => {
              e.preventDefault();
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
          <p>Chưa có thành viên.</p>
        ) : (
          members.map((m) => (
            <article
              key={m.userId}
              className="space-y-3 rounded-xl border border-border bg-surface p-4"
            >
              <h2 className="font-semibold">{m.displayName ?? m.email ?? m.userId}</h2>
              <p className="text-sm text-muted">
                {m.email} ·{' '}
                {m.status === 'active'
                  ? 'Hoạt động'
                  : m.status === 'suspended'
                    ? 'Tạm ngừng'
                    : 'Đã rời tổ chức'}
              </p>
              <div className="flex flex-wrap gap-3">
                <button className={button} disabled={busy} onClick={() => setSelected(m)}>
                  Quản lý vai trò
                </button>
                {(['active', 'suspended', 'left'] as const)
                  .filter((s) => s !== m.status)
                  .map((status) => (
                    <button
                      className={button}
                      key={status}
                      disabled={busy}
                      onClick={() => setChange({ member: m, status })}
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
          ))
        )}
        {selected && (
          <section className="space-y-3 rounded-xl border border-border bg-surface p-4">
            <h2 className="font-bold">
              Vai trò của {selected.displayName ?? selected.email ?? selected.userId}
            </h2>
            {assigned.map((r) => (
              <div key={r.roleId} className="flex flex-wrap items-center justify-between gap-3">
                <span>{r.roleName}</span>
                <button
                  className={button}
                  disabled={busy}
                  onClick={async () => {
                    if (await confirm({
                      title: 'Gỡ vai trò thành viên?',
                      description: `Gỡ vai trò “${r.roleName}” của thành viên này?`,
                      confirmLabel: 'Gỡ vai trò',
                      tone: 'danger',
                    })) await mutate(`members/${selected.userId}/roles/${r.roleId}`, 'DELETE');
                  }}
                >
                  Gỡ vai trò
                </button>
              </div>
            ))}
            <form
              className="flex flex-wrap gap-3"
              onSubmit={(e) => {
                e.preventDefault();
                if (roleId) void mutate(`members/${selected.userId}/roles`, 'POST', { roleId });
              }}
            >
              <label className="grid flex-1 gap-1 text-sm">
                Vai trò mới
                <select
                  className={field}
                  required
                  value={roleId}
                  disabled={busy || selected.status !== 'active'}
                  onChange={(e) => setRoleId(e.target.value)}
                >
                  <option value="">Chọn vai trò</option>
                  {roles
                    .filter((r) => !assigned.some((a) => a.roleId === r.id))
                    .map((r) => (
                      <option value={r.id} key={r.id}>
                        {r.name}
                      </option>
                    ))}
                </select>
              </label>
              <button
                className={button + ' self-end'}
                disabled={busy || !roleId || selected.status !== 'active'}
              >
                Gán vai trò
              </button>
            </form>
          </section>
        )}
      </section>
    </EventWorkspace>
  );
}
