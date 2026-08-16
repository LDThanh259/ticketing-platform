import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { Card } from '../../components/card/Card';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
import { InputField } from '../../components/fields/InputField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';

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
      header: 'Timestamp',
      render: (log) => (
        <span style={{ whiteSpace: 'nowrap' }}>{new Date(log.createdAt).toLocaleString()}</span>
      ),
    },
    {
      key: 'action',
      header: 'Action',
      render: (log) => <span className="badge badge-active">{log.action}</span>,
    },
    {
      key: 'actor',
      header: 'Actor User',
      render: (log) => (
        <span style={{ fontSize: '0.85rem', color: 'var(--text-muted)' }}>
          {log.actorUserId ?? 'System / Anonymous'}
        </span>
      ),
    },
    {
      key: 'target',
      header: 'Target',
      render: (log) =>
        log.targetType ? (
          <div>
            <span style={{ fontWeight: 600 }}>{log.targetType}</span>: {log.targetId ?? '—'}
          </div>
        ) : null,
    },
    {
      key: 'metadata',
      header: 'Metadata',
      render: (log) => (
        <code
          style={{
            fontSize: '0.75rem',
            color: '#a7f3d0',
            background: 'rgba(0,0,0,0.3)',
            padding: '0.2rem 0.4rem',
            borderRadius: '4px',
          }}
        >
          {log.metadataJson ?? '{}'}
        </code>
      ),
    },
  ];

  return (
    <div>
      <div className="stat-grid">
        <MiniStatistics
          name="Total Entries"
          value={totalCount.toLocaleString()}
          startContent={<IconBox>📋</IconBox>}
        />
        <MiniStatistics
          name="Total Pages"
          value={totalPages.toLocaleString()}
          startContent={<IconBox>📄</IconBox>}
        />
        <MiniStatistics
          name="Current Page"
          value={page.toLocaleString()}
          startContent={<IconBox>🔎</IconBox>}
        />
      </div>

      <Card>
        <h3 className="card-heading">Filters</h3>
        <div className="filter-row">
          <InputField
            label="Filter Action"
            value={actionFilter}
            onChange={(e) => setActionFilter(e.target.value)}
            placeholder="e.g. user.lock, role.assign"
          />
          <InputField
            label="Filter Target Type"
            value={targetTypeFilter}
            onChange={(e) => setTargetTypeFilter(e.target.value)}
            placeholder="e.g. user, role"
          />
          <button
            className="btn btn-primary"
            onClick={() => {
              setPage(1);
              loadAuditLogs();
            }}
          >
            Search Logs
          </button>
        </div>
      </Card>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Audit Logs Viewer"
        subtitle={`${totalCount.toLocaleString()} entries, page ${page} of ${totalPages}`}
        actions={
          <button className="btn btn-secondary" onClick={loadAuditLogs}>
            🔄 Refresh Logs
          </button>
        }
        columns={columns}
        rows={logs}
        rowKey={(log) => log.id}
        loading={loading}
        loadingText="Loading audit logs..."
        emptyMessage="No audit records found"
      />

      <div className="pagination-footer">
        <span>
          Showing page {page} of {totalPages} ({totalCount} total entries)
        </span>
        <div className="pagination-actions">
          <button
            className="btn btn-secondary"
            disabled={page <= 1}
            onClick={() => setPage((p) => Math.max(1, p - 1))}
          >
            Previous
          </button>
          <button
            className="btn btn-secondary"
            disabled={page >= totalPages}
            onClick={() => setPage((p) => p + 1)}
          >
            Next
          </button>
        </div>
      </div>
    </div>
  );
}
