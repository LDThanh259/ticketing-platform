import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { InputField } from '../../components/fields/InputField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { RefreshCw } from 'lucide-react';

export interface AuditLogEntryDto {
  id: string;
  actorUserId?: string;
  action: string;
  targetType?: string;
  targetId?: string;
  metadataJson?: string;
  ipAddress?: string;
  userAgent?: string;
  createdAt: string;
}

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

export function AuditLogsPage() {
  const [logs, setLogs] = useState<AuditLogEntryDto[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize] = useState(15);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Filters
  const [actionFilter, setActionFilter] = useState('');
  const [targetTypeFilter, setTargetTypeFilter] = useState('');

  const loadAuditLogs = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const queryParams = new URLSearchParams({
        page: page.toString(),
        pageSize: pageSize.toString(),
      });
      if (actionFilter) queryParams.append('action', actionFilter);
      if (targetTypeFilter) queryParams.append('targetType', targetTypeFilter);

      const res = await apiFetch<PagedResult<AuditLogEntryDto>>(
        `/api/v1/identity/audit?${queryParams.toString()}`
      );
      setLogs(res.items);
      setTotalCount(res.totalCount);
      setTotalPages(res.totalPages || 1);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load audit logs');
    } finally {
      setLoading(false);
    }
  }, [page, pageSize, actionFilter, targetTypeFilter]);

  useEffect(() => {
    loadAuditLogs();
  }, [loadAuditLogs]);

  const columns: DataTableColumn<AuditLogEntryDto>[] = [
    {
      key: 'timestamp',
      header: 'Thời điểm',
      render: (log) => (
        <span style={{ whiteSpace: 'nowrap' }}>
          {new Date(log.createdAt).toLocaleString('vi-VN')}
        </span>
      ),
    },
    {
      key: 'action',
      header: 'Thao tác',
      render: (log) => <span className="badge badge-active">{log.action}</span>,
    },
    {
      key: 'actor',
      header: 'Người thực hiện',
      render: (log) => (
        <span style={{ fontSize: '0.85rem', color: 'var(--text-muted)' }}>
          {log.actorUserId ?? 'Hệ thống / Ẩn danh'}
        </span>
      ),
    },
    {
      key: 'target',
      header: 'Đối tượng',
      render: (log) =>
        log.targetType ? (
          <div>
            <span style={{ fontWeight: 600 }}>{log.targetType}</span>: {log.targetId ?? '—'}
          </div>
        ) : null,
    },
    {
      key: 'metadata',
      header: 'Chi tiết',
      render: (log) => (
        <code
          style={{
            display: 'block',
            maxWidth: '420px',
            overflowWrap: 'anywhere',
            whiteSpace: 'pre-wrap',
          }}
        >
          {log.metadataJson ?? '{}'}
        </code>
      ),
    },
  ];

  return (
    <section className="t-stack" aria-labelledby="audit-title">
      <div className="page-header">
        <div>
          <h2 id="audit-title" className="page-title">
            Nhật ký kiểm toán
          </h2>
          <p className="page-subtitle">Theo dõi các thao tác và thay đổi trong hệ thống.</p>
        </div>
      </div>

      <div className="t-kpis">
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng bản ghi</span>
          <strong className="t-kpi-v">{totalCount.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Theo bộ lọc hiện tại</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng số trang</span>
          <strong className="t-kpi-v">{totalPages.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Kích thước trang {pageSize}</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Trang hiện tại</span>
          <strong className="t-kpi-v">{page.toLocaleString('vi-VN')}</strong>
          <span className="t-kpi-d">Trong {totalPages} trang</span>
        </div>
      </div>

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Lọc nhật ký</div>
            <div className="t-panel-x">Tìm theo loại thao tác hoặc đối tượng.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          <div className="filter-row">
            <InputField
              label="Loại thao tác"
              value={actionFilter}
              onChange={(e) => setActionFilter(e.target.value)}
              placeholder="Ví dụ: user.lock, role.assign"
            />
            <InputField
              label="Loại đối tượng"
              value={targetTypeFilter}
              onChange={(e) => setTargetTypeFilter(e.target.value)}
              placeholder="Ví dụ: user, role"
            />
            <button
              className="btn btn-secondary"
              onClick={() => {
                setPage(1);
                loadAuditLogs();
              }}
            >
              Tìm kiếm
            </button>
          </div>
        </div>
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Nhật ký hệ thống"
        subtitle={`${totalCount.toLocaleString('vi-VN')} bản ghi · trang ${page} / ${totalPages}`}
        actions={
          <button className="btn btn-secondary" onClick={loadAuditLogs}>
            <RefreshCw className="t-ic t-ic-s" aria-hidden="true" /> Làm mới
          </button>
        }
        columns={columns}
        rows={logs}
        rowKey={(log) => log.id}
        loading={loading}
        loadingText="Đang tải nhật ký…"
        emptyMessage="Chưa có bản ghi nhật ký phù hợp"
      />

      <div className="pagination-footer">
        <span>
          Trang {page} / {totalPages} · {totalCount.toLocaleString('vi-VN')} bản ghi
        </span>
        <div className="pagination-actions">
          <button
            className="btn btn-secondary"
            disabled={page <= 1}
            onClick={() => setPage((p) => Math.max(1, p - 1))}
          >
            Trước
          </button>
          <button
            className="btn btn-secondary"
            disabled={page >= totalPages}
            onClick={() => setPage((p) => p + 1)}
          >
            Sau
          </button>
        </div>
      </div>
    </section>
  );
}
