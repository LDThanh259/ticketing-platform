import { useEffect, useMemo, useState } from 'react';
import { ArrowRight, CalendarDays, ClipboardList, RefreshCw } from 'lucide-react';
import { AppLink } from '../../../components/common/AppLink';
import { catalogApi, type CatalogEventDto } from '../../../shared/catalogApi';
import { apiFetch } from '../../../shared/apiClient.v2';
import { useAuth } from '../../../shared/auth';
import {
  EVENT_STATUS_LABELS,
  eventStatusLabel,
  formatCount,
  formatDateTime,
  formatRelative,
} from '../../../admin/catalogLabels';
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
  const { hasPermission } = useAuth();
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
  const categories = useMemo(() => {
    const counts = new Map<string, number>();
    events.forEach((event) => {
      const names = event.categoryNames?.length
        ? event.categoryNames
        : [event.categoryName ?? event.category ?? 'Chưa phân loại'];
      names.forEach((name) => counts.set(name, (counts.get(name) ?? 0) + 1));
    });
    return [...counts].sort((a, b) => b[1] - a[1]).slice(0, 6);
  }, [events]);

  // Danh sách trạng thái lấy từ chính bảng nhãn của Catalog: thêm trạng
  // thái mới ở backend sẽ tự xuất hiện ở đây thay vì bị bỏ sót.
  const statusRows = useMemo(
    () =>
      (Object.keys(EVENT_STATUS_LABELS) as unknown as string[])
        .map((key) => Number(key) as CatalogEventDto['status'])
        .filter((status) => Number.isFinite(status))
        .map((status) => ({
          status,
          label: eventStatusLabel(status),
          count: events.filter((event) => event.status === status).length,
        })),
    [events]
  );

  const busy = eventsLoading || auditLoading;
  const reload = () => setRefreshing((value) => !value);

  return (
    <div className="t-stack ws-dashboard">
      <PageHeader
        title="Tổng quan"
        description="Tình hình sự kiện và hoạt động quản trị gần đây."
        actions={
          <button
            className="btn btn-secondary"
            type="button"
            onClick={reload}
            disabled={busy}
            aria-busy={busy}
          >
            <RefreshCw className={busy ? 't-ic t-spin' : 't-ic'} aria-hidden="true" />
            {busy ? 'Đang tải…' : 'Làm mới'}
          </button>
        }
      />
      <KpiRow>
        <KpiCard
          label="Tổng sự kiện"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(events.length)}
          detail="Tất cả trạng thái"
          icon={<CalendarDays />}
        />
        <KpiCard
          label="Đã xuất bản"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(publishedCount)}
          detail="Sự kiện đang hiển thị"
          icon={<CalendarDays />}
        />
        <KpiCard
          label="Chờ duyệt"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(pending.length)}
          detail="Sự kiện cần xử lý"
          icon={<ClipboardList />}
        />
      </KpiRow>
      <div className="ws-overview-grid">
        <section className="t-panel" aria-labelledby="overview-status-title">
          <div className="t-panel-bd">
            <h2 className="t-panel-t" id="overview-status-title">
              Sự kiện theo trạng thái
            </h2>
            <p className="t-panel-x">
              {eventsError ? 'Không tải được thống kê' : `${events.length} sự kiện trong hệ thống`}
            </p>
            {eventsLoading ? (
              <DataState tone="loading" title="Đang tải thống kê…" />
            ) : eventsError ? (
              <DataState
                tone="error"
                description={eventsError}
                action={
                  <button className="btn" onClick={reload}>
                    Thử lại
                  </button>
                }
              />
            ) : (
              <ul className="ws-status-bars">
                {statusRows.map(({ status, label, count }) => (
                  <li key={status}>
                    <div>
                      <span>{label}</span>
                      <strong>{formatCount(count)}</strong>
                    </div>
                    <meter
                      min={0}
                      max={Math.max(1, events.length)}
                      value={count}
                      aria-label={`${label}: ${count}`}
                      data-status={status}
                    />
                  </li>
                ))}
              </ul>
            )}
            <details className="ws-categories">
              <summary>Theo danh mục</summary>
              {categories.length ? (
                <ul className="t-overview-list">
                  {categories.map(([name, count]) => (
                    <li key={name} className="t-overview-list-row">
                      <span>{name}</span>
                      <strong>{formatCount(count)}</strong>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="t-panel-x">Chưa có danh mục để hiển thị.</p>
              )}
            </details>
          </div>
        </section>
        <section className="t-panel" aria-labelledby="overview-review-title">
          <div className="t-panel-bd">
            <h2 className="t-panel-t" id="overview-review-title">
              Việc cần xử lý
            </h2>
            {eventsLoading ? (
              <DataState tone="loading" />
            ) : pending.length ? (
              <ul className="t-overview-list">
                {pending.slice(0, 5).map((event) => (
                  <li className="t-overview-list-row" key={event.id}>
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
                description={eventsError ?? 'Bạn đã xử lý xong các sự kiện cần duyệt.'}
              />
            )}
            <AppLink className="btn btn-primary ws-wide-button" to="/admin/event-review">
              Xem sự kiện <ArrowRight size={16} aria-hidden="true" />
            </AppLink>
          </div>
        </section>
      </div>
      <section className="t-panel" aria-labelledby="overview-activity-title">
        <div className="t-panel-hd">
          <h2 className="t-panel-t" id="overview-activity-title">
            Hoạt động gần đây
          </h2>
          {canReadAudit && (
            <AppLink className="btn btn-secondary" to="/admin/audit">
              Mở nhật ký <ArrowRight size={16} aria-hidden="true" />
            </AppLink>
          )}
        </div>
        <div className="t-panel-bd">
          {!canReadAudit ? (
            <DataState tone="empty" title="Không có quyền xem nhật ký" />
          ) : auditLoading ? (
            <DataState tone="loading" title="Đang tải nhật ký…" />
          ) : auditError ? (
            <DataState tone="error" description={auditError} />
          ) : audit.length ? (
            <ul className="t-overview-list">
              {audit.map((entry) => (
                <li key={entry.id} className="t-overview-list-row">
                  <span>
                    <strong>{auditSummary(entry)}</strong>
                    <small title={entry.actorUserId}>
                      {entry.actorUserId ? shortId(entry.actorUserId) : 'Hệ thống'}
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
  );
}
