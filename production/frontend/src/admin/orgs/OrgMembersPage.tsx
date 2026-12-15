import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  Check,
  KeyRound,
  Loader2,
  Plus,
  RefreshCw,
  ShieldCheck,
  Trash2,
  Users,
  X,
} from 'lucide-react';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { AppLink } from '../../components/common/AppLink';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { operationError } from '../../shared/operationErrors';
import {
  getCurrentOrganizationId,
  setCurrentOrganizationId,
} from '../../shared/organizationContext';
import { DataState, PageHeader } from '../ui';
import { AdminButton, AdminSelect } from '../ui/arc';
import '../workspace-identity.css';
import './member-access.css';

type Org = { id: string; displayName: string; status: string };
type Member = {
  id: string;
  orgId: string;
  userId: string;
  email?: string | null;
  displayName?: string | null;
  status: 'active' | 'suspended' | 'left';
  rowVersion: number;
};
type Candidate = { id: string; email?: string | null; displayName?: string | null; status: string };
type Role = { id: string; name: string; scope: string };
type Permission = { id: string; key: string; description?: string; scope: string };
type RoleAssignment = { roleId: string; roleName: string; orgId?: string | null };
type PermissionAssignment = {
  permissionId: string;
  permissionKey: string;
  effect: 'allow' | 'deny';
};

const roleLabels: Record<string, string> = {
  org_owner: 'Chủ sở hữu',
  org_admin: 'Quản trị tổ chức',
  organizer: 'Nhà tổ chức',
  org_staff: 'Nhân viên',
  customer: 'Khách hàng',
};
const roleLabel = (name: string) => roleLabels[name] ?? name;

/** id của panel phân quyền; nút "Vai trò và quyền" trỏ vào đây bằng aria-controls. */
const MEMBER_EDITOR_ID = 'member-access-panel';

/** Người dùng yêu cầu giảm chuyển động thì cuộn tức thì, không cuộn mượt. */
function prefersReducedMotion(): boolean {
  return (
    typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches
  );
}

export function OrgMembersPage() {
  const confirm = useConfirm();
  const { hasPermission, session, reloadSession } = useAuth();
  const canReadGlobal =
    hasPermission('identity.organizations.read.global') ||
    hasPermission('identity.organizations.manage.global');
  const canManageGlobally = hasPermission('identity.organizations.manage.global');
  const canManageOrg = hasPermission('identity.roles.manage.org');
  const [searchParams, setSearchParams] = useSearchParams();
  const requestedOrgId = searchParams.get('orgId') ?? '';
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [loadingOrgs, setLoadingOrgs] = useState(true);
  const [orgError, setOrgError] = useState('');
  const orgId = orgs.some((org) => org.id === requestedOrgId) ? requestedOrgId : '';
  const orgIdRef = useRef(orgId);
  orgIdRef.current = orgId;

  const [members, setMembers] = useState<Member[]>([]);
  const [membersOrgId, setMembersOrgId] = useState('');
  const [loadingMembers, setLoadingMembers] = useState(false);
  const [memberError, setMemberError] = useState('');
  const [roles, setRoles] = useState<Role[]>([]);
  const [permissions, setPermissions] = useState<Permission[]>([]);
  const [catalogError, setCatalogError] = useState('');
  const [selected, setSelected] = useState<Member | null>(null);
  const [assignedRoles, setAssignedRoles] = useState<RoleAssignment[]>([]);
  const [assignedPermissions, setAssignedPermissions] = useState<PermissionAssignment[]>([]);
  const [loadingAssignments, setLoadingAssignments] = useState(false);
  const [assignmentError, setAssignmentError] = useState('');
  const [addOpen, setAddOpen] = useState(false);
  const [candidates, setCandidates] = useState<Candidate[]>([]);
  const [loadingCandidates, setLoadingCandidates] = useState(false);
  const [candidateError, setCandidateError] = useState('');
  const [candidateId, setCandidateId] = useState('');
  const [roleId, setRoleId] = useState('');
  const [permissionId, setPermissionId] = useState('');
  const [effect, setEffect] = useState<'allow' | 'deny'>('allow');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const editorRef = useRef<HTMLElement>(null);
  const editorTriggerRef = useRef<HTMLButtonElement | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setLoadingOrgs(true);
    setOrgError('');
    apiFetch<Org[]>('/api/v1/identity/organizations', { signal: controller.signal })
      .then((items) => setOrgs(items.filter((org) => org.status === 'active')))
      .catch((cause) => {
        if (!controller.signal.aborted) setOrgError(operationError(cause));
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoadingOrgs(false);
      });
    return () => controller.abort();
  }, [canReadGlobal]);

  useEffect(() => {
    if (loadingOrgs || orgError) return;
    const currentOrgId = getCurrentOrganizationId();
    const nextOrgId = orgs.some((org) => org.id === requestedOrgId)
      ? requestedOrgId
      : orgs.some((org) => org.id === currentOrgId)
        ? currentOrgId!
        : orgs.length === 1
          ? orgs[0].id
          : '';
    if (nextOrgId !== requestedOrgId) {
      const next = new URLSearchParams(searchParams);
      if (nextOrgId) next.set('orgId', nextOrgId);
      else next.delete('orgId');
      setSearchParams(next, { replace: true });
    }
    if (nextOrgId !== currentOrgId) setCurrentOrganizationId(nextOrgId || null);
  }, [loadingOrgs, orgError, orgs, requestedOrgId, searchParams, setSearchParams]);

  const loadMembers = useCallback(
    async (signal?: AbortSignal) => {
      if (!orgId) {
        setMembers([]);
        setMembersOrgId('');
        setMemberError('');
        setLoadingMembers(false);
        return;
      }
      const targetOrgId = orgId;
      // Giữ danh sách cũ trong lúc tải tổ chức mới: xoá trắng làm hàng biến mất
      // rồi hiện lại. `membersOrgId` cho biết danh sách đang giữ thuộc tổ chức nào.
      setLoadingMembers(true);
      setMemberError('');
      try {
        const result = await apiFetch<Member[]>(
          `/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members`,
          { signal }
        );
        if (!signal?.aborted && orgIdRef.current === targetOrgId) {
          setMembers(result);
          setMembersOrgId(targetOrgId);
        }
      } catch (cause) {
        if (!signal?.aborted && orgIdRef.current === targetOrgId)
          setMemberError(operationError(cause));
      } finally {
        if (!signal?.aborted && orgIdRef.current === targetOrgId) setLoadingMembers(false);
      }
    },
    [orgId]
  );

  useEffect(() => {
    setSelected(null);
    setAssignedRoles([]);
    setAssignedPermissions([]);
    setRoles([]);
    setPermissions([]);
    setAddOpen(false);
    setCandidates([]);
    setCandidateId('');
    setNotice('');
    setError('');
    const controller = new AbortController();
    void loadMembers(controller.signal);
    return () => controller.abort();
  }, [loadMembers]);

  // Panel phân quyền nằm ở cuối trang: mở là cuộn tới, không bắt người dùng tự tìm.
  useEffect(() => {
    if (!selected) return;
    editorRef.current?.scrollIntoView?.({
      behavior: prefersReducedMotion() ? 'auto' : 'smooth',
      block: 'start',
    });
  }, [selected]);

  /** Nút "Làm mới" ở header dùng lại đúng hàm tải của danh sách thành viên. */
  const refresh = async () => {
    setNotice('');
    setError('');
    await loadMembers();
  };

  useEffect(() => {
    if (!orgId || !canManageOrg) {
      setRoles([]);
      setPermissions([]);
      setCatalogError('');
      return;
    }
    const controller = new AbortController();
    const targetOrgId = orgId;
    setCatalogError('');
    Promise.all([
      apiFetch<Role[]>(`/api/v1/orgs/${encodeURIComponent(targetOrgId)}/roles`, {
        signal: controller.signal,
      }),
      apiFetch<Permission[]>(`/api/v1/orgs/${encodeURIComponent(targetOrgId)}/permissions`, {
        signal: controller.signal,
      }),
    ])
      .then(([nextRoles, nextPermissions]) => {
        if (!controller.signal.aborted && orgIdRef.current === targetOrgId) {
          setRoles(nextRoles);
          setPermissions(nextPermissions);
        }
      })
      .catch((cause) => {
        if (!controller.signal.aborted && orgIdRef.current === targetOrgId)
          setCatalogError(operationError(cause));
      });
    return () => controller.abort();
  }, [canManageOrg, orgId]);

  useEffect(() => {
    if (!orgId || !addOpen || !canManageGlobally) {
      setCandidates([]);
      setCandidateId('');
      return;
    }
    const controller = new AbortController();
    const targetOrgId = orgId;
    setLoadingCandidates(true);
    setCandidateError('');
    apiFetch<Candidate[]>(`/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members/candidates`, {
      signal: controller.signal,
    })
      .then((items) => {
        if (!controller.signal.aborted && orgIdRef.current === targetOrgId) setCandidates(items);
      })
      .catch((cause) => {
        if (!controller.signal.aborted && orgIdRef.current === targetOrgId)
          setCandidateError(operationError(cause));
      })
      .finally(() => {
        if (!controller.signal.aborted && orgIdRef.current === targetOrgId)
          setLoadingCandidates(false);
      });
    return () => controller.abort();
  }, [addOpen, canManageGlobally, orgId]);

  const loadAssignments = useCallback(
    async (member: Member, signal?: AbortSignal) => {
      if (!orgId || !canManageOrg) return;
      const targetOrgId = orgId;
      setLoadingAssignments(true);
      setAssignmentError('');
      setAssignedRoles([]);
      setAssignedPermissions([]);
      try {
        const base = `/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members/${encodeURIComponent(member.userId)}`;
        const [nextRoles, nextPermissions] = await Promise.all([
          apiFetch<RoleAssignment[]>(`${base}/roles`, { signal }),
          apiFetch<PermissionAssignment[]>(`${base}/permissions`, { signal }),
        ]);
        if (!signal?.aborted && orgIdRef.current === targetOrgId) {
          setAssignedRoles(nextRoles);
          setAssignedPermissions(nextPermissions);
        }
      } catch (cause) {
        if (!signal?.aborted && orgIdRef.current === targetOrgId)
          setAssignmentError(operationError(cause));
      } finally {
        if (!signal?.aborted && orgIdRef.current === targetOrgId) setLoadingAssignments(false);
      }
    },
    [canManageOrg, orgId]
  );

  useEffect(() => {
    if (!selected || !canManageOrg || selected.status === 'left') {
      setAssignedRoles([]);
      setAssignedPermissions([]);
      setLoadingAssignments(false);
      return;
    }
    const controller = new AbortController();
    void loadAssignments(selected, controller.signal);
    return () => controller.abort();
  }, [canManageOrg, loadAssignments, selected]);

  useEffect(() => {
    setRoleId('');
    setPermissionId('');
    setEffect('allow');
  }, [selected?.userId, orgId]);

  // Chỉ coi là thành viên của tổ chức đang chọn: danh sách cũ vẫn hiện trong
  // lúc tải nhưng không được dùng cho kiểm tra "thêm lại" của tổ chức mới.
  const memberByUserId = useMemo(
    () =>
      new Map(
        (membersOrgId === orgId ? members : []).map((member) => [member.userId, member] as const)
      ),
    [members, membersOrgId, orgId]
  );
  const updateUrlOrganization = (nextOrgId: string) => {
    const next = new URLSearchParams(searchParams);
    if (nextOrgId) next.set('orgId', nextOrgId);
    else next.delete('orgId');
    setSearchParams(next);
    setCurrentOrganizationId(nextOrgId || null);
  };

  const mutateMember = async (member: Member, status: 'active' | 'suspended' | 'left') => {
    const targetOrgId = orgId;
    if (!targetOrgId) return;
    if (
      status === 'left' &&
      !(await confirm({
        title: 'Gỡ người dùng khỏi tổ chức?',
        description: `${member.displayName || member.email || member.userId} sẽ mất vai trò và quyền riêng trong tổ chức này. Điều này có thể ảnh hưởng các sự kiện khác của tổ chức.`,
        confirmLabel: 'Gỡ khỏi tổ chức',
        tone: 'danger',
      }))
    )
      return;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      const memberPath = `/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members/${encodeURIComponent(member.userId)}`;
      if (status === 'left')
        await apiFetch(`${memberPath}?rowVersion=${member.rowVersion}`, { method: 'DELETE' });
      else
        await apiFetch(memberPath, {
          method: 'PATCH',
          body: JSON.stringify({ status, expectedRowVersion: member.rowVersion }),
        });
      if (orgIdRef.current !== targetOrgId) return;
      setNotice(
        status === 'left' ? 'Đã gỡ thành viên khỏi tổ chức.' : 'Đã cập nhật trạng thái thành viên.'
      );
      setSelected(null);
      await loadMembers();
      if (member.userId === session?.subject) await reloadSession();
    } catch (cause) {
      if (orgIdRef.current === targetOrgId) setError(operationError(cause));
    } finally {
      setBusy(false);
    }
  };

  const addMember = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const targetOrgId = orgId;
    if (!targetOrgId || !candidateId || !canManageGlobally) return;
    const previous = memberByUserId.get(candidateId);
    if (
      previous?.status === 'left' &&
      !(await confirm({
        title: 'Thêm lại thành viên?',
        description:
          'Các vai trò và quyền riêng trước đây đã bị thu hồi. Người này sẽ được thêm lại mà không khôi phục các quyền đó.',
        confirmLabel: 'Thêm lại',
        tone: 'default',
      }))
    )
      return;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await apiFetch<Member>(`/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members`, {
        method: 'POST',
        body: JSON.stringify({ userId: candidateId, status: 'active' }),
      });
      if (orgIdRef.current !== targetOrgId) return;
      setCandidateId('');
      setAddOpen(false);
      setNotice(
        previous?.status === 'left'
          ? 'Đã thêm lại thành viên. Hãy gán lại các quyền cần thiết.'
          : 'Đã thêm thành viên vào tổ chức.'
      );
      await loadMembers();
      if (candidateId === session?.subject) await reloadSession();
    } catch (cause) {
      if (orgIdRef.current === targetOrgId) setError(operationError(cause));
    } finally {
      setBusy(false);
    }
  };

  const mutateAssignment = async (
    path: string,
    method: 'POST' | 'DELETE',
    body: unknown,
    keepSelection = true
  ) => {
    if (!orgId || !selected || !canManageOrg || selected.status !== 'active') return;
    const targetOrgId = orgId;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await apiFetch(
        `/api/v1/orgs/${encodeURIComponent(targetOrgId)}/members/${encodeURIComponent(selected.userId)}/${path}`,
        {
          method,
          body: method === 'POST' ? JSON.stringify(body) : undefined,
        }
      );
      if (orgIdRef.current !== targetOrgId) return;
      setNotice('Đã lưu thay đổi quyền tổ chức.');
      if (selected.userId === session?.subject) await reloadSession();
      if (keepSelection) await loadAssignments(selected);
    } catch (cause) {
      if (orgIdRef.current === targetOrgId) setError(operationError(cause));
    } finally {
      setBusy(false);
    }
  };

  const handleRoleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!roleId) return;
    const nextRoleId = roleId;
    setRoleId('');
    void mutateAssignment('roles', 'POST', { roleId: nextRoleId });
  };

  const handlePermissionSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!permissionId) return;
    const nextPermissionId = permissionId;
    setPermissionId('');
    void mutateAssignment('permissions', 'POST', { permissionId: nextPermissionId, effect });
  };

  const availableRoles = roles.filter(
    (role) => !assignedRoles.some((assigned) => assigned.roleId === role.id)
  );
  const availablePermissions = permissions.filter(
    (permission) => !assignedPermissions.some((assigned) => assigned.permissionId === permission.id)
  );
  const selectedOrg = orgs.find((org) => org.id === orgId);
  const membersReady = membersOrgId === orgId;
  // Hàng của tổ chức trước vẫn nằm đó trong lúc tải tổ chức mới (không nhảy
  // layout); DataState chỉ hiện khi chưa có gì để hiện.
  const visibleMembers = members;
  const rowsStale = !membersReady;
  const loading = loadingOrgs || loadingMembers || (!!orgId && !membersReady && !memberError);
  // Ba banner lỗi rời (tổ chức / thành viên / thao tác) gộp về một chỗ.
  const bannerError = orgError || memberError || error;
  // Số thành viên chỉ nêu khi danh sách đã thuộc về tổ chức đang chọn.
  const memberCountLabel =
    !loading && membersReady && orgId
      ? ` ${visibleMembers.length.toLocaleString('vi-VN')} thành viên.`
      : '';

  return (
    <section className="t-stack ws-identity ws-members">
      <PageHeader
        eyebrow="Hệ thống"
        title="Thành viên tổ chức"
        description={
          <>
            Thành viên và phân quyền áp dụng trên toàn tổ chức, có thể ảnh hưởng các sự kiện khác
            thuộc tổ chức này.
            {selectedOrg ? ` Đang xem ${selectedOrg.displayName}.${memberCountLabel}` : ''}
          </>
        }
        actions={
          <>
            <AdminButton
              variant="secondary"
              type="button"
              onClick={() => void refresh()}
              loading={loading}
              disabled={busy}
            >
              <RefreshCw
                className={loading ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'}
                aria-hidden="true"
              />
              Làm mới
            </AdminButton>
            <AppLink className="member-orgs-link" to="/admin/organizations">
              Danh sách tổ chức
            </AppLink>
          </>
        }
      />

      {bannerError && (
        <div className="ui-error-banner" role="alert">
          {bannerError}
        </div>
      )}
      {notice && (
        <p className="ui-success-banner" role="status">
          {notice}
        </p>
      )}

      <div className="t-panel">
        <div className="t-panel-bd">
          <AdminSelect
            id="organization"
            label="Tổ chức đang thao tác"
            value={orgId || '__none'}
            onValueChange={(value) =>
              updateUrlOrganization(value === '__none' ? '' : value)
            }
            disabled={loadingOrgs || orgs.length === 0 || busy}
            options={[
              { value: '__none', label: 'Chọn tổ chức...' },
              ...orgs.map((org) => ({ value: org.id, label: org.displayName })),
            ]}
          />
          {loadingOrgs && <p role="status">Đang tải tổ chức…</p>}
          {!loadingOrgs && !orgError && orgs.length === 0 && (
            <p className="t-hint">Bạn chưa có quyền truy cập tổ chức nào đang hoạt động.</p>
          )}
          {!loadingOrgs && orgs.length > 1 && !orgId && (
            <p className="t-hint">Chọn một tổ chức để xem thành viên.</p>
          )}
        </div>
      </div>

      {orgId && canManageGlobally && (
        <div className="t-panel">
          <div className="t-panel-hd">
            <div>
              <div className="t-panel-t">Thêm hoặc thêm lại thành viên</div>
              <div className="t-panel-x">Danh sách ứng viên chỉ tải khi mở chức năng này.</div>
            </div>
            <AdminButton
              variant="secondary"
              type="button"
              onClick={() => setAddOpen((open) => !open)}
              aria-expanded={addOpen}
            >
              {addOpen ? 'Đóng' : 'Thêm thành viên'}
            </AdminButton>
          </div>
          {addOpen && (
            <div className="t-panel-bd">
              {candidateError && (
                <p className="ui-error-banner" role="alert">
                  {candidateError}
                </p>
              )}
              <form className="filter-row" onSubmit={addMember}>
                <AdminSelect
                  id="new-member"
                  label="Người dùng"
                  value={candidateId || '__none'}
                  onValueChange={(value) =>
                    setCandidateId(value === '__none' ? '' : value)
                  }
                  disabled={loadingCandidates || busy}
                  options={[
                    {
                      value: '__none',
                      label: loadingCandidates ? 'Đang tải ứng viên…' : 'Chọn người dùng…',
                    },
                    ...candidates.map((candidate) => ({
                      value: candidate.id,
                      label: `${candidate.displayName || candidate.email || candidate.id}${
                        candidate.status !== 'active'
                          ? ` — tài khoản ${accountStatusLabel(candidate.status).toLowerCase()}`
                          : ''
                      }`,
                    })),
                  ]}
                />
                <AdminButton
                  variant="primary"
                  type="submit"
                  className="self-end"
                  loading={busy}
                  disabled={!candidateId || loadingCandidates}
                >
                  {busy ? 'Đang lưu…' : 'Thêm vào tổ chức'}
                </AdminButton>
              </form>
              {!loadingCandidates && candidates.length === 0 && (
                <p className="t-hint">Không có ứng viên để thêm vào tổ chức này.</p>
              )}
            </div>
          )}
        </div>
      )}

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">
              Thành viên{selectedOrg ? ` · ${selectedOrg.displayName}` : ''}
            </div>
            <div className="t-panel-x">
              Tài khoản và trạng thái membership là hai trạng thái riêng.
            </div>
          </div>
        </div>
        <div className="t-panel-bd" aria-busy={loading || undefined}>
          {/* Chỉ hiện trạng thái tải khi chưa có hàng nào để giữ chỗ. */}
          {loading && visibleMembers.length === 0 && (
            <DataState
              tone="loading"
              title="Đang tải thành viên…"
              icon={<Loader2 className="t-ic t-ic-s t-spin" aria-hidden="true" />}
            />
          )}
          {!loading && !orgId && orgs.length > 0 && (
            <p className="t-hint">Chọn tổ chức để xem thành viên.</p>
          )}
          {!loading && membersReady && orgId && !memberError && visibleMembers.length === 0 && (
            <DataState
              tone="empty"
              title="Chưa có thành viên"
              description="Tổ chức này chưa có thành viên đang hoạt động."
              icon={<Users className="t-ic" aria-hidden="true" />}
            />
          )}
          {loading && rowsStale && visibleMembers.length > 0 && (
            <p className="t-hint">Đang tải thành viên của tổ chức vừa chọn…</p>
          )}
          {visibleMembers.length > 0 && (
            <div className="t-stack">
              {visibleMembers.map((member) => {
                const isSelf = member.userId === session?.subject;
                return (
                  <article className="t-panel" key={member.userId}>
                    <div className="t-panel-bd">
                      <div className="t-member-row">
                        <div>
                          <strong>{member.displayName || member.email || member.userId}</strong>
                          {member.email && member.displayName && (
                            <div className="t-hint">{member.email}</div>
                          )}
                        </div>
                        <div className="t-bd t-bd-plain">
                          {membershipStatusLabel(member.status)}
                        </div>
                        {/* Hàng của tổ chức trước chỉ để giữ chỗ: không thao tác trên đó. */}
                        {member.status !== 'left' && canManageOrg && !isSelf && (
                          <AdminButton
                            variant="secondary"
                            size="sm"
                            type="button"
                            disabled={busy || rowsStale}
                            onClick={() =>
                              void mutateMember(
                                member,
                                member.status === 'active' ? 'suspended' : 'active'
                              )
                            }
                          >
                            {member.status === 'active' ? 'Tạm đình chỉ' : 'Kích hoạt lại'}
                          </AdminButton>
                        )}
                        {member.status !== 'left' && canManageGlobally && !isSelf && (
                          <AdminButton
                            variant="danger"
                            size="sm"
                            type="button"
                            disabled={busy || rowsStale}
                            onClick={() => void mutateMember(member, 'left')}
                          >
                            Gỡ khỏi tổ chức
                          </AdminButton>
                        )}
                        {canManageOrg && member.status === 'active' && (
                          <AdminButton
                            variant="secondary"
                            size="sm"
                            type="button"
                            disabled={rowsStale}
                            aria-expanded={selected?.userId === member.userId}
                            aria-controls={
                              selected?.userId === member.userId ? MEMBER_EDITOR_ID : undefined
                            }
                            onClick={(event) => {
                              editorTriggerRef.current = event.currentTarget;
                              setSelected((current) =>
                                current?.userId === member.userId ? null : member
                              );
                            }}
                          >
                            {selected?.userId === member.userId
                              ? 'Đóng phân quyền'
                              : 'Vai trò và quyền'}
                          </AdminButton>
                        )}
                      </div>
                      {isSelf && (
                        <p className="t-hint">
                          Bạn không thể tự tạm đình chỉ hoặc rời khỏi tổ chức tại đây.
                        </p>
                      )}
                    </div>
                  </article>
                );
              })}
            </div>
          )}
        </div>
      </div>

      {selected && canManageOrg && (
        <section
          className="t-panel member-access"
          id={MEMBER_EDITOR_ID}
          ref={editorRef}
          aria-labelledby="member-access-title"
          aria-busy={loadingAssignments || busy || undefined}
        >
          <header className="member-access-header">
            <span className="member-access-emblem">
              <ShieldCheck aria-hidden="true" />
            </span>
            <div className="member-access-heading">
              <p className="member-access-eyebrow">Phân quyền thành viên</p>
              <h3 id="member-access-title">
                Quyền truy cập · {selected.displayName || selected.email || selected.userId}
              </h3>
              <p>Vai trò và quyền riêng chỉ áp dụng trong tổ chức đang chọn.</p>
              {selectedOrg && <span className="member-access-org">{selectedOrg.displayName}</span>}
            </div>
            <AdminButton
              variant="ghost"
              type="button"
              className="member-access-close"
              aria-label="Đóng phân quyền"
              onClick={() => {
                setSelected(null);
                editorTriggerRef.current?.focus();
              }}
            >
              <X aria-hidden="true" />
            </AdminButton>
          </header>
          <div className="member-access-body">
            {(catalogError || assignmentError) && (
              <p className="ui-error-banner" role="alert">
                {catalogError || assignmentError}
              </p>
            )}
            {loadingAssignments ? (
              <p className="member-access-loading" role="status">
                <Loader2 aria-hidden="true" className="t-spin" />
                Đang tải quyền thành viên…
              </p>
            ) : assignmentError ? (
              <AdminButton
                variant="secondary"
                type="button"
                onClick={() => void loadAssignments(selected)}
              >
                Thử tải lại quyền
              </AdminButton>
            ) : (
              <div className="member-access-grid">
                <section className="member-access-card" aria-labelledby="member-roles-title">
                  <div className="member-access-card-heading">
                    <span className="member-access-icon">
                      <Users aria-hidden="true" />
                    </span>
                    <div>
                      <h4 id="member-roles-title">Vai trò</h4>
                      <p>Cấp quyền theo nhóm công việc.</p>
                    </div>
                    <span
                      className="member-access-count"
                      aria-label={`${assignedRoles.length} vai trò`}
                    >
                      {assignedRoles.length}
                    </span>
                  </div>
                  {assignedRoles.length === 0 ? (
                    <div className="member-access-empty">
                      <ShieldCheck aria-hidden="true" />
                      <p>Chưa được gán vai trò.</p>
                    </div>
                  ) : (
                    <ul className="member-access-list" aria-label="Vai trò đã gán">
                      {assignedRoles.map((role) => (
                        <li key={role.roleId}>
                          <span className="member-access-copy">
                            <strong>{roleLabel(role.roleName)}</strong>
                            <code>{role.roleName}</code>
                          </span>
                          <AdminButton
                            variant="ghost"
                            size="sm"
                            className="member-access-remove"
                            type="button"
                            disabled={busy}
                            aria-label={`Gỡ vai trò ${roleLabel(role.roleName)}`}
                            onClick={() =>
                              void mutateAssignment(
                                `roles/${encodeURIComponent(role.roleId)}`,
                                'DELETE',
                                undefined
                              )
                            }
                          >
                            <Trash2 aria-hidden="true" />
                            <span>Gỡ</span>
                          </AdminButton>
                        </li>
                      ))}
                    </ul>
                  )}
                  <form
                    className="member-access-form"
                    aria-label="Gán vai trò"
                    onSubmit={handleRoleSubmit}
                  >
                    <div className="member-access-add-row">
                      <AdminSelect
                        id="member-role"
                        label="Vai trò tổ chức"
                        value={roleId || '__none'}
                        onValueChange={(value) =>
                          setRoleId(value === '__none' ? '' : value)
                        }
                        disabled={busy || !!catalogError || availableRoles.length === 0}
                        options={[
                          {
                            value: '__none',
                            label: availableRoles.length
                              ? 'Chọn vai trò…'
                              : 'Không còn vai trò để gán',
                          },
                          ...availableRoles.map((role) => ({
                            value: role.id,
                            label:
                              roleLabel(role.name) !== role.name
                                ? `${roleLabel(role.name)} (${role.name})`
                                : role.name,
                          })),
                        ]}
                      />
                      <AdminButton
                        variant="primary"
                        type="submit"
                        className="member-access-submit"
                        disabled={!roleId || busy || !!catalogError}
                      >
                        <Plus aria-hidden="true" />
                        Gán vai trò
                      </AdminButton>
                    </div>
                  </form>
                </section>

                <section className="member-access-card" aria-labelledby="member-permissions-title">
                  <div className="member-access-card-heading">
                    <span className="member-access-icon">
                      <KeyRound aria-hidden="true" />
                    </span>
                    <div>
                      <h4 id="member-permissions-title">Quyền riêng</h4>
                      <p>Điều chỉnh quyền cho riêng thành viên này.</p>
                    </div>
                    <span
                      className="member-access-count"
                      aria-label={`${assignedPermissions.length} quyền riêng`}
                    >
                      {assignedPermissions.length}
                    </span>
                  </div>
                  {assignedPermissions.length === 0 ? (
                    <div className="member-access-empty">
                      <KeyRound aria-hidden="true" />
                      <div>
                        <p>Chưa có quyền riêng</p>
                        <span>
                          {assignedRoles.length
                            ? 'Quyền hiện tại được kế thừa từ vai trò.'
                            : 'Gán vai trò hoặc thêm quyền riêng để cấp quyền truy cập.'}
                        </span>
                      </div>
                    </div>
                  ) : (
                    <ul className="member-access-list" aria-label="Quyền riêng đã gán">
                      {assignedPermissions.map((permission) => (
                        <li key={permission.permissionId}>
                          <span className="member-access-copy">
                            <strong>
                              {permissions.find((item) => item.id === permission.permissionId)
                                ?.description || permission.permissionKey}
                            </strong>
                            <code>{permission.permissionKey}</code>
                            <span
                              className={`member-access-effect member-access-effect-${permission.effect}`}
                            >
                              {permission.effect === 'allow' ? (
                                <Check aria-hidden="true" />
                              ) : (
                                <X aria-hidden="true" />
                              )}
                              {permission.effect === 'allow' ? 'Cho phép' : 'Từ chối'}
                            </span>
                          </span>
                          <AdminButton
                            variant="ghost"
                            size="sm"
                            className="member-access-remove"
                            type="button"
                            disabled={busy}
                            aria-label={`Gỡ quyền ${permission.permissionKey}`}
                            onClick={() =>
                              void mutateAssignment(
                                `permissions/${encodeURIComponent(permission.permissionId)}`,
                                'DELETE',
                                undefined
                              )
                            }
                          >
                            <Trash2 aria-hidden="true" />
                            <span>Gỡ</span>
                          </AdminButton>
                        </li>
                      ))}
                    </ul>
                  )}
                  <form
                    className="member-access-form"
                    aria-label="Gán quyền riêng"
                    onSubmit={handlePermissionSubmit}
                  >
                    <AdminSelect
                      id="member-permission"
                      label="Quyền tổ chức"
                      value={permissionId || '__none'}
                      onValueChange={(value) =>
                        setPermissionId(value === '__none' ? '' : value)
                      }
                      disabled={busy || !!catalogError || availablePermissions.length === 0}
                      options={[
                        {
                          value: '__none',
                          label: availablePermissions.length
                            ? 'Chọn quyền…'
                            : 'Không còn quyền riêng để gán',
                        },
                        ...availablePermissions.map((permission) => ({
                          value: permission.id,
                          label: permission.description || permission.key,
                        })),
                      ]}
                    />
                    {permissionId && (
                      <p className="member-access-selected-key">
                        <code>
                          {permissions.find((permission) => permission.id === permissionId)?.key}
                        </code>
                      </p>
                    )}
                    <fieldset className="member-access-effect-picker" disabled={busy}>
                      <legend>Áp dụng</legend>
                      <div>
                        {(['allow', 'deny'] as const).map((value) => (
                          <label key={value}>
                            <input
                              type="radio"
                              name="permission-effect"
                              value={value}
                              checked={effect === value}
                              onChange={() => setEffect(value)}
                            />
                            <span>{value === 'allow' ? 'Cho phép' : 'Từ chối'}</span>
                          </label>
                        ))}
                      </div>
                    </fieldset>
                    <div className="member-access-form-footer">
                      <span>Chỉ áp dụng cho thành viên này.</span>
                      <AdminButton
                        variant="primary"
                        type="submit"
                        className="member-access-submit"
                        disabled={!permissionId || busy || !!catalogError}
                      >
                        <Plus aria-hidden="true" />
                        Gán quyền
                      </AdminButton>
                    </div>
                  </form>
                </section>
              </div>
            )}
          </div>
        </section>
      )}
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

function membershipStatusLabel(status: string) {
  switch (status) {
    case 'active':
      return 'Đang hoạt động';
    case 'suspended':
      return 'Tạm đình chỉ';
    case 'left':
      return 'Đã rời';
    default:
      return status;
  }
}
