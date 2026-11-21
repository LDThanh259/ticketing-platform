import { useEffect, useMemo, useState } from 'react';
import {
  ArrowRight,
  BarChart3,
  CalendarDays,
  ClipboardList,
  RefreshCw,
} from 'lucide-react';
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
              error instanceof Error ? error.message : 'Không thể tải nhật ký hoạt động.',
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
    <div className="t-stack">
      <PageHeader
        eyebrow="Cổng quản trị"
        title="Tổng quan vận hành"
        description="Số liệu tải trực tiếp từ các dịch vụ quản trị, không qua bộ nhớ đệm."
        actions={
          <button
            className="btn btn-secondary"
            type="button"
            onClick={reload}
            disabled={busy}
            aria-busy={busy}
          >
            <RefreshCw
              className={busy ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'}
              aria-hidden="true"
            />
            {busy ? 'Đang tải…' : 'Làm mới'}
          </button>
        }
      />

      <KpiRow>
        <KpiCard
          label="Chờ duyệt"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(pending.length)}
          detail="Sự kiện cần xử lý"
          icon={<ClipboardList />}
        />
        <KpiCard
          label="Đã xuất bản"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(publishedCount)}
          detail="Sự kiện đang hiển thị"
          icon={<CalendarDays />}
        />
        <KpiCard
          label="Tổng sự kiện"
          value={eventsLoading ? '…' : eventsError ? '—' : formatCount(events.length)}
          detail="Toàn bộ trạng thái"
          icon={<BarChart3 />}
        />
      </KpiRow>

      {eventsError ? (
        <div className="ui-error-banner" role="alert">
          Không tải được thống kê sự kiện: {eventsError}
        </div>
      ) : null}

      <div className="t-grid12">
        <section className="t-panel t-c8" aria-labelledby="overview-category-title">
          <div className="t-panel-hd">
            <div>
              <h2 className="t-panel-t" id="overview-category-title">
                Sự kiện theo danh mục
              </h2>
              <div className="t-panel-x">Tổng hợp từ danh sách sự kiện quản trị.</div>
            </div>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <DataState tone="loading" title="Đang tải danh mục…" />
            ) : categories.length ? (
              <ul className="t-overview-list">
                {categories.map(([name, count]) => (
                  <li key={name} className="t-overview-list-row">
                    <span>{name}</span>
                    <strong>{formatCount(count)}</strong>
                  </li>
                ))}
              </ul>
            ) : (
              <DataState
                tone={eventsError ? 'error' : 'empty'}
                title={eventsError ? 'Không tải được danh mục' : 'Chưa có sự kiện'}
                description={eventsError ?? 'Sau khi tạo sự kiện đầu tiên, danh mục sẽ xuất hiện ở đây.'}
              />
            )}
          </div>
        </section>

        <section className="t-panel t-c4" aria-labelledby="overview-status-title">
          <div className="t-panel-hd">
            <div>
              <h2 className="t-panel-t" id="overview-status-title">
                Theo trạng thái
              </h2>
              <div className="t-panel-x">Số lượng theo trạng thái hiện tại.</div>
            </div>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <DataState tone="loading" title="Đang tải trạng thái…" />
            ) : (
              <ul className="t-overview-list">
                {statusRows.map(({ status, label, count }) => (
                  <li key={status} className="t-overview-list-row">
                    <span>{label}</span>
                    <strong>{formatCount(count)}</strong>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </section>
      </div>

      <div className="t-grid12">
        <section className="t-panel t-c7" aria-labelledby="overview-review-title">
          <div className="t-panel-hd">
            <div>
              <h2 className="t-panel-t" id="overview-review-title">
                Sự kiện cần chú ý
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
                description={eventsError ?? undefined}
              />
            )}
          </div>
        </section>

        <section className="t-panel t-c5" aria-labelledby="overview-activity-title">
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