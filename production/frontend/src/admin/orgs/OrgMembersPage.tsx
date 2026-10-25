import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { DataTable, type DataTableColumn } from '../../components/dataDisplay/DataTable';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';

type Org = { id: string; displayName: string; status: string };
type User = { id: string; email?: string | null; displayName?: string | null; status: string };
type Member = { userId: string; status: string; rowVersion: number };

export function OrgMembersPage() {
  const confirm = useConfirm();
  const { hasPermission } = useAuth();
  const canManage = hasPermission('identity.organizations.manage.global');
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [orgId, setOrgId] = useState('');
  const [users, setUsers] = useState<User[]>([]);
  const [members, setMembers] = useState<Member[]>([]);
  const [userId, setUserId] = useState('');
  const [loadingOrgs, setLoadingOrgs] = useState(true);
  const [loadingUsers, setLoadingUsers] = useState(true);
  const [loadingMembers, setLoadingMembers] = useState(false);
  const [membersLoaded, setMembersLoaded] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    apiFetch<Org[]>('/api/v1/identity/organizations', { signal: controller.signal })
      .then((items) => {
        const activeOrgs = items.filter((org) => org.status === 'active');
        setOrgs(activeOrgs);
        setOrgId(activeOrgs[0]?.id ?? '');
      })
      .catch((cause) => {
        if (!controller.signal.aborted)
          setError(cause instanceof Error ? cause.message : 'Không tải được tổ chức.');
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoadingOrgs(false);
      });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    apiFetch<User[]>('/api/v1/identity/users', { signal: controller.signal })
      .then(setUsers)
      .catch((cause) => {
        if (!controller.signal.aborted)
          setError(cause instanceof Error ? cause.message : 'Không tải được danh sách người dùng.');
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoadingUsers(false);
      });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    setMembers([]);
    setMembersLoaded(false);
    setUserId('');
    setNotice('');
    if (!orgId) {
      setLoadingMembers(false);
      return;
    }

    const controller = new AbortController();
    setLoadingMembers(true);
    apiFetch<Member[]>(`/api/v1/orgs/${orgId}/members`, {
      signal: controller.signal,
    })
      .then((items) => {
        setMembers(items);
        setMembersLoaded(true);
      })
      .catch((cause) => {
        if (!controller.signal.aborted)
          setError(cause instanceof Error ? cause.message : 'Không tải được thành viên tổ chức.');
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoadingMembers(false);
      });
    return () => controller.abort();
  }, [orgId]);

  const memberByUserId = useMemo(
    () => new Map(members.map((member) => [member.userId, member] as const)),
    [members]
  );
  const availableUsers = users.filter((user) => {
    const status = memberByUserId.get(user.id)?.status;
    return status === undefined || status === 'left';
  });

  const addMember = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!orgId || !userId) return;
    setSaving(true);
    setError('');
    setNotice('');
    try {
      const added = await apiFetch<Member>(`/api/v1/orgs/${orgId}/members`, {
        method: 'POST',
        body: JSON.stringify({ userId, status: 'active' }),
      });
      setNotice('Đã thêm người dùng vào tổ chức.');
      setMembers((current) => [
        ...current.filter((member) => member.userId !== added.userId),
        added,
      ]);
      setUserId('');
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Không thêm được người dùng vào tổ chức.');
    } finally {
      setSaving(false);
    }
  };

  const removeMember = async (user: User, member: Member) => {
    if (!canManage || !orgId || member.status === 'left') return;
    const name = user.displayName || user.email || user.id;
    if (
      !(await confirm({
        title: 'Gỡ người dùng khỏi tổ chức?',
        description: `${name} sẽ không còn quyền truy cập với tư cách thành viên của tổ chức này.`,
        confirmLabel: 'Gỡ khỏi tổ chức',
        tone: 'danger',
      }))
    )
      return;

    setSaving(true);
    setError('');
    setNotice('');
    try {
      await apiFetch<void>(
        `/api/v1/orgs/${orgId}/members/${user.id}?rowVersion=${member.rowVersion}`,
        { method: 'DELETE' }
      );
      setMembers((current) =>
        current.map((item) =>
          item.userId === user.id
            ? { ...item, status: 'left', rowVersion: item.rowVersion + 1 }
            : item
        )
      );
      setNotice(`Đã gỡ ${name} khỏi tổ chức.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Không gỡ được người dùng khỏi tổ chức.');
    } finally {
      setSaving(false);
    }
  };

  const columns: DataTableColumn<User>[] = [
    {
      key: 'user',
      header: 'Người dùng',
      render: (user) => (
        <div>
          <strong>{user.displayName || user.email || user.id}</strong>
          {user.email && user.displayName && <div className="t-hint">{user.email}</div>}
        </div>
      ),
    },
    {
      key: 'account-status',
      header: 'Tài khoản',
      render: (user) => accountStatusLabel(user.status),
    },
    {
      key: 'membership-status',
      header: 'Trong tổ chức đang chọn',
      render: (user) => membershipStatusLabel(memberByUserId.get(user.id)?.status),
    },
    ...(canManage
      ? [
          {
            key: 'actions',
            header: 'Thao tác',
            render: (user: User) => {
              const member = memberByUserId.get(user.id);
              return member && member.status !== 'left' ? (
                <button
                  className="btn btn-ghost btn-sm"
                  type="button"
                  disabled={saving}
                  onClick={() => void removeMember(user, member)}
                >
                  Gỡ khỏi tổ chức
                </button>
              ) : (
                '—'
              );
            },
          },
        ]
      : []),
  ];

  return (
    <section className="t-stack" aria-labelledby="org-members-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="org-members-title">
            Người dùng trong tổ chức
          </h2>
          <p className="page-subtitle">
            Quản trị viên xem toàn bộ tài khoản và thêm user vào ban tổ chức. Ban tổ chức chỉ xem
            thành viên thuộc tổ chức của mình và quản lý quyền trong phạm vi đó.
          </p>
        </div>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}
      {notice && <p role="status">{notice}</p>}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Thêm thành viên</div>
            <div className="t-panel-x">
              Danh sách chọn hiển thị mọi user; thành viên hiện tại được đánh dấu để tránh thêm
              trùng.
            </div>
          </div>
        </div>
        <div className="t-panel-bd">
          <form className="filter-row" onSubmit={addMember}>
            <div className="form-group">
              <label className="form-label" htmlFor="organization">
                Ban tổ chức
              </label>
              <select
                id="organization"
                className="form-select"
                value={orgId}
                onChange={(event) => {
                  setOrgId(event.target.value);
                  setMembers([]);
                  setMembersLoaded(false);
                  setUserId('');
                  setError('');
                }}
                disabled={loadingOrgs || saving}
              >
                <option value="">Chọn ban tổ chức...</option>
                {orgs.map((org) => (
                  <option key={org.id} value={org.id}>
                    {org.displayName}
                  </option>
                ))}
              </select>
            </div>
            <div className="form-group">
              <label className="form-label" htmlFor="new-member">
                Người dùng
              </label>
              <select
                id="new-member"
                className="form-select"
                value={userId}
                onChange={(event) => setUserId(event.target.value)}
                disabled={!orgId || loadingUsers || loadingMembers || !membersLoaded || saving}
                required
              >
                <option value="">
                  {loadingUsers || loadingMembers ? 'Đang tải người dùng...' : 'Chọn người dùng...'}
                </option>
                {users.map((user) => {
                  const membershipStatus = memberByUserId.get(user.id)?.status;
                  const isAlreadyMember =
                    membershipStatus === 'active' || membershipStatus === 'suspended';
                  const suffix =
                    membershipStatus === 'left'
                      ? ' — đã rời, có thể thêm lại'
                      : isAlreadyMember
                        ? ` — ${membershipStatus === 'active' ? 'đang là thành viên' : 'đang tạm đình chỉ'}`
                        : '';
                  return (
                    <option key={user.id} value={user.id} disabled={isAlreadyMember}>
                      {user.displayName || user.email || user.id}
                      {suffix}
                    </option>
                  );
                })}
              </select>
            </div>
            <button
              className="btn btn-accent self-end"
              disabled={
                !orgId || !userId || loadingUsers || loadingMembers || !membersLoaded || saving
              }
            >
              {saving ? 'Đang thêm...' : 'Thêm vào tổ chức'}
            </button>
          </form>
          {!loadingUsers &&
            !loadingMembers &&
            membersLoaded &&
            orgId &&
            availableUsers.length === 0 && (
              <p className="t-hint">Tất cả user đã là thành viên của tổ chức đang chọn.</p>
            )}
          {!loadingOrgs && !error && orgs.length === 0 && (
            <p className="t-hint">Chưa có ban tổ chức đang hoạt động.</p>
          )}
        </div>
      </div>

      <DataTable
        title={`Danh sách tất cả user (${users.length})`}
        subtitle="Trạng thái thành viên được hiển thị theo ban tổ chức đang chọn."
        columns={columns}
        rows={users}
        rowKey={(user) => user.id}
        loading={loadingUsers || loadingMembers || (!!orgId && !membersLoaded)}
        loadingText="Đang tải người dùng..."
        emptyMessage="Chưa có tài khoản người dùng trong hệ thống."
      />
    </section>
  );
}

function accountStatusLabel(status: string) {
  switch (status) {
    case 'active':
      return 'Đang hoạt động';
    case 'locked':
      return 'Đang khóa';
    case 'banned':
      return 'Bị cấm';
    case 'disabled':
      return 'Đã vô hiệu hóa';
    default:
      return status;
  }
}

function membershipStatusLabel(status?: string) {
  switch (status) {
    case 'active':
      return 'Đang hoạt động';
    case 'suspended':
      return 'Tạm đình chỉ';
    case 'left':
      return 'Đã rời';
    default:
      return 'Chưa thuộc tổ chức';
  }
}
