import { useEffect, useState, useCallback, useRef } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';
import { RefreshCw } from 'lucide-react';
import { DataState, Modal, PageHeader, Pagination } from '../ui';
import { AdminButton, AdminTextField } from '../ui/arc';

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
  const [selected, setSelected] = useState<AuditLogEntryDto | null>(null);
  const sequence = useRef(0);
  const [actionDraft, setActionDraft] = useState('');
  const [targetDraft, setTargetDraft] = useState('');
  const [actionFilter, setActionFilter] = useState('');
  const [targetTypeFilter, setTargetTypeFilter] = useState('');

  const loadAuditLogs = useCallback(async () => {
    const request = ++sequence.current;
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
      if (request !== sequence.current) return;
      setLogs(res.items);
      setTotalCount(res.totalCount);
      setTotalPages(res.totalPages || 1);
    } catch (err) {
      if (request === sequence.current)
        setError(err instanceof Error ? err.message : 'Không tải được nhật ký.');
    } finally {
      if (request === sequence.current) setLoading(false);
    }
  }, [page, pageSize, actionFilter, targetTypeFilter]);

  useEffect(() => {
    void loadAuditLogs();
    const current = sequence;
    return () => {
      current.current++;
    };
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
        <AdminButton
          variant="secondary"
          size="sm"
          type="button"
          onClick={() => setSelected(log)}
        >
          Chi tiết
        </AdminButton>
      ),
    },
  ];

  return (
    <section className="t-stack">
      <PageHeader
        title="Nhật ký kiểm toán"
        description="Theo dõi các thao tác và thay đổi trong hệ thống."
      />
      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Lọc nhật ký</h2>
            <div className="t-panel-x">Tìm theo loại thao tác hoặc đối tượng.</div>
          </div>
        </div>
        <div className="t-panel-bd">
          <form
            className="filter-row"
            onSubmit={(event) => {
              event.preventDefault();
              setPage(1);
              setActionFilter(actionDraft.trim());
              setTargetTypeFilter(targetDraft.trim());
            }}
          >
            <AdminTextField
              label="Loại thao tác"
              value={actionDraft}
              onChange={(e) => setActionDraft(e.target.value)}
              placeholder="Ví dụ: user.lock, role.assign"
            />
            <AdminTextField
              label="Loại đối tượng"
              value={targetDraft}
              onChange={(e) => setTargetDraft(e.target.value)}
              placeholder="Ví dụ: user, role"
            />
            <AdminButton variant="primary" type="submit" loading={loading}>
              Lọc nhật ký
            </AdminButton>
            {(actionFilter || targetTypeFilter) && (
              <AdminButton
                variant="secondary"
                type="button"
                onClick={() => {
                  setActionDraft('');
                  setTargetDraft('');
                  setActionFilter('');
                  setTargetTypeFilter('');
                  setPage(1);
                }}
              >
                Xóa bộ lọc
              </AdminButton>
            )}
          </form>
        </div>
      </div>

      {error && (
        <DataState
          tone="error"
          description={error}
          action={
            <AdminButton variant="secondary" type="button" onClick={() => void loadAuditLogs()}>
              Thử lại
            </AdminButton>
          }
        />
      )}

      {!error && (
        <DataTable
          title="Nhật ký hệ thống"
          subtitle="Mở chi tiết để xem đầy đủ nội dung và dữ liệu đính kèm."
          actions={
            <AdminButton variant="secondary" type="button" onClick={loadAuditLogs}>
              <RefreshCw className="t-ic t-ic-s" aria-hidden="true" /> Làm mới
            </AdminButton>
          }
          columns={columns}
          rows={logs}
          rowKey={(log) => log.id}
          loading={loading}
          loadingText="Đang tải nhật ký…"
          emptyMessage="Chưa có bản ghi nhật ký phù hợp"
        />
      )}

      {!loading && !error && (
        <Pagination
          page={page}
          pageCount={totalPages}
          onChange={setPage}
          summary={`Trang ${page} / ${totalPages} · ${totalCount.toLocaleString('vi-VN')} bản ghi`}
        />
      )}
      <Modal
        open={selected !== null}
        onClose={() => setSelected(null)}
        title="Chi tiết nhật ký"
        size="wide"
      >
        {selected && (
          <dl className="ws-detail-list">
            <div>
              <dt>Thao tác</dt>
              <dd>{selected.action}</dd>
            </div>
            <div>
              <dt>Thời điểm</dt>
              <dd>{new Date(selected.createdAt).toLocaleString('vi-VN')}</dd>
            </div>
            <div>
              <dt>Người thực hiện</dt>
              <dd>{selected.actorUserId ?? 'Hệ thống / Ẩn danh'}</dd>
            </div>
            <div>
              <dt>Đối tượng</dt>
              <dd>
                {selected.targetType ?? '—'} · {selected.targetId ?? '—'}
              </dd>
            </div>
            <div>
              <dt>Địa chỉ IP</dt>
              <dd>{selected.ipAddress ?? '—'}</dd>
            </div>
            <div>
              <dt>Thiết bị</dt>
              <dd>{selected.userAgent ?? '—'}</dd>
            </div>
            <div>
              <dt>Dữ liệu chi tiết</dt>
              <dd>
                <pre>{selected.metadataJson ?? '{}'}</pre>
              </dd>
            </div>
          </dl>
        )}
      </Modal>
    </section>
  );
}
