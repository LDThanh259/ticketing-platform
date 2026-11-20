import { useCallback, useEffect, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { requireOrganizationHeaders } from '../../shared/organizationContext';
import { useAuth } from '../../shared/auth';
import { operationError } from '../../shared/operationErrors';
import { formatCount } from '../catalogLabels';
import { PageHeader, Pagination } from '../ui';

/** Số tài nguyên mỗi trang; dùng chung cho request và cho `pageCount`. */
const PAGE_SIZE = 25;

type Asset = {
  id: string;
  fileName: string;
  ownerModule: string;
  contentType: string;
  sizeBytes: number;
  status: number;
  createdAt: string;
};
const statuses = ['Chờ tải', 'Đang tải', 'Đang xử lý', 'Sẵn sàng', 'Lỗi', 'Đã xóa'];
// PHẢI KHỚP DANH SÁCH MODULE CỦA BACKEND: đây là nguyên nhân duy nhất của
// dropdown bên dưới — backend chưa có endpoint trả về danh sách module media,
// nên thêm module mới ở BE thì phải sửa lại mảng này.
const modules = ['Catalog', 'Identity', 'Notification'];
/** Nhãn tiếng Việt đi kèm từng mã trạng thái của API (value/label đi cùng nhau). */
const statusOptions: { value: string; label: string }[] = [
  { value: 'Pending', label: 'Chờ tải' },
  { value: 'Uploading', label: 'Đang tải' },
  { value: 'Processing', label: 'Đang xử lý' },
  { value: 'Ready', label: 'Sẵn sàng' },
  { value: 'Failed', label: 'Lỗi' },
  { value: 'Deleted', label: 'Đã xóa' },
];
export function MediaAssetsPage() {
  const { session } = useAuth();
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('');
  const [module, setModule] = useState('');
  const [data, setData] = useState<{ items: Asset[]; totalCount: number } | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError('');
      setData(null);
      try {
        const query = new URLSearchParams({
          page: String(page),
          size: String(PAGE_SIZE),
          status,
          module,
        });
        const result = await apiFetch<{ items: Asset[]; totalCount: number }>(
          `/api/admin/media?${query}`,
          { signal, headers: requireOrganizationHeaders() }
        );
        if (!signal?.aborted) setData(result);
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [page, status, module]
  );
  useEffect(() => {
    const c = new AbortController();
    void load(c.signal);
    return () => c.abort();
  }, [load, session]);
  const pageCount = data ? Math.max(1, Math.ceil(data.totalCount / PAGE_SIZE)) : 1;
  return (
    <section className="t-stack text-ink">
      <PageHeader
        eyebrow="Hệ thống"
        title="Tài nguyên media"
        description="Tài nguyên của tổ chức đang chọn. API kiểm tra quyền và phạm vi tổ chức; không có danh sách media toàn hệ thống."
      />
      <div className="flex flex-wrap gap-3">
        <label className="grid gap-1 text-sm">
          Module
          <select
            className="form-select"
            value={module}
            onChange={(e) => {
              setPage(1);
              setModule(e.target.value);
            }}
          >
            <option value="">Tất cả</option>
            {modules.map((m) => (
              <option key={m}>{m}</option>
            ))}
          </select>
        </label>
        <label className="grid gap-1 text-sm">
          Trạng thái
          <select
            className="form-select"
            value={status}
            onChange={(e) => {
              setPage(1);
              setStatus(e.target.value);
            }}
          >
            <option value="">Tất cả</option>
            {statusOptions.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>
        <button
          className="btn btn-secondary self-end"
          disabled={loading}
          onClick={() => void load()}
        >
          Tải lại
        </button>
      </div>
      {error && (
        <p role="alert" className="ui-error-banner">
          {error}
        </p>
      )}
      {loading ? (
        <p role="status">Đang tải media…</p>
      ) : (
        data && (
          <>
            <p className="text-sm text-muted">{formatCount(data.totalCount)} tài nguyên</p>
            {data.items.length === 0 ? (
              <p>Không có tài nguyên phù hợp.</p>
            ) : (
              data.items.map((a) => (
                <article className="t-panel t-panel-bd" key={a.id}>
                  <h2 className="break-words font-semibold">{a.fileName}</h2>
                  <p className="mt-2 text-sm text-muted">
                    {a.ownerModule} · {a.contentType} ·{' '}
                    {(a.sizeBytes / 1024).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} KB
                    · {statuses[a.status] ?? 'Chưa xác định'}
                  </p>
                  <p className="mt-2 break-all text-xs text-muted">
                    {a.id} · {new Date(a.createdAt).toLocaleString('vi-VN')}
                  </p>
                </article>
              ))
            )}
            <Pagination
              page={page}
              pageCount={pageCount}
              onChange={setPage}
              summary={`Trang ${page}/${pageCount}`}
            />
          </>
        )
      )}
    </section>
  );
}
