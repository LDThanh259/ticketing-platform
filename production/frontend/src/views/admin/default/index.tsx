import { useEffect, useMemo, useState } from 'react';
import {
  ArrowRight,
  BarChart3,
  CalendarDays,
  ClipboardList,
  CircleDashed,
  RefreshCw,
} from 'lucide-react';
import { AppLink } from '../../../components/common/AppLink';
import { catalogApi, type CatalogEventDto } from '../../../shared/catalogApi';
import { apiFetch } from '../../../shared/apiClient.v2';
import { useAuth } from '../../../shared/auth';
import { eventStatusLabel } from '../../../admin/catalogLabels';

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

const dateTime = new Intl.DateTimeFormat('vi-VN', { dateStyle: 'medium', timeStyle: 'short' });

function eventDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? 'Chưa có thời gian' : dateTime.format(date);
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

  const reload = () => setRefreshing((value) => !value);

  return (
    <section className="t-stack" aria-labelledby="overview-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="overview-title">
            Tổng quan vận hành
          </h2>
          <p className="page-subtitle">Số liệu được tải trực tiếp từ các dịch vụ quản trị.</p>
        </div>
        <button
          className="btn btn-secondary"
          type="button"
          onClick={reload}
          disabled={eventsLoading || auditLoading}
        >
          <RefreshCw className="t-ic t-ic-s" aria-hidden="true" /> Làm mới
        </button>
      </div>

      <div className="t-kpis">
        {[
          {
            label: 'Chờ duyệt',
            value: pending.length,
            note: 'Sự kiện cần xử lý',
            icon: ClipboardList,
          },
          {
            label: 'Đã xuất bản',
            value: publishedCount,
            note: 'Sự kiện đang hiển thị',
            icon: CalendarDays,
          },
          {
            label: 'Tổng sự kiện',
            value: events.length,
            note: 'Toàn bộ trạng thái',
            icon: BarChart3,
          },
        ].map(({ label, value, note, icon: Icon }) => (
          <div className="t-kpi" key={label}>
            <span className="t-kpi-l">{label}</span>
            <strong
              className="t-kpi-v"
              aria-label={
                eventsLoading ? 'Đang tải' : `${value} ${label.toLocaleLowerCase('vi-VN')}`
              }
            >
              {eventsLoading ? '…' : eventsError ? '—' : value.toLocaleString('vi-VN')}
            </strong>
            <span className="t-kpi-d">{note}</span>
            <Icon className="t-overview-kpi-icon" aria-hidden="true" />
          </div>
        ))}
      </div>

      {eventsError && (
        <div className="ui-error-banner" role="alert">
          Không tải được thống kê sự kiện: {eventsError}
        </div>
      )}

      <div className="t-grid12">
        <section className="t-panel t-c8" aria-labelledby="overview-category-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-category-title">
                Sự kiện theo danh mục
              </h3>
              <div className="t-panel-x">Tổng hợp từ danh sách sự kiện quản trị.</div>
            </div>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Đang tải danh mục…</span>
              </div>
            ) : categories.length ? (
              <ul className="t-overview-list">
                {categories.map(([name, count]) => (
                  <li key={name} className="t-overview-list-row">
                    <span>{name}</span>
                    <strong>{count.toLocaleString('vi-VN')}</strong>
                  </li>
                ))}
              </ul>
            ) : (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>{eventsError ? 'Không có dữ liệu để hiển thị' : 'Chưa có sự kiện'}</span>
              </div>
            )}
          </div>
        </section>

        <section className="t-panel t-c4" aria-labelledby="overview-status-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-status-title">
                Theo trạng thái
              </h3>
              <div className="t-panel-x">Số lượng theo trạng thái hiện tại.</div>
            </div>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Đang tải trạng thái…</span>
              </div>
            ) : eventsError ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Không có dữ liệu để hiển thị</span>
              </div>
            ) : (
              <ul className="t-overview-list">
                {[0, 1, 2, 3, 4].map((status) => (
                  <li key={status} className="t-overview-list-row">
                    <span>{eventStatusLabel(status as CatalogEventDto['status'])}</span>
                    <strong>
                      {events
                        .filter((event) => event.status === status)
                        .length.toLocaleString('vi-VN')}
                    </strong>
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
              <h3 className="t-panel-t" id="overview-review-title">
                Sự kiện cần chú ý
              </h3>
              <div className="t-panel-x">Các sự kiện đang chờ duyệt.</div>
            </div>
            <AppLink className="btn btn-secondary btn-sm" to="/admin/event-review">
              Mở bảng <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
            </AppLink>
          </div>
          <div className="t-panel-bd">
            {eventsLoading ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Đang tải sự kiện…</span>
              </div>
            ) : pending.length ? (
              <ul className="t-overview-list">
                {pending.slice(0, 5).map((event) => (
                  <li key={event.id} className="t-overview-list-row">
                    <span>
                      <strong>{event.title}</strong>
                      <small>
                        {event.organizerName || 'Ban tổ chức'} · {eventDate(event.createdAt)}
                      </small>
                    </span>
                    <span className="badge badge-pending">Chờ duyệt</span>
                  </li>
                ))}
              </ul>
            ) : (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>{eventsError ? 'Không thể tải dữ liệu' : 'Không có sự kiện chờ duyệt'}</span>
              </div>
            )}
          </div>
        </section>

        <section className="t-panel t-c5" aria-labelledby="overview-activity-title">
          <div className="t-panel-hd">
            <div>
              <h3 className="t-panel-t" id="overview-activity-title">
                Hoạt động gần đây
              </h3>
              <div className="t-panel-x">Nhật ký kiểm toán mới nhất.</div>
            </div>
            {canReadAudit && (
              <AppLink className="btn btn-secondary btn-sm" to="/admin/audit">
                Mở nhật ký <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
              </AppLink>
            )}
          </div>
          <div className="t-panel-bd">
            {!canReadAudit ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Bạn chưa được cấp quyền xem nhật ký kiểm toán.</span>
              </div>
            ) : auditLoading ? (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Đang tải nhật ký…</span>
              </div>
            ) : auditError ? (
              <div className="t-overview-empty" role="alert">
                <CircleDashed aria-hidden="true" />
                <span>{auditError}</span>
              </div>
            ) : audit.length ? (
              <ul className="t-overview-list">
                {audit.map((entry) => (
                  <li key={entry.id} className="t-overview-list-row">
                    <span>
                      <strong>{entry.action}</strong>
                      <small>
                        {entry.targetType || 'Hệ thống'}
                        {entry.actorUserId ? ` · ${entry.actorUserId}` : ''}
                      </small>
                    </span>
                    <time dateTime={entry.createdAt}>{eventDate(entry.createdAt)}</time>
                  </li>
                ))}
              </ul>
            ) : (
              <div className="t-overview-empty">
                <CircleDashed aria-hidden="true" />
                <span>Chưa có hoạt động để hiển thị</span>
              </div>
            )}
          </div>
        </section>
      </div>

      <section className="t-panel" aria-labelledby="overview-revenue-title">
        <div className="t-panel-hd">
          <div>
            <h3 className="t-panel-t" id="overview-revenue-title">
              Doanh thu toàn nền tảng
            </h3>
            <div className="t-panel-x">Chưa có API tổng hợp doanh thu cấp quản trị.</div>
          </div>
        </div>
        <div className="t-overview-empty">
          <CircleDashed aria-hidden="true" />
          <span>
            Báo cáo doanh thu hiện có được giới hạn theo tổ chức, nên không dùng thay cho số liệu
            toàn nền tảng.
          </span>
        </div>
      </section>
    </section>
  );
}
