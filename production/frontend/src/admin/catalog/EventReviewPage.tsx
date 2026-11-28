import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { ArrowRight, RefreshCw, ShieldCheck } from 'lucide-react';
import { AppLink } from '../../components/common/AppLink';
import { EventDetailView } from './EventDetailView';
import { catalogApi, type CatalogEventDto, type EventStatusNumber } from '../../shared/catalogApi';
import { useAuth } from '../../shared/auth';
import { ApiError } from '../../shared/apiTypes';
import { EVENT_STATUS_LABELS, eventModeLabel, formatDateTime } from '../catalogLabels';
import { DataState, KpiCard, KpiRow, PageHeader, Pagination, StatusBadge } from '../ui';

type ReviewAction = 'approve' | 'reject';
type StatusFilter = 'pending' | 'all' | 'published' | 'draft';
type ReviewDialog = { event: CatalogEventDto; action: ReviewAction };
type SortKey = 'title' | 'startAt' | 'status' | 'organizer';
type SortDir = 'asc' | 'desc';

const STATUS_LABELS: Record<EventStatusNumber, string> = EVENT_STATUS_LABELS;

/** Tông màu badge theo mã trạng thái — chỉ là hình thức, nhãn vẫn lấy từ bảng trên. */
const STATUS_TONES: Record<EventStatusNumber, 'neutral' | 'warning' | 'success' | 'info'> = {
  0: 'neutral',
  1: 'warning',
  2: 'success',
  3: 'info',
  4: 'neutral',
};

const PAGE_SIZES = [10, 20, 50] as const;

function errorMessage(reason: unknown, fallback: string): string {
  if (reason instanceof ApiError) return `${reason.message} (${reason.status})`;
  if (reason instanceof Error && reason.message) return reason.message;
  return fallback;
}

function statusLabel(status: EventStatusNumber): string {
  return STATUS_LABELS[status] ?? 'Không rõ';
}

export function EventReviewPage() {
  const { hasPermission, session } = useAuth();
  const canApprove = hasPermission('catalog.events.approve.global');
  const mfaRequired = session?.privilegedMfaRequired !== false;
  const mfaBlocked = canApprove && mfaRequired && session?.isMfa !== true;
  const canReview = canApprove && !mfaBlocked;
  const [events, setEvents] = useState<CatalogEventDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [category, setCategory] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('all');
  const [dialog, setDialog] = useState<ReviewDialog | null>(null);
  const [reason, setReason] = useState('');
  const [dialogError, setDialogError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  // Sắp xếp + phân trang là thuần phía trình duyệt trên cùng mảng đã tải về;
  // không phát sinh thêm request nào và không đổi request nào.
  const [sortKey, setSortKey] = useState<SortKey>('startAt');
  const [sortDir, setSortDir] = useState<SortDir>('asc');
  const [pageSize, setPageSize] = useState<number>(PAGE_SIZES[0]);
  const [page, setPage] = useState(1);
  // Màn "Chi tiết & chỉnh sửa" mở trên chính bản ghi đang xem — cùng đối tượng
  // `CatalogEventDto` đã tải sẵn, không có request nào mới.
  const [detailId, setDetailId] = useState<string | null>(null);

  const detailEvent = useMemo(
    () => (detailId ? (events.find((event) => event.id === detailId) ?? null) : null),
    [detailId, events]
  );

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setEvents(await catalogApi.getAdminEvents());
    } catch (reason) {
      setError(errorMessage(reason, 'Không thể tải danh sách sự kiện.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const pendingCount = useMemo(() => events.filter((event) => event.status === 1).length, [events]);
  const publishedCount = useMemo(
    () => events.filter((event) => event.status === 2).length,
    [events]
  );
  const visibleEvents = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    return events.filter((event) => {
      if (statusFilter === 'pending' && event.status !== 1) return false;
      if (statusFilter === 'published' && event.status !== 2) return false;
      if (statusFilter === 'draft' && event.status !== 0) return false;
      if (category && !(event.categoryNames ?? [event.categoryName]).includes(category))
        return false;
      if (!term) return true;
      return [
        event.title,
        event.description,
        event.organizerName,
        event.organizerId,
        event.categoryName,
        ...(event.categoryNames ?? []),
      ].some((value) => value?.toLocaleLowerCase('vi-VN').includes(term));
    });
  }, [events, query, statusFilter, category]);

  const sortedEvents = useMemo(() => {
    const direction = sortDir === 'asc' ? 1 : -1;
    const value = (event: CatalogEventDto) => {
      switch (sortKey) {
        case 'title':
          return event.title ?? '';
        case 'organizer':
          return event.organizerName ?? event.organizerId ?? '';
        case 'status':
          return event.status;
        default:
          return new Date(event.startAt).getTime();
      }
    };
    // localeCompare, không so sánh mã điểm: tiêu đề tiếng Việt có dấu, so
    // theo mã điểm sẽ xếp sai so với thứ tự mà aria-sort công bố.
    return [...visibleEvents].sort((left, right) => {
      const a = value(left);
      const b = value(right);
      if (typeof a === 'number' && typeof b === 'number') return (a - b) * direction;
      return String(a).localeCompare(String(b), 'vi-VN') * direction;
    });
  }, [visibleEvents, sortKey, sortDir]);

  const totalPages = Math.max(1, Math.ceil(sortedEvents.length / pageSize));
  const currentPage = Math.min(page, totalPages);
  const pageEvents = sortedEvents.slice((currentPage - 1) * pageSize, currentPage * pageSize);

  const openDialog = (event: CatalogEventDto, action: ReviewAction) => {
    if (!canReview) return;
    setDialog({ event, action });
    setReason('');
    setDialogError(null);
    setNotice(null);
  };

  const closeDialog = () => {
    if (busyId) return;
    setDialog(null);
    setDialogError(null);
  };

  const submitReview = async (formEvent: FormEvent<HTMLFormElement>) => {
    formEvent.preventDefault();
    if (!dialog || !canReview) return;

    const trimmedReason = reason.trim();
    if (dialog.action === 'reject' && !trimmedReason) {
      setDialogError('Vui lòng nhập lý do từ chối.');
      return;
    }

    setBusyId(dialog.event.id);
    setDialogError(null);
    try {
      await catalogApi.reviewEvent(
        dialog.event.id,
        dialog.action === 'approve',
        dialog.action === 'reject' ? trimmedReason : undefined,
        dialog.event.updatedAt
      );
      setDialog(null);
      setReason('');
      setNotice(
        dialog.action === 'approve'
          ? `Đã phê duyệt “${dialog.event.title}”.`
          : `Đã trả “${dialog.event.title}” về trạng thái nháp.`
      );
      await load();
    } catch (reason) {
      if (reason instanceof ApiError && reason.status === 409) {
        setDialog(null);
        setNotice(
          'Sự kiện đã thay đổi hoặc không còn ở trạng thái chờ duyệt. Danh sách đã được tải lại.'
        );
        await load();
      } else {
        setDialogError(errorMessage(reason, 'Không thể hoàn tất thao tác. Vui lòng thử lại.'));
      }
    } finally {
      setBusyId(null);
    }
  };

  if (detailEvent) {
    return (
      <>
        {notice && (
          <div className="event-review-success" role="status" style={{ marginBottom: '18px' }}>
            {notice}
          </div>
        )}
        {error && (
          <div className="event-review-alert" role="alert" style={{ marginBottom: '18px' }}>
            <span>{error}</span>
            <button className="btn btn-secondary" type="button" onClick={() => void load()}>
              Thử lại
            </button>
          </div>
        )}
        <EventDetailView
          event={detailEvent}
          canReview={canReview}
          mfaBlocked={mfaBlocked}
          busy={busyId !== null}
          onBack={() => setDetailId(null)}
          onApprove={() => openDialog(detailEvent, 'approve')}
          onReject={() => openDialog(detailEvent, 'reject')}
        />
        {dialog && renderReviewDialog()}
      </>
    );
  }

  return (
    <section className="t-stack">
      <PageHeader
        eyebrow="Tổng quan & sự kiện"
        title="Duyệt sự kiện"
        description="Tra cứu sự kiện và kiểm tra nội dung trước khi phát hành."
        actions={
          <>
            <button
              className="btn btn-secondary"
              type="button"
              onClick={() => void load()}
              disabled={loading}
            >
              <RefreshCw
                className={loading ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'}
                aria-hidden="true"
              />
              {loading ? 'Đang tải…' : 'Làm mới'}
            </button>
            <AppLink className="btn" to="/admin/dashboard">
              Tổng quan
              <ArrowRight className="t-ic t-ic-s" aria-hidden="true" />
            </AppLink>
          </>
        }
      />

      {mfaBlocked && (
        <div className="event-review-mfa" role="status">
          <span className="event-review-mfa-icon" aria-hidden="true">
            <ShieldCheck className="t-ic" />
          </span>
          <div>
            <strong>Cần xác thực MFA để phê duyệt</strong>
            <p>Đăng nhập lại bằng xác thực hai bước để mở chức năng phê duyệt/từ chối.</p>
          </div>
          <a className="btn btn-secondary" href="/auth?redirect=%2Fadmin%2Fevent-review">
            Đăng nhập lại
          </a>
        </div>
      )}
      {!canApprove && (
        <div className="event-review-readonly" role="status">
          Bạn chỉ có quyền xem danh sách. Quyền phê duyệt sự kiện chưa được cấp.
        </div>
      )}

      {notice && (
        <div className="event-review-success" role="status">
          {notice}
        </div>
      )}
      {error && (
        <div className="event-review-alert" role="alert">
          <span>{error}</span>
          <button className="btn btn-secondary" type="button" onClick={() => void load()}>
            Thử lại
          </button>
        </div>
      )}

      <KpiRow>
        <KpiCard label="Tất cả" value={loading ? '…' : error ? '—' : events.length} />
        <KpiCard label="Chờ duyệt" value={loading ? '…' : error ? '—' : pendingCount} />
        <KpiCard label="Đã xuất bản" value={loading ? '…' : error ? '—' : publishedCount} />
        <KpiCard
          label="Nháp"
          value={loading ? '…' : error ? '—' : events.filter((event) => event.status === 0).length}
        />
      </KpiRow>

      <div className="t-filters">
        <label className="t-fcell">
          Tìm kiếm
          <input
            className="form-input"
            id="event-review-query"
            type="search"
            value={query}
            onChange={(event) => {
              setQuery(event.target.value);
              setPage(1);
            }}
            placeholder="Tìm sự kiện hoặc ban tổ chức"
          />
        </label>
        <label className="t-fcell">
          Trạng thái
          <select
            className="form-select"
            value={statusFilter}
            onChange={(event) => {
              setStatusFilter(event.target.value as StatusFilter);
              setPage(1);
            }}
          >
            <option value="all">Tất cả trạng thái</option>
            <option value="pending">Chờ duyệt {pendingCount}</option>
            <option value="published">Đã xuất bản {publishedCount}</option>
            <option value="draft">Nháp</option>
          </select>
        </label>
        <label className="t-fcell">
          Danh mục
          <select
            className="form-select"
            value={category}
            onChange={(event) => {
              setCategory(event.target.value);
              setPage(1);
            }}
          >
            <option value="">Tất cả danh mục</option>
            {[
              ...new Set(
                events
                  .flatMap((event) => event.categoryNames ?? [event.categoryName])
                  .filter((name): name is string => Boolean(name))
              ),
            ].map((name) => (
              <option key={name}>{name}</option>
            ))}
          </select>
        </label>
      </div>
      <details className="pen-sort-options">
        <summary>Sắp xếp và tùy chọn</summary>
        <label className="pen-muted">
          Sắp xếp
          <select
            className="form-select"
            value={`${sortKey}:${sortDir}`}
            onChange={(event) => {
              const [key, dir] = event.target.value.split(':');
              setSortKey(key as SortKey);
              setSortDir(dir as SortDir);
              setPage(1);
            }}
          >
            <option value="startAt:asc">Ngày diễn ra: sớm nhất</option>
            <option value="startAt:desc">Ngày diễn ra: muộn nhất</option>
            <option value="title:asc">Tên sự kiện: A → Z</option>
            <option value="organizer:asc">Ban tổ chức: A → Z</option>
            <option value="status:asc">Trạng thái</option>
          </select>
        </label>
      </details>
      {loading ? (
        <DataState tone="loading" title="Đang tải sự kiện cần duyệt…" />
      ) : error ? null : pageEvents.length === 0 ? (
        <div className="t-panel">
          <DataState
            tone="empty"
            title={query ? 'Không tìm thấy sự kiện' : 'Không có sự kiện phù hợp'}
            description="Thử xóa từ khóa hoặc chọn bộ lọc khác."
            action={
              <button
                className="btn btn-secondary"
                onClick={() => {
                  setQuery('');
                  setCategory('');
                  setStatusFilter('all');
                }}
              >
                Xóa bộ lọc
              </button>
            }
          />
        </div>
      ) : (
        <>
          <section className="t-panel pen-event-list" aria-label="Danh sách sự kiện">
            <div className="t-panel-hd">
              <div>
                <h2 className="t-panel-t">Danh sách sự kiện</h2>
                <p className="t-panel-x">{sortedEvents.length} sự kiện</p>
              </div>
            </div>
            <table className="t-tbl pen-responsive-table" id="event-review-table">
              <thead>
                <tr>
                  <th>Sự kiện · ban tổ chức</th>
                  <th>Lịch diễn</th>
                  <th>Trạng thái</th>
                  <th>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {pageEvents.map((event) => (
                  <tr key={event.id}>
                    <td>
                      <span className="t-cell-main">{event.title}</span>
                      <div className="t-cell-sub">
                        {event.organizerName || 'Chưa có tên ban tổ chức'}
                      </div>
                    </td>
                    <td>
                      {formatDateTime(event.startAt)}
                      <div className="t-cell-sub">{event.shows?.length ?? 0} suất diễn</div>
                    </td>
                    <td>
                      <StatusBadge tone={STATUS_TONES[event.status]}>
                        {statusLabel(event.status)}
                      </StatusBadge>
                    </td>
                    <td>
                      <button className="pen-detail-link" onClick={() => setDetailId(event.id)}>
                        Chi tiết <ArrowRight size={16} />
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
          <Pagination
            page={currentPage}
            pageCount={totalPages}
            onChange={setPage}
            summary={`${sortedEvents.length} sự kiện · Trang ${currentPage}/${totalPages}`}
          />
          <label className="pen-muted">
            Mỗi trang{' '}
            <select
              value={pageSize}
              onChange={(event) => {
                setPageSize(Number(event.target.value));
                setPage(1);
              }}
            >
              {PAGE_SIZES.map((size) => (
                <option key={size}>{size}</option>
              ))}
            </select>
          </label>
        </>
      )}

      {dialog && renderReviewDialog()}
    </section>
  );

  // Hộp thoại phê duyệt / từ chối — dùng chung cho cả chế độ bảng và chế độ chi tiết.
  function renderReviewDialog() {
    if (!dialog) return null;
    return (
      <div
        className="modal-backdrop event-review-modal-backdrop"
        onMouseDown={(mouseEvent) => {
          if (mouseEvent.target === mouseEvent.currentTarget) closeDialog();
        }}
      >
        <form
          id="event-review-form"
          className="modal event-review-modal"
          role="dialog"
          aria-modal="true"
          aria-labelledby="event-review-dialog-title"
          onSubmit={submitReview}
        >
          <div className="event-review-modal-header">
            <h2 id="event-review-dialog-title">
              {dialog.action === 'approve' ? 'Phê duyệt sự kiện' : 'Từ chối sự kiện'}
            </h2>
            <button
              className="event-review-close"
              type="button"
              aria-label="Đóng"
              onClick={closeDialog}
              disabled={busyId !== null}
            >
              ×
            </button>
          </div>
          <p className="event-review-dialog-event">
            <strong>{dialog.event.title}</strong>
            <br />
            {formatDateTime(dialog.event.startAt)} · {eventModeLabel(dialog.event.mode)}
          </p>
          {dialog.action === 'approve' ? (
            <p className="event-review-dialog-note">
              Sau khi phê duyệt, sự kiện sẽ chuyển sang trạng thái <strong>Đã xuất bản</strong>.
            </p>
          ) : (
            <label className="form-group" htmlFor="event-review-reason">
              <span className="form-label">
                Lý do từ chối <span aria-hidden="true">*</span>
              </span>
              <textarea
                id="event-review-reason"
                className="form-input event-review-textarea"
                rows={4}
                maxLength={1000}
                value={reason}
                onChange={(inputEvent) => setReason(inputEvent.target.value)}
                placeholder="Nêu rõ nội dung cần được bổ sung hoặc chỉnh sửa…"
                disabled={busyId !== null}
              />
              <span className="event-review-field-hint">
                Lý do sẽ được ghi nhận và gửi cho ban tổ chức.
              </span>
            </label>
          )}
          {dialogError && (
            <div className="event-review-dialog-error" role="alert">
              {dialogError}
            </div>
          )}
          <div className="event-review-modal-actions">
            <button
              className="btn btn-secondary"
              type="button"
              onClick={closeDialog}
              disabled={busyId !== null}
            >
              Hủy
            </button>
            <button
              className={`btn ${dialog.action === 'approve' ? 'btn-primary' : 'btn-danger'}`}
              type="submit"
              disabled={busyId !== null}
            >
              {busyId
                ? 'Đang gửi…'
                : dialog.action === 'approve'
                  ? 'Xác nhận phê duyệt'
                  : 'Xác nhận từ chối'}
            </button>
          </div>
        </form>
      </div>
    );
  }
}
