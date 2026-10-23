import { useCallback, useEffect, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { requireOrganizationHeaders } from '../../shared/organizationContext';
import { useAuth } from '../../shared/auth';
import { operationError } from '../../shared/operationErrors';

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
const button =
  'min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent disabled:opacity-50';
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
        const query = new URLSearchParams({ page: String(page), size: '25', status, module });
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
    [page, status, module, session]
  );
  useEffect(() => {
    const c = new AbortController();
    void load(c.signal);
    return () => c.abort();
  }, [load]);
  return (
    <section className="space-y-5 text-ink">
      <header>
        <h1 className="text-2xl font-bold">Tài nguyên media</h1>
        <p className="mt-2 text-sm text-muted">
          Tài nguyên của tổ chức đang chọn. API kiểm tra quyền và phạm vi tổ chức; không có danh
          sách media toàn hệ thống.
        </p>
      </header>
      <div className="flex flex-wrap gap-3">
        <label className="grid gap-1 text-sm">
          Module
          <select
            className={button + ' bg-base'}
            value={module}
            onChange={(e) => {
              setPage(1);
              setModule(e.target.value);
            }}
          >
            <option value="">Tất cả</option>
            {['Catalog', 'Identity', 'Notification'].map((m) => (
              <option key={m}>{m}</option>
            ))}
          </select>
        </label>
        <label className="grid gap-1 text-sm">
          Trạng thái
          <select
            className={button + ' bg-base'}
            value={status}
            onChange={(e) => {
              setPage(1);
              setStatus(e.target.value);
            }}
          >
            <option value="">Tất cả</option>
            {['Pending', 'Uploading', 'Processing', 'Ready', 'Failed', 'Deleted'].map((s, i) => (
              <option key={s} value={s}>
                {statuses[i]}
              </option>
            ))}
          </select>
        </label>
        <button className={button + ' self-end'} disabled={loading} onClick={() => void load()}>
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
            <p className="text-sm text-muted">{data.totalCount} tài nguyên</p>
            {data.items.length === 0 ? (
              <p>Không có tài nguyên phù hợp.</p>
            ) : (
              data.items.map((a) => (
                <article className="rounded-xl border border-border bg-surface p-4" key={a.id}>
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
            <nav className="flex gap-3" aria-label="Phân trang media">
              <button className={button} disabled={page === 1} onClick={() => setPage(page - 1)}>
                Trang trước
              </button>
              <button
                className={button}
                disabled={page * 25 >= data.totalCount}
                onClick={() => setPage(page + 1)}
              >
                Trang sau
              </button>
            </nav>
          </>
        )
      )}
    </section>
  );
}
