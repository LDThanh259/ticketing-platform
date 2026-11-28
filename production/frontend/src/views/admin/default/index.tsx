import { useEffect, useMemo, useState } from 'react';
import { ArrowRight, RefreshCw } from 'lucide-react';
import { AppLink } from '../../../components/common/AppLink';
import { catalogApi, type CatalogEventDto } from '../../../shared/catalogApi';
import { apiFetch } from '../../../shared/apiClient.v2';
import { useAuth } from '../../../shared/auth';
import { formatCount, formatDateTime, formatRelative } from '../../../admin/catalogLabels';
import { DataState, KpiCard, KpiRow, PageHeader, StatusBadge } from '../../../admin/ui';

interface AuditLogEntry {
  id: string;
  actorUserId?: string;
  action: string;
  targetType?: string;
  targetId?: string;
  createdAt: string;
}

interface PagedResult<T> {
  items: T[];
  totalCount: number;
}

/** Động từ trong mã hành động (`catalog.event.approve`) → tiếng Việt. */
const AUDIT_VERBS: Record<string, string> = {
  approve: 'duyệt',
  reject: 'từ chối',
  publish: 'xuất bản',
  unpublish: 'thu hồi',
  create: 'tạo',
  update: 'cập nhật',
  delete: 'xóa',
  cancel: 'hủy',
  complete: 'hoàn tất',
  login: 'đăng nhập',
  logout: 'đăng xuất',
  assign: 'gán',
  remove: 'gỡ',
  lock: 'khóa',
  unlock: 'mở khóa',
  disable: 'vô hiệu',
  enable: 'kích hoạt',
  review: 'rà soát',
  reconcile: 'đối soát',
  refund: 'hoàn tiền',
  resolve: 'xử lý',
  reset: 'đặt lại mật khẩu',
};

/**
 * Mã hành động là dữ liệu máy. Bảng này chỉ để người đọc hiểu nhanh,
 * không thay thế nhật ký; gặp mã lạ thì hiện nguyên văn kèm `title`.
 */
function auditSummary(entry: AuditLogEntry): string {
  const segments = entry.action.split('.');
  const verb = AUDIT_VERBS[segments[segments.length - 1]];
  if (!verb) return entry.action;
  return `${verb} ${entry.targetType ?? 'hệ thống'}`;
}

/** Giảm nhiễu GUID: 8 ký tự đầu, đủ để đối chiếu khi cần. */
function shortId(value: string): string {
  return value.length > 8 ? value.slice(0, 8) : value;
}

export default function DashboardDefault() {
  const { hasPermission, session } = useAuth();
  const [userCount, setUserCount] = useState<number | null>(null);
  const canReadUsers = hasPermission('identity.users.read.global');
  const canReadAudit = hasPermission('identity.audit.read.global');
  const [events, setEvents] = useState<CatalogEventDto[]>([]);
  const [audit, setAudit] = useState<AuditLogEntry[]>([]);
  const [eventsLoading, setEventsLoading] = useState(true);
  const [auditLoading, setAuditLoading] = useState(canReadAudit);
  const [eventsError, setEventsError] = useState<string | null>(null);
  const [auditError, setAuditError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    setEventsLoading(true);
    setEventsError(null);
    void catalogApi
      .getAdminEvents(controller.signal)
      .then(setEvents)
      .catch((error: unknown) => {
        if (!controller.signal.aborted)
          setEventsError(error instanceof Error ? error.message : 'Không thể tải dữ liệu sự kiện.');
      })
      .finally(() => {
        if (!controller.signal.aborted) setEventsLoading(false);
      });

    if (canReadAudit) {
      setAuditLoading(true);
      setAuditError(null);
      void apiFetch<PagedResult<AuditLogEntry>>('/api/v1/identity/audit?page=1&pageSize=5', {
        signal: controller.signal,
      })
        .then((result) => setAudit(result.items))
        .catch((error: unknown) => {
          if (!controller.signal.aborted)
            setAuditError(
              error instanceof Error ? error.message : 'Không thể tải nhật ký hoạt động.'
            );
        })
        .finally(() => {
          if (!controller.signal.aborted) setAuditLoading(false);
        });
    } else {
      setAuditLoading(false);
      setAudit([]);
      setAuditError(null);
    }

    return () => controller.abort();
  }, [canReadAudit, refreshing]);

  const pending = useMemo(
    () =>
      events
        // 1 = PendingReview; xem EVENT_STATUS_LABELS.
        .filter((event) => event.status === 1)
        .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt)),
    [events]
  );
  const publishedCount = useMemo(
    () => events.filter((event) => event.status === 2).length,
    [events]
  );
  const statusRows = [
    { label: 'Đã xuất bản', status: 2 },
    { label: 'Chờ duyệt', status: 1 },
    { label: 'Nháp', status: 0 },
    { label: 'Hoàn tất', status: 3 },
    { label: 'Đã hủy', status: 4 },
  ].map((row) => ({ ...row, count: events.filter((event) => event.status === row.status).length }));
  useEffect(() => {
    if (!canReadUsers) return;
    const controller = new AbortController();
    void apiFetch<{ total: number }>('/api/v1/identity/users/search?page=1&pageSize=1', {
      signal: controller.signal,
    })
      .then((result) => setUserCount(result.total))
      .catch(() => {
        if (!controller.signal.aborted) setUserCount(null);
      });
    return () => controller.abort();
  }, [canReadUsers, refreshing]);
  const busy = eventsLoading || auditLoading;
  const reload = () => setRefreshing((value) => !value);

  return (
    <div className="t-stack">
      <PageHeader
        eyebrow="Tổng quan"
        title="Tổng quan"
        description={`Chào ${session?.userName || 'bạn'}, đây là tình hình hệ thống hôm nay.`}
        actions={
          <button
            className="btn btn-secondary"
            type="button"
            onClick={reload}
            disabled={busy}
            aria-busy={busy}
          >
            <RefreshCw className={busy ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'} aria-hidden="true" />
            {busy ? 'Đang tải…' : 'Làm mới'}
          </button>
        }
      />

      <KpiRow>
        <KpiCard
          label="Tổng sự kiện"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(events.length)}
        />
        <KpiCard
          label="Đã xuất bản"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(publishedCount)}
        />
        <KpiCard
          label="Chờ duyệt"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(pending.length)}
        />
        <KpiCard
          label="Tài khoản"
          value={canReadUsers && userCount !== null ? formatCount(userCount) : '—'}
        />
      </KpiRow>

      {eventsError ? (
        <div className="ui-error-banner" role="alert">
          Không tải được thống kê sự kiện: {eventsError}
        </div>
      ) : null}

      <div className="pen-overview-grid">
        <section className="t-panel pen-overview-status" aria-labelledby="overview-status-title">
          <div className="t-panel-hd">
            <h2 className="t-panel-t" id="overview-status-title">
              Sự kiện theo trạng thái
            </h2>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <DataState tone="loading" />
            ) : eventsError ? (
              <DataState tone="error" description={eventsError} />
            ) : (
              <ul className="t-overview-list">
                {statusRows.map((row) => (
                  <li key={row.status} className="t-overview-list-row">
                    <span>{row.label}</span>
                    <div className="pen-bar">
                      <span
                        style={{
                          width: `${events.length ? (row.count / events.length) * 100 : 0}%`,
                        }}
                      />
                    </div>
                    <span>{row.count}</span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </section>
        <section className="t-panel pen-overview-work" aria-labelledby="overview-review-title">
          <div className="t-panel-hd">
            <div>
              <h2 className="t-panel-t" id="overview-review-title">
                Việc cần xử lý
              </h2>
              <div className="t-panel-x">Các sự kiện đang chờ duyệt.</div>
            </div>
            <AppLink className="btn btn-secondary btn-sm" to="/admin/event-review">
              Mở bảng <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
            </AppLink>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <DataState tone="loading" title="Đang tải sự kiện…" />
            ) : pending.length ? (
              <ul className="t-overview-list">
                {pending.slice(0, 5).map((event) => (
                  <li key={event.id} className="t-overview-list-row">
                    {/* Hàng phải bấm được: việc kế tiếp của người dùng là duyệt
                        chính sự kiện này, không phải đi tìm lại trong bảng. */}
                    <AppLink className="t-overview-row-link" to="/admin/event-review">
                      <strong>{event.title}</strong>
                      <small>
                        {event.organizerName || 'Ban tổ chức'} · {formatDateTime(event.createdAt)}
                      </small>
                    </AppLink>
                    <StatusBadge tone="warning">Chờ duyệt</StatusBadge>
                  </li>
                ))}
              </ul>
            ) : (
              <DataState
                tone={eventsError ? 'error' : 'empty'}
                title={eventsError ? 'Không tải được danh sách' : 'Không có sự kiện chờ duyệt'}
                description={eventsError ?? 'Các sự kiện hiện tại đã được xử lý.'}
                action={
                  <AppLink className="btn btn-secondary" to="/admin/event-review">
                    Xem tất cả sự kiện
                  </AppLink>
                }
              />
            )}
          </div>
        </section>

        <section
          className="t-panel pen-overview-activity"
          aria-labelledby="overview-activity-title"
        >
          <div className="t-panel-hd">
            <div>
              <h2 className="t-panel-t" id="overview-activity-title">
                Hoạt động gần đây
              </h2>
              <div className="t-panel-x">Nhật ký kiểm toán mới nhất.</div>
            </div>
            {canReadAudit ? (
              <AppLink className="btn btn-secondary btn-sm" to="/admin/audit">
                Mở nhật ký <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
              </AppLink>
            ) : null}
          </div>
          <div className="t-panel-bd">
            {!canReadAudit ? (
              <DataState
                tone="empty"
                title="Không có quyền xem nhật ký"
                description="Cần quyền identity.audit.read.global để xem hoạt động gần đây."
              />
            ) : auditLoading ? (
              <DataState tone="loading" title="Đang tải nhật ký…" />
            ) : auditError ? (
              <DataState tone="error" title="Không tải được nhật ký" description={auditError} />
            ) : audit.length ? (
              <ul className="t-overview-list">
                {audit.map((entry) => (
                  <li key={entry.id} className="t-overview-list-row">
                    <span title={entry.action}>
                      <strong>{auditSummary(entry)}</strong>
                      <small>
                        {entry.actorUserId ? (
                          <span title={entry.actorUserId}>{shortId(entry.actorUserId)}</span>
                        ) : (
                          'Hệ thống'
                        )}
                      </small>
                    </span>
                    <time dateTime={entry.createdAt} title={formatDateTime(entry.createdAt)}>
                      {formatRelative(entry.createdAt)}
                    </time>
                  </li>
                ))}
              </ul>
            ) : (
              <DataState tone="empty" title="Chưa có hoạt động để hiển thị" />
            )}
          </div>
        </section>
      </div>
    </div>
  );
}
