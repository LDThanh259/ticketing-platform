import { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { DataState, Modal, PageHeader, Pagination, StatusBadge } from '../ui';
import { formatDateTime } from '../catalogLabels';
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
  const [detail, setDetail] = useState<AuditLogEntryDto | null>(null);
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

  return (
    <section className="t-stack" aria-labelledby="audit-title">
      <PageHeader
        eyebrow="Hệ thống"
        title={<span id="audit-title">Nhật ký kiểm toán</span>}
        description="Tra cứu hoạt động quản trị và thay đổi quyền truy cập."
        actions={
          <button className="btn btn-secondary" onClick={loadAuditLogs}>
            <RefreshCw size={16} /> Làm mới
          </button>
        }
      />
      <div className="pen-toolbar">
        <label>
          Loại thao tác
          <input
            className="form-input"
            value={actionFilter}
            onChange={(e) => {
              setActionFilter(e.target.value);
              setPage(1);
            }}
            placeholder="Tìm loại thao tác"
          />
        </label>
        <label>
          Loại đối tượng
          <input
            className="form-input"
            value={targetTypeFilter}
            onChange={(e) => {
              setTargetTypeFilter(e.target.value);
              setPage(1);
            }}
            placeholder="Mọi đối tượng"
          />
        </label>
      </div>
      {error && <div className="ui-error-banner">{error}</div>}

      <section className="t-panel">
        <div className="t-panel-hd">
          <div>
            <h2 className="t-panel-t">Nhật ký hệ thống</h2>
            <p className="t-panel-x">
              {totalCount.toLocaleString('vi-VN')} bản ghi · Nhật ký chỉ đọc
            </p>
          </div>
        </div>
        {loading ? (
          <DataState tone="loading" title="Đang tải nhật ký…" />
        ) : logs.length === 0 ? (
          <DataState tone="empty" title="Chưa có bản ghi phù hợp" />
        ) : (
          <table className="t-tbl pen-responsive-table">
            <thead>
              <tr>
                <th>Hành động · người thực hiện</th>
                <th>Thời điểm</th>
                <th>Đối tượng</th>
                <th>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {logs.map((log) => (
                <tr key={log.id}>
                  <td data-label="Hành động">
                    <strong>{auditLabel(log.action)}</strong>
                    <div className="t-cell-sub">
                      {log.action} · {log.actorUserId ? log.actorUserId.slice(0, 8) : 'Hệ thống'}
                    </div>
                  </td>
                  <td data-label="Thời điểm">{formatDateTime(log.createdAt)}</td>
                  <td data-label="Đối tượng">
                    <StatusBadge tone="info">{targetLabel(log.targetType)}</StatusBadge>
                  </td>
                  <td data-label="Thao tác">
                    <button className="pen-detail-link" onClick={() => setDetail(log)}>
                      Chi tiết →
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
      <Pagination
        page={page}
        pageCount={totalPages}
        onChange={setPage}
        summary={`${totalCount.toLocaleString('vi-VN')} bản ghi · Trang ${page}`}
      />
      <div className="pen-info">
        Bản ghi không chỉnh sửa. Giữ mã hành động gốc để đối chiếu và mở chi tiết khi cần.
      </div>
      <Modal
        open={detail !== null}
        onClose={() => setDetail(null)}
        title="Chi tiết nhật ký"
        size="wide"
      >
        {detail && (
          <dl className="pen-detail grid gap-4">
            {Object.entries({
              'Hành động': detail.action,
              'Người thực hiện': detail.actorUserId ?? 'Hệ thống',
              'Thời điểm': formatDateTime(detail.createdAt),
              'Loại đối tượng': detail.targetType ?? '—',
              'Mã đối tượng': detail.targetId ?? '—',
              'Địa chỉ IP': detail.ipAddress ?? '—',
              'Trình duyệt': detail.userAgent ?? '—',
            }).map(([label, value]) => (
              <div key={label}>
                <dt className="pen-muted">{label}</dt>
                <dd className="break-all">{value}</dd>
              </div>
            ))}
            <div>
              <dt className="pen-muted">Dữ liệu bổ sung</dt>
              <dd>
                <pre className="whitespace-pre-wrap break-all text-sm">
                  {formatMetadata(detail.metadataJson)}
                </pre>
              </dd>
            </div>
          </dl>
        )}
      </Modal>
    </section>
  );
}

function auditLabel(action: string): string {
  const labels: Record<string, string> = {
    'password.reset': 'Đặt lại mật khẩu',
    'mfa.login': 'Đăng nhập bằng MFA',
    'mfa.enable': 'Bật MFA',
    'mfa.disable': 'Tắt MFA',
    'user.lock': 'Khóa tài khoản',
    'user.unlock': 'Mở khóa tài khoản',
    'role.assign': 'Gán vai trò',
    'permission.assign': 'Gán quyền',
  };
  return labels[action] ?? action;
}
function targetLabel(type?: string): string {
  return (
    (
      {
        user: 'Tài khoản',
        role: 'Vai trò',
        permission: 'Quyền',
        organization: 'Tổ chức',
        event: 'Sự kiện',
      } as Record<string, string>
    )[type ?? ''] ??
    type ??
    'Hệ thống'
  );
}
function formatMetadata(value?: string): string {
  if (!value || value === '{}') return 'Không có dữ liệu bổ sung';
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
}
