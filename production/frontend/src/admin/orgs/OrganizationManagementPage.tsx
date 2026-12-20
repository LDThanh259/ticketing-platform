import { useCallback, useEffect, useMemo, useState } from 'react';
import { Ban, Building2, CircleAlert, CirclePlus, Loader2, Pencil, Users } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { DataState, Pagination, StatusBadge } from '../ui';
import { AdminButton, AdminSelect, AdminTextField } from '../ui/arc';
import OrganizationFormModal from './OrganizationFormModal';
import '../workspace-identity.css';

type Org = {
  id: string;
  legalName: string;
  displayName: string;
  status: string;
  version: number;
  slug?: string | null;
};
type Candidate = { id: string; email?: string; displayName?: string; status: string };

/**
 * Trạng thái tổ chức quy về một dạng duy nhất. API có thể trả `Active` viết
 * hoa, nên phải lowercase một lần rồi mới so sánh và render — nếu không, cùng
 * một bản ghi vừa được đếm là đang hoạt động vừa hiện ra chữ "Active".
 */
function orgStatusMeta(status: string | null | undefined): {
  tone: 'success' | 'warning' | 'neutral';
  label: string;
} {
  const raw = String(status ?? '').trim();
  switch (raw.toLowerCase()) {
    case 'active':
      return { tone: 'success', label: 'Đang hoạt động' };
    case 'suspended':
      return { tone: 'warning', label: 'Tạm đình chỉ' };
    case 'inactive':
      return { tone: 'warning', label: 'Chưa kích hoạt' };
    default:
      // Ô trạng thái không bao giờ rỗng: giá trị lạ vẫn phải đọc được.
      return { tone: 'neutral', label: raw || 'Không rõ' };
  }
}

export function OrganizationManagementPage() {
  const confirm = useConfirm();
  const { hasPermission, session } = useAuth();
  const canManage = hasPermission('identity.organizations.manage.global');
  const mfaRequired = session?.privilegedMfaRequired !== false;
  const mfaBlocked = canManage && mfaRequired && session?.isMfa !== true;
  const canManageActions = canManage && !mfaBlocked;
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [owners, setOwners] = useState<Candidate[]>([]);
  /** `undefined` = đóng modal, `null` = tạo mới, còn lại = đang sửa tổ chức đó. */
  const [formTarget, setFormTarget] = useState<Org | null | undefined>(undefined);
  const [error, setError] = useState('');
  /** Chỉ bật ở lần tải đầu: các lần tải lại sau khi lưu giữ nguyên bảng. */
  const [loading, setLoading] = useState(true);
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState('');
  const [sortDirection, setSortDirection] = useState('asc');
  const [page, setPage] = useState(1);
  const filteredOrgs = useMemo(() => {
    const text = query.trim().toLocaleLowerCase('vi-VN');
    return orgs
      .filter(
        (org) =>
          (!text ||
            [org.displayName, org.legalName, org.slug ?? ''].some((value) =>
              value.toLocaleLowerCase('vi-VN').includes(text)
            )) &&
          (!statusFilter || String(org.status).toLowerCase() === statusFilter)
      )
      .sort(
        (a, b) =>
          a.displayName.localeCompare(b.displayName, 'vi-VN') * (sortDirection === 'asc' ? 1 : -1)
      );
  }, [orgs, query, sortDirection, statusFilter]);
  const pageCount = Math.max(1, Math.ceil(filteredOrgs.length / 20));
  const currentPage = Math.min(page, pageCount);
  const visibleOrgs = filteredOrgs.slice((currentPage - 1) * 20, currentPage * 20);
  const filterActive = !!query || !!statusFilter;

  const fail = useCallback(
    (e: unknown) => setError(e instanceof Error ? e.message : 'Yêu cầu API thất bại'),
    []
  );
  const load = useCallback(async () => {
    try {
      setError('');
      setOrgs(await apiFetch<Org[]>('/api/v1/identity/organizations'));
      if (canManageActions)
        setOwners(await apiFetch<Candidate[]>('/api/v1/identity/organizations/owner-candidates'));
    } catch (e) {
      fail(e);
    } finally {
      setLoading(false);
    }
  }, [canManageActions, fail]);

  useEffect(() => {
    void load();
  }, [load]);

  const disable = async (org: Org) => {
    if (
      !canManageActions ||
      !(await confirm({
        title: 'Vô hiệu hóa tổ chức?',
        description: `Tổ chức “${org.displayName}” sẽ không còn hoạt động cho đến khi được kích hoạt lại.`,
        confirmLabel: 'Vô hiệu hóa',
        tone: 'danger',
      }))
    )
      return;
    try {
      await apiFetch(`/api/v1/identity/organizations/${org.id}/disable`, {
        method: 'POST',
        body: JSON.stringify({ expectedVersion: org.version }),
      });
      await load();
    } catch (e) {
      fail(e);
    }
  };

  const activeCount = orgs.filter(
    (org) => String(org.status ?? '').toLowerCase() === 'active'
  ).length;
  const inactiveCount = orgs.length - activeCount;
  // Tải lỗi + không có dòng nào: bảng nhường chỗ cho trạng thái lỗi, và chỉ
  // banner ở trên ẩn đi để trên trang không có hai role="alert" cùng lúc.
  const listFailed = !loading && orgs.length === 0 && !!error;

  return (
    <section className="t-stack ws-identity ws-organizations" aria-labelledby="organizations-title">
      <div className="page-header">
        <div>
          <h1 id="organizations-title" className="page-title">
            Tổ chức
          </h1>
          <p className="page-subtitle">
            Quản lý thông tin pháp lý, trạng thái và người sở hữu tổ chức.
          </p>
        </div>
        {canManageActions && (
          <AdminButton variant="primary" type="button" onClick={() => setFormTarget(null)}>
            <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức
          </AdminButton>
        )}
      </div>

      {error && !listFailed && (
        <div role="alert" className="ui-error-banner">
          {error}
        </div>
      )}

      {mfaBlocked && (
        <div role="status" className="ui-error-banner">
          Cần xác thực MFA trước khi tạo, sửa, đổi người sở hữu hoặc vô hiệu hóa tổ chức.{' '}
          <a href="/auth?redirect=%2Fadmin%2Forganizations">Đăng nhập lại bằng xác thực hai bước</a>.
        </div>
      )}

      <div className="t-kpis" aria-label="Thống kê tổ chức">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng tổ chức</span>
          <strong className="t-kpi-v">{orgs.length.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Trong hệ thống</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đang hoạt động</span>
          <strong className="t-kpi-v">{activeCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Có thể vận hành</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Khác</span>
          <strong className="t-kpi-v">{inactiveCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Đã ngừng hoặc chờ kích hoạt</span>
        </div>
      </div>

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Danh sách tổ chức</div>
            <div className="t-panel-x">
              {loading
                ? 'Đang tải danh sách…'
                : `${orgs.length.toLocaleString('vi-VN')} tổ chức · chọn chỉnh sửa để cập nhật thông tin.`}
            </div>
          </div>
          <span className="t-ic-wrap">
            <Building2 className="t-ic t-ic-s" aria-hidden="true" /> Danh mục
          </span>
        </div>
        <div className="t-filters">
          <div className="t-fcell">
            <AdminTextField
              id="organizations-search"
              label="Tìm tổ chức"
              type="search"
              placeholder="Tên, tên pháp lý hoặc slug"
              value={query}
              onChange={(event) => {
                setQuery(event.target.value);
                setPage(1);
              }}
            />
          </div>
          <div className="t-fcell">
            <AdminSelect
              id="organizations-status"
              label="Trạng thái"
              value={statusFilter || '__all'}
              onValueChange={(value) => {
                setStatusFilter(value === '__all' ? '' : value);
                setPage(1);
              }}
              options={[
                { value: '__all', label: 'Mọi trạng thái' },
                ...[...new Set(orgs.map((org) => String(org.status).toLowerCase()))]
                  .sort()
                  .map((status) => ({
                    value: status,
                    label: orgStatusMeta(status).label,
                  })),
              ]}
            />
          </div>
          <div className="t-fcell">
            <AdminSelect
              id="organizations-sort"
              label="Sắp xếp"
              value={sortDirection}
              onValueChange={(value) => {
                setSortDirection(value);
                setPage(1);
              }}
              options={[
                { value: 'asc', label: 'Tên A → Z' },
                { value: 'desc', label: 'Tên Z → A' },
              ]}
            />
          </div>
          {filterActive && (
            <div className="t-fcell t-fcell-act">
              <AdminButton
                variant="secondary"
                type="button"
                onClick={() => {
                  setQuery('');
                  setStatusFilter('');
                  setPage(1);
                }}
              >
                Xóa bộ lọc
              </AdminButton>
            </div>
          )}
        </div>
        {loading ? (
          <DataState
            tone="loading"
            title="Đang tải danh sách tổ chức…"
            icon={<Loader2 className="t-ic t-ic-s t-spin" aria-hidden="true" />}
          />
        ) : listFailed ? (
          <DataState
            tone="error"
            title="Không tải được danh sách tổ chức"
            description={error}
            icon={<CircleAlert className="t-ic" aria-hidden="true" />}
            action={
              <AdminButton variant="secondary" size="sm" type="button" onClick={() => void load()}>
                Thử lại
              </AdminButton>
            }
          />
        ) : filteredOrgs.length === 0 ? (
          <DataState
            tone="empty"
            title={filterActive ? 'Không tìm thấy tổ chức phù hợp' : 'Chưa có tổ chức'}
            description={
              filterActive
                ? 'Đổi từ khóa hoặc trạng thái để tìm lại.'
                : 'Tạo tổ chức để bắt đầu quản lý thành viên và vai trò.'
            }
            icon={<Users className="t-ic" aria-hidden="true" />}
            action={
              canManageActions && !filterActive ? (
                <AdminButton
                  variant="secondary"
                  size="sm"
                  type="button"
                  onClick={() => setFormTarget(null)}
                >
                  <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức đầu tiên
                </AdminButton>
              ) : undefined
            }
          />
        ) : (
          <div className="t-tbl-wrap">
            <table className="t-tbl ws-identity-table">
              <caption className="t-sr">Danh sách tổ chức</caption>
              <thead>
                <tr>
                  <th scope="col">Tên hiển thị</th>
                  <th scope="col">Tên pháp lý</th>
                  <th scope="col">Slug</th>
                  <th scope="col">Trạng thái</th>
                  {canManageActions && <th scope="col">Thao tác</th>}
                </tr>
              </thead>
              <tbody>
                {visibleOrgs.map((org) => {
                  const status = orgStatusMeta(org.status);
                  return (
                    <tr key={org.id}>
                      <td className="t-org-name" data-label="Tên hiển thị">
                        {org.displayName}
                      </td>
                      <td data-label="Tên pháp lý">{org.legalName}</td>
                      <td data-label="Slug">
                        <code className="t-code-muted">{org.slug || '—'}</code>
                      </td>
                      <td data-label="Trạng thái">
                        <StatusBadge tone={status.tone}>{status.label}</StatusBadge>
                      </td>
                      {canManageActions && (
                        <td data-label="Thao tác">
                          <div className="t-panel-actions">
                            <AdminButton
                              variant="secondary"
                              size="sm"
                              type="button"
                              onClick={() => setFormTarget(org)}
                            >
                              <Pencil className="t-ic t-ic-s" aria-hidden="true" /> Sửa
                            </AdminButton>
                            {String(org.status).toLowerCase() === 'active' && (
                              <AdminButton
                                variant="ghost"
                                size="sm"
                                type="button"
                                onClick={() => disable(org)}
                              >
                                <Ban className="t-ic t-ic-s" aria-hidden="true" /> Ngừng
                              </AdminButton>
                            )}
                          </div>
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {!loading && !listFailed && filteredOrgs.length > 0 && (
          <div className="t-panel-bd">
            <Pagination
              page={currentPage}
              pageCount={pageCount}
              onChange={setPage}
              summary={`${filteredOrgs.length.toLocaleString('vi-VN')} tổ chức · Trang ${currentPage}/${pageCount}`}
            />
          </div>
        )}
      </div>

      {canManageActions && formTarget !== undefined && (
        <OrganizationFormModal
          org={formTarget}
          owners={owners}
          onClose={() => setFormTarget(undefined)}
          onSaved={async () => {
            setFormTarget(undefined);
            await load();
          }}
        />
      )}
    </section>
  );
}
