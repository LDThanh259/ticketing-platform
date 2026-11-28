import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ArrowDownAZ,
  ArrowUpAZ,
  Ban,
  CircleAlert,
  CirclePlus,
  Loader2,
  Pencil,
  Search,
  Users,
} from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { useAuth } from '../../shared/auth';
import { useConfirm } from '../../components/ui/ConfirmDialog';
import { DataState, Pagination, PageHeader, StatusBadge } from '../ui';
import OrganizationFormModal from './OrganizationFormModal';

type Org = {
  id: string;
  legalName: string;
  displayName: string;
  status: string;
  version: number;
  slug?: string | null;
};
type Candidate = { id: string; email?: string; displayName?: string; status: string };
type StatusFilter = 'all' | 'active' | 'inactive';
const PAGE_SIZE = 10;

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
  const { hasPermission } = useAuth();
  const canManage = hasPermission('identity.organizations.manage.global');
  const [orgs, setOrgs] = useState<Org[]>([]);
  const [owners, setOwners] = useState<Candidate[]>([]);
  /** `undefined` = đóng modal, `null` = tạo mới, còn lại = đang sửa tổ chức đó. */
  const [formTarget, setFormTarget] = useState<Org | null | undefined>(undefined);
  const [error, setError] = useState('');
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('all');
  const [sortAscending, setSortAscending] = useState(true);
  const [page, setPage] = useState(1);
  /** Chỉ bật ở lần tải đầu: các lần tải lại sau khi lưu giữ nguyên bảng. */
  const [loading, setLoading] = useState(true);

  const fail = useCallback(
    (e: unknown) => setError(e instanceof Error ? e.message : 'Yêu cầu API thất bại'),
    []
  );
  const load = useCallback(async () => {
    try {
      setError('');
      setOrgs(await apiFetch<Org[]>('/api/v1/identity/organizations'));
      if (canManage)
        setOwners(await apiFetch<Candidate[]>('/api/v1/identity/organizations/owner-candidates'));
    } catch (e) {
      fail(e);
    } finally {
      setLoading(false);
    }
  }, [canManage, fail]);

  useEffect(() => {
    void load();
  }, [load]);

  const disable = async (org: Org) => {
    if (
      !canManage ||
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
  const filteredOrgs = useMemo(() => {
    const normalizedQuery = query.trim().toLocaleLowerCase('vi');
    return orgs
      .filter((org) => {
        const isActive = String(org.status ?? '').toLowerCase() === 'active';
        const matchesStatus =
          statusFilter === 'all' || (statusFilter === 'active' ? isActive : !isActive);
        const matchesQuery =
          !normalizedQuery ||
          [org.displayName, org.legalName, org.slug].some((value) =>
            String(value ?? '')
              .toLocaleLowerCase('vi')
              .includes(normalizedQuery)
          );
        return matchesStatus && matchesQuery;
      })
      .sort((a, b) => a.displayName.localeCompare(b.displayName, 'vi') * (sortAscending ? 1 : -1));
  }, [orgs, query, sortAscending, statusFilter]);
  const pageCount = Math.max(1, Math.ceil(filteredOrgs.length / PAGE_SIZE));
  const currentPage = Math.min(page, pageCount);
  const visibleOrgs = filteredOrgs.slice((currentPage - 1) * PAGE_SIZE, currentPage * PAGE_SIZE);
  const pageSummary =
    filteredOrgs.length === 0
      ? '0 tổ chức phù hợp'
      : `${(currentPage - 1) * PAGE_SIZE + 1}–${Math.min(currentPage * PAGE_SIZE, filteredOrgs.length)} trên ${filteredOrgs.length} tổ chức`;
  // Tải lỗi + không có dòng nào: bảng nhường chỗ cho trạng thái lỗi, và chỉ
  // banner ở trên ẩn đi để trên trang không có hai role="alert" cùng lúc.
  const listFailed = !loading && orgs.length === 0 && !!error;

  return (
    <section className="t-stack org-page" aria-labelledby="organizations-title">
      <PageHeader
        eyebrow="Danh tính"
        title={<span id="organizations-title">Tổ chức</span>}
        description="Quản lý thông tin pháp lý và chủ sở hữu."
        actions={
          canManage ? (
            <button className="btn btn-primary" type="button" onClick={() => setFormTarget(null)}>
              <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức
            </button>
          ) : undefined
        }
      />

      {error && !listFailed && (
        <div role="alert" className="ui-error-banner">
          {error}
        </div>
      )}

      <div className="t-kpis org-kpis" aria-label="Thống kê tổ chức">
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
          <span className="t-kpi-l">Không hoạt động</span>
          <strong className="t-kpi-v">{inactiveCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Đã ngừng hoặc chờ kích hoạt</span>
        </div>
      </div>

      <div className="org-tools" aria-label="Tìm và lọc tổ chức">
        <label className="org-search" htmlFor="org-search">
          <span>Tìm kiếm</span>
          <span className="org-search-input">
            <Search aria-hidden="true" />
            <input
              id="org-search"
              type="search"
              value={query}
              placeholder="Tên, tên pháp lý hoặc slug"
              onChange={(event) => {
                setQuery(event.target.value);
                setPage(1);
              }}
            />
          </span>
        </label>
        <label className="org-filter-label" htmlFor="org-status-filter">
          <span className="sr-only">Lọc theo trạng thái</span>
          <select
            id="org-status-filter"
            value={statusFilter}
            onChange={(event) => {
              setStatusFilter(event.target.value as StatusFilter);
              setPage(1);
            }}
          >
            <option value="all">Mọi trạng thái</option>
            <option value="active">Đang hoạt động</option>
            <option value="inactive">Đã ngừng</option>
          </select>
        </label>
        <button
          className="btn btn-secondary org-sort-button"
          type="button"
          aria-label={`Sắp xếp tên ${sortAscending ? 'từ A đến Z' : 'từ Z đến A'}`}
          onClick={() => setSortAscending((value) => !value)}
        >
          {sortAscending ? <ArrowDownAZ aria-hidden="true" /> : <ArrowUpAZ aria-hidden="true" />}
          <span>Tên {sortAscending ? 'A → Z' : 'Z → A'}</span>
        </button>
      </div>

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Danh sách tổ chức</div>
            <div className="t-panel-x">
              {loading
                ? 'Đang tải danh sách…'
                : `${filteredOrgs.length.toLocaleString('vi-VN')} tổ chức · Quản lý thông tin và trạng thái`}
            </div>
          </div>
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
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                onClick={() => void load()}
              >
                Thử lại
              </button>
            }
          />
        ) : orgs.length === 0 ? (
          <DataState
            tone="empty"
            title="Chưa có tổ chức"
            description="Tạo tổ chức để bắt đầu quản lý thành viên và vai trò."
            icon={<Users className="t-ic" aria-hidden="true" />}
            action={
              canManage ? (
                <button
                  className="btn btn-secondary btn-sm"
                  type="button"
                  onClick={() => setFormTarget(null)}
                >
                  <CirclePlus className="t-ic t-ic-s" aria-hidden="true" /> Tạo tổ chức đầu tiên
                </button>
              ) : undefined
            }
          />
        ) : filteredOrgs.length === 0 ? (
          <DataState
            tone="empty"
            title="Không tìm thấy tổ chức"
            description="Thử đổi từ khóa hoặc trạng thái đã chọn."
            icon={<Search className="t-ic" aria-hidden="true" />}
            action={
              <button
                className="btn btn-secondary btn-sm"
                type="button"
                onClick={() => {
                  setQuery('');
                  setStatusFilter('all');
                }}
              >
                Xóa bộ lọc
              </button>
            }
          />
        ) : (
          <>
            <div className="t-tbl-wrap">
              <table className="t-tbl org-table pen-responsive-table">
                <thead>
                  <tr>
                    <th scope="col">Tổ chức · tên pháp lý</th>
                    <th scope="col">Slug</th>
                    <th scope="col">Trạng thái</th>
                    <th scope="col">Thao tác</th>
                  </tr>
                </thead>
                <tbody>
                  {visibleOrgs.map((org) => {
                    const status = orgStatusMeta(org.status);
                    return (
                      <tr key={org.id}>
                        <td>
                          <strong className="t-org-name">{org.displayName}</strong>
                          <span className="org-legal-name">{org.legalName}</span>
                        </td>
                        <td>
                          <code className="t-code-muted">{org.slug || '—'}</code>
                        </td>
                        <td>
                          <StatusBadge tone={status.tone}>{status.label}</StatusBadge>
                        </td>
                        <td>
                          {canManage ? (
                            <div className="t-panel-actions">
                              <button
                                className="btn btn-secondary btn-sm"
                                onClick={() => setFormTarget(org)}
                              >
                                <Pencil className="t-ic t-ic-s" aria-hidden="true" /> Sửa
                              </button>
                              {String(org.status ?? '').toLowerCase() === 'active' && (
                                <button
                                  className="btn btn-ghost btn-sm"
                                  onClick={() => disable(org)}
                                >
                                  <Ban className="t-ic t-ic-s" aria-hidden="true" /> Ngừng
                                </button>
                              )}
                            </div>
                          ) : (
                            <span className="t-muted">Chỉ xem</span>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            <Pagination
              page={currentPage}
              pageCount={pageCount}
              onChange={setPage}
              summary={pageSummary}
            />
          </>
        )}
      </div>

      {canManage && formTarget !== undefined && (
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
