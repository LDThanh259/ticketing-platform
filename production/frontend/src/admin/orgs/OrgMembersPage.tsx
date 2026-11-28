import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Loader2, RefreshCw, Users } from 'lucide-react';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { AppLink } from '../../components/common/AppLink';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { operationError } from '../../shared/operationErrors';
import {
  getCurrentOrganizationId,
  setCurrentOrganizationId,
} from '../../shared/organizationContext';
import { DataState, PageHeader, StatusBadge } from '../ui';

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

const field = 'form-select';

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
  const [detailsId, setDetailsId] = useState('');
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
  const detailsRef = useRef<HTMLElement>(null);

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
    setDetailsId('');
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
    if (!detailsId) return;
    detailsRef.current?.focus({ preventScroll: true });
    detailsRef.current?.scrollIntoView?.({
      behavior: prefersReducedMotion() ? 'auto' : 'smooth',
      block: 'start',
    });
  }, [detailsId]);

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

  const selectedOrg = orgs.find((org) => org.id === orgId);
  const membersReady = membersOrgId === orgId;
  // Hàng của tổ chức trước vẫn nằm đó trong lúc tải tổ chức mới (không nhảy
  // layout); DataState chỉ hiện khi chưa có gì để hiện.
  const visibleMembers = members;
  const detailsMember = visibleMembers.find((member) => member.userId === detailsId);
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
    <section className="t-stack">
      <PageHeader
        eyebrow="Danh tính"
        title="Thành viên tổ chức"
        description={<>Thao tác áp dụng cho tổ chức đang chọn.</>}
        actions={
          <>
            <button
              className="btn btn-secondary"
              type="button"
              onClick={() => void refresh()}
              disabled={busy}
            >
              <RefreshCw
                className={loading ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'}
                aria-hidden="true"
              />
              Làm mới
            </button>
            <AppLink className="btn btn-secondary" to="/admin/organizations">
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
          <div className="form-group">
            <label className="form-label" htmlFor="organization">
              Tổ chức đang thao tác
            </label>
            <select
              id="organization"
              className={field}
              value={orgId}
              onChange={(event) => updateUrlOrganization(event.target.value)}
              disabled={loadingOrgs || orgs.length === 0 || busy}
            >
              <option value="">Chọn tổ chức...</option>
              {orgs.map((org) => (
                <option key={org.id} value={org.id}>
                  {org.displayName}
                </option>
              ))}
            </select>
          </div>
          {loadingOrgs && <p role="status">Đang tải tổ chức…</p>}
          {!loadingOrgs && !orgError && orgs.length === 0 && (
            <p className="t-hint">Bạn chưa có quyền truy cập tổ chức nào đang hoạt động.</p>
          )}
          {!loadingOrgs && orgs.length > 1 && !orgId && (
            <p className="t-hint">Chọn một tổ chức để xem thành viên.</p>
          )}
        </div>
      </div>

      {selectedOrg && (
        <div className="pen-info">
          <strong>Phạm vi: {selectedOrg.displayName}</strong>
          <p className="mt-2">
            Trạng thái tài khoản và trạng thái thành viên được quản lý riêng. Quyền tổ chức có thể
            ảnh hưởng nhiều sự kiện.
          </p>
        </div>
      )}

      {orgId && canManageGlobally && addOpen && (
        <div className="t-panel">
          <div className="t-panel-hd">
            <div>
              <div className="t-panel-t">Thêm hoặc thêm lại thành viên</div>
              <div className="t-panel-x">Danh sách ứng viên chỉ tải khi mở chức năng này.</div>
            </div>
            <button
              className="btn btn-secondary"
              type="button"
              onClick={() => setAddOpen((open) => !open)}
              aria-expanded={addOpen}
            >
              {addOpen ? 'Đóng' : 'Thêm thành viên'}
            </button>
          </div>
          {addOpen && (
            <div className="t-panel-bd">
              {candidateError && (
                <p className="ui-error-banner" role="alert">
                  {candidateError}
                </p>
              )}
              <form className="filter-row" onSubmit={addMember}>
                <div className="form-group">
                  <label className="form-label" htmlFor="new-member">
                    Người dùng
                  </label>
                  <select
                    id="new-member"
                    className="form-select"
                    value={candidateId}
                    onChange={(event) => setCandidateId(event.target.value)}
                    disabled={loadingCandidates || busy}
                    required
                  >
                    <option value="">
                      {loadingCandidates ? 'Đang tải ứng viên…' : 'Chọn người dùng…'}
                    </option>
                    {candidates.map((candidate) => (
                      <option key={candidate.id} value={candidate.id}>
                        {candidate.displayName || candidate.email || candidate.id}
                        {candidate.status !== 'active'
                          ? ` — tài khoản ${accountStatusLabel(candidate.status).toLowerCase()}`
                          : ''}
                      </option>
                    ))}
                  </select>
                </div>
                <button
                  className="btn btn-accent self-end"
                  disabled={!candidateId || loadingCandidates || busy}
                >
                  {busy ? 'Đang lưu…' : 'Thêm vào tổ chức'}
                </button>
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
            <h2 className="t-panel-t">Thành viên</h2>
            <div className="t-panel-x">
              {selectedOrg ? selectedOrg.displayName : 'Chọn tổ chức'}
              {memberCountLabel}
            </div>
          </div>
          {orgId && canManageGlobally && !addOpen && (
            <button className="btn btn-accent" type="button" onClick={() => setAddOpen(true)}>
              Thêm thành viên
            </button>
          )}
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
            <table className="t-tbl pen-responsive-table">
              <thead>
                <tr>
                  <th>Thành viên</th>
                  <th>Trạng thái thành viên</th>
                  <th>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {visibleMembers.map((member) => {
                  return (
                    <tr key={member.userId}>
                      <td data-label="Thành viên">
                        <span className="t-cell-main">
                          {member.displayName || member.email || member.userId}
                        </span>
                        {member.email && member.displayName && (
                          <div className="t-cell-sub">{member.email}</div>
                        )}
                      </td>
                      <td data-label="Trạng thái thành viên">
                        <StatusBadge
                          tone={
                            member.status === 'active'
                              ? 'success'
                              : member.status === 'suspended'
                                ? 'warning'
                                : 'neutral'
                          }
                        >
                          {membershipStatusLabel(member.status)}
                        </StatusBadge>
                      </td>
                      <td data-label="Thao tác">
                        <button
                          className="pen-detail-link"
                          type="button"
                          disabled={rowsStale}
                          aria-expanded={detailsId === member.userId}
                          aria-controls={detailsId === member.userId ? 'member-details' : undefined}
                          onClick={() => {
                            setDetailsId((current) =>
                              current === member.userId ? '' : member.userId
                            );
                            setSelected(null);
                          }}
                        >
                          Chi tiết →
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>
      </div>

      {detailsMember && (
        <section
          className="pen-detail t-stack"
          id="member-details"
          ref={detailsRef}
          tabIndex={-1}
          aria-labelledby="member-details-title"
        >
          <div className="pen-actions">
            <h2 className="t-panel-t" id="member-details-title">
              Chi tiết thành viên
            </h2>
            <button
              className="btn btn-secondary btn-sm"
              type="button"
              onClick={() => {
                setDetailsId('');
                setSelected(null);
              }}
            >
              Đóng chi tiết
            </button>
          </div>
          <dl>
            <div>
              <dt>Thành viên</dt>
              <dd>{detailsMember.displayName || detailsMember.email || detailsMember.userId}</dd>
            </div>
            <div>
              <dt>Email</dt>
              <dd>{detailsMember.email || '—'}</dd>
            </div>
            <div>
              <dt>Mã người dùng</dt>
              <dd>{detailsMember.userId}</dd>
            </div>
            <div>
              <dt>Trạng thái thành viên</dt>
              <dd>{membershipStatusLabel(detailsMember.status)}</dd>
            </div>
          </dl>
          <div className="pen-actions">
            {detailsMember.status !== 'left' &&
              canManageOrg &&
              detailsMember.userId !== session?.subject && (
                <button
                  className="btn btn-secondary"
                  type="button"
                  disabled={busy || rowsStale}
                  onClick={() =>
                    void mutateMember(
                      detailsMember,
                      detailsMember.status === 'active' ? 'suspended' : 'active'
                    )
                  }
                >
                  {detailsMember.status === 'active' ? 'Tạm đình chỉ' : 'Kích hoạt lại'}
                </button>
              )}
            {detailsMember.status !== 'left' &&
              canManageGlobally &&
              detailsMember.userId !== session?.subject && (
                <button
                  className="btn btn-danger"
                  type="button"
                  disabled={busy || rowsStale}
                  onClick={() => void mutateMember(detailsMember, 'left')}
                >
                  Gỡ khỏi tổ chức
                </button>
              )}
            {canManageOrg && detailsMember.status === 'active' && (
              <button
                className="btn btn-secondary"
                type="button"
                disabled={rowsStale}
                aria-expanded={selected?.userId === detailsMember.userId}
                aria-controls={
                  selected?.userId === detailsMember.userId ? MEMBER_EDITOR_ID : undefined
                }
                onClick={() =>
                  setSelected((current) =>
                    current?.userId === detailsMember.userId ? null : detailsMember
                  )
                }
              >
                {selected?.userId === detailsMember.userId ? 'Đóng phân quyền' : 'Vai trò và quyền'}
              </button>
            )}
          </div>
          {detailsMember.userId === session?.subject && (
            <p className="t-hint">Bạn không thể tự tạm đình chỉ hoặc rời khỏi tổ chức tại đây.</p>
          )}
        </section>
      )}

      {selected && canManageOrg && (
        <section
          className="t-panel"
          id={MEMBER_EDITOR_ID}
          ref={editorRef}
          aria-labelledby="member-access-title"
        >
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="member-access-title">
                Quyền truy cập · {selected.displayName || selected.email || selected.userId}
              </h3>
              <div className="t-panel-x">
                Vai trò và quyền riêng chỉ áp dụng trong tổ chức đang chọn.
              </div>
            </div>
          </div>
          <div className="t-panel-bd">
            {catalogError && (
              <p className="ui-error-banner" role="alert">
                {catalogError}
              </p>
            )}
            {assignmentError && (
              <p className="ui-error-banner" role="alert">
                {assignmentError}
              </p>
            )}
            {loadingAssignments ? (
              <p role="status">Đang tải quyền thành viên…</p>
            ) : (
              <>
                <h4>Vai trò</h4>
                {assignedRoles.length === 0 ? (
                  <p className="t-hint">Chưa được gán vai trò.</p>
                ) : (
                  assignedRoles.map((role) => (
                    <div className="filter-row" key={role.roleId}>
                      <span>{role.roleName}</span>
                      <button
                        className="btn btn-ghost btn-sm"
                        type="button"
                        disabled={busy}
                        onClick={() =>
                          void mutateAssignment(
                            `roles/${encodeURIComponent(role.roleId)}`,
                            'DELETE',
                            undefined
                          )
                        }
                      >
                        Gỡ vai trò
                      </button>
                    </div>
                  ))
                )}
                <form className="filter-row" onSubmit={handleRoleSubmit}>
                  <div className="form-group">
                    <label className="form-label" htmlFor="member-role">
                      Vai trò tổ chức
                    </label>
                    <select
                      id="member-role"
                      className="form-select"
                      value={roleId}
                      onChange={(event) => setRoleId(event.target.value)}
                      disabled={busy || !!catalogError}
                      required
                    >
                      <option value="">Chọn vai trò…</option>
                      {roles
                        .filter(
                          (role) => !assignedRoles.some((assigned) => assigned.roleId === role.id)
                        )
                        .map((role) => (
                          <option key={role.id} value={role.id}>
                            {role.name}
                          </option>
                        ))}
                    </select>
                  </div>
                  <button className="btn btn-accent self-end" disabled={!roleId || busy}>
                    Gán vai trò
                  </button>
                </form>

                <h4 className="mt-5">Quyền riêng</h4>
                {assignedPermissions.length === 0 ? (
                  <p className="t-hint">
                    Chưa có quyền riêng. Quyền hiện tại được kế thừa từ vai trò.
                  </p>
                ) : (
                  assignedPermissions.map((permission) => (
                    <div className="filter-row" key={permission.permissionId}>
                      <span>
                        <code>{permission.permissionKey}</code> ·{' '}
                        {permission.effect === 'allow' ? 'Cho phép' : 'Từ chối'}
                      </span>
                      <button
                        className="btn btn-ghost btn-sm"
                        type="button"
                        disabled={busy}
                        onClick={() =>
                          void mutateAssignment(
                            `permissions/${encodeURIComponent(permission.permissionId)}`,
                            'DELETE',
                            undefined
                          )
                        }
                      >
                        Gỡ quyền
                      </button>
                    </div>
                  ))
                )}
                <form className="filter-row" onSubmit={handlePermissionSubmit}>
                  <div className="form-group">
                    <label className="form-label" htmlFor="member-permission">
                      Quyền tổ chức
                    </label>
                    <select
                      id="member-permission"
                      className="form-select"
                      value={permissionId}
                      onChange={(event) => setPermissionId(event.target.value)}
                      disabled={busy || !!catalogError}
                      required
                    >
                      <option value="">Chọn quyền…</option>
                      {permissions
                        .filter(
                          (permission) =>
                            !assignedPermissions.some(
                              (assigned) => assigned.permissionId === permission.id
                            )
                        )
                        .map((permission) => (
                          <option key={permission.id} value={permission.id}>
                            {permission.key}
                            {permission.description ? ` — ${permission.description}` : ''}
                          </option>
                        ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label className="form-label" htmlFor="permission-effect">
                      Áp dụng
                    </label>
                    <select
                      id="permission-effect"
                      className="form-select"
                      value={effect}
                      onChange={(event) => setEffect(event.target.value as 'allow' | 'deny')}
                      disabled={busy}
                    >
                      <option value="allow">Cho phép</option>
                      <option value="deny">Từ chối</option>
                    </select>
                  </div>
                  <button className="btn btn-accent self-end" disabled={!permissionId || busy}>
                    Gán quyền
                  </button>
                </form>
              </>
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
