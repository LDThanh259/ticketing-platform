import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { LoadingState } from '../../components/ui/LoadingState';
import { catalogApi, type CatalogEventDto, type EventStatusNumber } from '../../shared/catalogApi';
import { useAuth } from '../../shared/auth';
import { ApiError } from '../../shared/apiTypes';

type ReviewAction = 'approve' | 'reject';
type StatusFilter = 'pending' | 'all' | 'published';
type ReviewDialog = { event: CatalogEventDto; action: ReviewAction };

const STATUS_LABELS: Record<EventStatusNumber, string> = {
  0: 'Nháp',
  1: 'Chờ duyệt',
  2: 'Đã xuất bản',
  3: 'Đã hoàn tất',
  4: 'Đã hủy',
};

const dateFormatter = new Intl.DateTimeFormat('vi-VN', {
  dateStyle: 'medium',
  timeStyle: 'short',
});

function formatDate(value?: string): string {
  if (!value) return '—';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '—' : dateFormatter.format(date);
}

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
  const canReview = canApprove && session?.isMfa === true;
  const [events, setEvents] = useState<CatalogEventDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('pending');
  const [dialog, setDialog] = useState<ReviewDialog | null>(null);
  const [reason, setReason] = useState('');
  const [dialogError, setDialogError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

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
  const publishedCount = useMemo(() => events.filter((event) => event.status === 2).length, [events]);
  const visibleEvents = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    return events.filter((event) => {
      if (statusFilter === 'pending' && event.status !== 1) return false;
      if (statusFilter === 'published' && event.status !== 2) return false;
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
  }, [events, query, statusFilter]);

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
        dialog.event.updatedAt,
      );
      setDialog(null);
      setReason('');
      setNotice(dialog.action === 'approve'
        ? `Đã phê duyệt “${dialog.event.title}”.`
        : `Đã trả “${dialog.event.title}” về trạng thái nháp.`);
      await load();
    } catch (reason) {
      if (reason instanceof ApiError && reason.status === 409) {
        setDialog(null);
        setNotice('Sự kiện đã thay đổi hoặc không còn ở trạng thái chờ duyệt. Danh sách đã được tải lại.');
        await load();
      } else {
        setDialogError(errorMessage(reason, 'Không thể hoàn tất thao tác. Vui lòng thử lại.'));
      }
    } finally {
      setBusyId(null);
    }
  };

  return (
    <section className="event-review-page" aria-labelledby="event-review-title">
      <div className="page-header event-review-header">
        <div className="event-review-heading">
          <span className="event-review-eyebrow">CATALOG OPERATIONS</span>
          <h1 id="event-review-title" className="page-title">Duyệt sự kiện</h1>
          <p>Kiểm tra nội dung và phát hành sự kiện đã gửi từ ban tổ chức.</p>
        </div>
        <button className="btn btn-secondary" type="button" onClick={() => void load()} disabled={loading}>
          {loading ? 'Đang tải…' : '↻ Làm mới'}
        </button>
      </div>

      {canApprove && !canReview && (
        <div className="event-review-mfa" role="status">
          <span className="event-review-mfa-icon" aria-hidden="true">🔐</span>
          <div>
            <strong>Cần xác thực MFA để phê duyệt</strong>
            <p>Đăng nhập lại bằng xác thực hai bước để mở chức năng phê duyệt/từ chối.</p>
          </div>
          <a className="btn btn-secondary" href="/auth?redirect=%2Fadmin%2Fevent-review">Đăng nhập lại</a>
        </div>
      )}
      {!canApprove && (
        <div className="event-review-readonly" role="status">
          Bạn chỉ có quyền xem danh sách. Quyền phê duyệt sự kiện chưa được cấp.
        </div>
      )}

      {notice && <div className="event-review-success" role="status">{notice}</div>}
      {error && (
        <div className="event-review-alert" role="alert">
          <span>{error}</span>
          <button className="btn btn-secondary" type="button" onClick={() => void load()}>Thử lại</button>
        </div>
      )}

      <div className="event-review-summary" aria-label="Tổng quan sự kiện">
        <div className="event-review-stat">
          <span>Chờ duyệt</span>
          <strong>{pendingCount}</strong>
        </div>
        <div className="event-review-stat">
          <span>Đã xuất bản</span>
          <strong>{publishedCount}</strong>
        </div>
        <div className="event-review-stat">
          <span>Tổng sự kiện</span>
          <strong>{events.length}</strong>
        </div>
      </div>

      <section className="card event-review-toolbar" aria-label="Tìm kiếm và lọc sự kiện">
        <label className="form-group event-review-search">
          <span className="form-label">Tìm kiếm</span>
          <input
            className="form-input"
            type="search"
            value={query}
            onChange={(inputEvent) => setQuery(inputEvent.target.value)}
            placeholder="Tên sự kiện, ban tổ chức hoặc danh mục…"
          />
        </label>
        <div className="event-review-filter-group" role="group" aria-label="Lọc theo trạng thái">
          {([
            ['pending', 'Chờ duyệt', pendingCount],
            ['published', 'Đã xuất bản', publishedCount],
            ['all', 'Tất cả', events.length],
          ] as const).map(([value, label, count]) => (
            <button
              key={value}
              className={`event-review-filter ${statusFilter === value ? 'active' : ''}`}
              type="button"
              aria-pressed={statusFilter === value}
              onClick={() => setStatusFilter(value)}
            >
              {label} <span>{count}</span>
            </button>
          ))}
        </div>
      </section>

      {loading ? (
        <div className="event-review-list" aria-busy="true">
          <LoadingState label="Đang tải sự kiện cần duyệt…" />
        </div>
      ) : !error && visibleEvents.length === 0 ? (
        <div className="event-review-empty card">
          <div className="event-review-empty-icon" aria-hidden="true">✓</div>
          <h2>{query ? 'Không tìm thấy sự kiện' : 'Không có sự kiện phù hợp'}</h2>
          <p>{query ? 'Thử xóa từ khóa hoặc chọn bộ lọc khác.' : 'Tất cả sự kiện hiện tại đã được xử lý.'}</p>
        </div>
      ) : (
        <div className="event-review-list" aria-label="Danh sách sự kiện">
          {visibleEvents.map((event) => {
            const showCount = event.shows?.length ?? 0;
            const ticketCount = event.shows?.reduce((total, show) => total + (show.ticketTypes?.length ?? 0), 0) ?? 0;
            const isPending = event.status === 1;
            const isBusy = busyId === event.id;
            return (
              <article className="card event-review-card" key={event.id}>
                <div className="event-review-card-body">
                  <div className="event-review-card-top">
                    <div className="event-review-event-icon" aria-hidden="true">🎪</div>
                    <div className="event-review-title-block">
                      <span className={`event-review-status event-review-status-${event.status}`}>
                        {statusLabel(event.status)}
                      </span>
                      <h2>{event.title}</h2>
                      <p className="event-review-organizer">
                        {event.organizerName || 'Ban tổ chức chưa cung cấp tên'}
                        {event.categoryName ? ` · ${event.categoryName}` : ''}
                      </p>
                    </div>
                  </div>

                  {event.description && <p className="event-review-description">{event.description}</p>}

                  <dl className="event-review-facts">
                    <div>
                      <dt>Thời gian</dt>
                      <dd>{formatDate(event.startAt)} – {formatDate(event.endAt)}</dd>
                    </div>
                    <div>
                      <dt>Hình thức</dt>
                      <dd>{event.mode === 1 ? 'Trực tuyến' : 'Offline'}</dd>
                    </div>
                    <div>
                      <dt>Lịch & vé</dt>
                      <dd>{showCount} suất diễn · {ticketCount} loại vé</dd>
                    </div>
                    <div>
                      <dt>Cập nhật</dt>
                      <dd>{formatDate(event.updatedAt)}</dd>
                    </div>
                  </dl>

                  {event.status === 0 && event.cancelReason && (
                    <p className="event-review-reason"><strong>Lý do trả lại:</strong> {event.cancelReason}</p>
                  )}
                  {event.status === 2 && event.approvedAt && (
                    <p className="event-review-published-at">Đã phê duyệt lúc {formatDate(event.approvedAt)}</p>
                  )}
                </div>

                {isPending && canReview && (
                  <div className="event-review-card-actions">
                    <button
                      className="btn btn-primary"
                      type="button"
                      onClick={() => openDialog(event, 'approve')}
                      disabled={busyId !== null}
                    >
                      Phê duyệt
                    </button>
                    <button
                      className="btn btn-danger"
                      type="button"
                      onClick={() => openDialog(event, 'reject')}
                      disabled={busyId !== null}
                    >
                      {isBusy ? 'Đang xử lý…' : 'Từ chối'}
                    </button>
                  </div>
                )}
              </article>
            );
          })}
        </div>
      )}

      {dialog && (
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
              <button className="event-review-close" type="button" aria-label="Đóng" onClick={closeDialog} disabled={busyId !== null}>
                ×
              </button>
            </div>
            <p className="event-review-dialog-event">
              <strong>{dialog.event.title}</strong><br />
              {formatDate(dialog.event.startAt)} · {dialog.event.mode === 1 ? 'Trực tuyến' : 'Offline'}
            </p>
            {dialog.action === 'approve' ? (
              <p className="event-review-dialog-note">Sau khi phê duyệt, sự kiện sẽ chuyển sang trạng thái <strong>Đã xuất bản</strong>.</p>
            ) : (
              <label className="form-group" htmlFor="event-review-reason">
                <span className="form-label">Lý do từ chối <span aria-hidden="true">*</span></span>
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
                <span className="event-review-field-hint">Lý do sẽ được ghi nhận và gửi cho ban tổ chức.</span>
              </label>
            )}
            {dialogError && <div className="event-review-dialog-error" role="alert">{dialogError}</div>}
            <div className="event-review-modal-actions">
              <button className="btn btn-secondary" type="button" onClick={closeDialog} disabled={busyId !== null}>Hủy</button>
              <button className={`btn ${dialog.action === 'approve' ? 'btn-primary' : 'btn-danger'}`} type="submit" disabled={busyId !== null}>
                {busyId ? 'Đang gửi…' : dialog.action === 'approve' ? 'Xác nhận phê duyệt' : 'Xác nhận từ chối'}
              </button>
            </div>
          </form>
        </div>
      )}
    </section>
  );
}
