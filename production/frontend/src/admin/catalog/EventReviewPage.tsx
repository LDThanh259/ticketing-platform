import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  ArrowDown,
  ArrowRight,
  ArrowUp,
  Ban,
  Check,
  Eye,
  Info,
  RefreshCw,
  ShieldCheck,
} from 'lucide-react';
import { LoadingState } from '../../components/ui/LoadingState';
import { AppLink } from '../../components/common/AppLink';
import { EventDetailView } from './EventDetailView';
import { catalogApi, type CatalogEventDto, type EventStatusNumber } from '../../shared/catalogApi';
import { useAuth } from '../../shared/auth';
import { ApiError } from '../../shared/apiTypes';
import { EVENT_STATUS_LABELS, eventModeLabel, formatDateTime } from '../catalogLabels';
import { Modal, PageHeader, Pagination, StatusBadge, TableSkeleton } from '../ui';

type ReviewAction = 'approve' | 'reject';
type StatusFilter = 'pending' | 'all' | 'published';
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

const SORTABLE: { key: SortKey; label: string; className?: string }[] = [
  { key: 'title', label: 'Sự kiện · ban tổ chức' },
  { key: 'organizer', label: 'Ban tổ chức' },
  { key: 'startAt', label: 'Ngày diễn ra', className: 'num' },
  { key: 'status', label: 'Trạng thái' },
];

function errorMessage(reason: unknown, fallback: string): string {
  if (reason instanceof ApiError) return `${reason.message} (${reason.status})`;
  if (reason instanceof Error && reason.message) return reason.message;
  return fallback;
}

function statusLabel(status: EventStatusNumber): string {
  return STATUS_LABELS[status] ?? 'Không rõ';
}

export function EventReviewRoute() {
  const [params, setParams] = useSearchParams();
  const id = params.get('eventId');
  return (
    <EventReviewPage
      key={id}
      initialEventId={id}
      onLeaveDetail={() => {
        if (!id) return;
        const next = new URLSearchParams(params);
        next.delete('eventId');
        setParams(next, { replace: true });
      }}
    />
  );
}

export function EventReviewPage({
  initialEventId = null,
  onLeaveDetail,
}: { initialEventId?: string | null; onLeaveDetail?: () => void } = {}) {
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
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('pending');
  const [dialog, setDialog] = useState<ReviewDialog | null>(null);
  const [reason, setReason] = useState('');
  // Admin quyết tại lúc duyệt: có đưa sự kiện lên slide trang chủ (featured) không.
  // Khởi tạo từ cờ hiện tại của sự kiện; chỉ gửi lên khi phê duyệt.
  const [featured, setFeatured] = useState(false);
  const [dialogError, setDialogError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const submitting = useRef(false);
  // Sắp xếp + phân trang là thuần phía trình duyệt trên cùng mảng đã tải về;
  // không phát sinh thêm request nào và không đổi request nào.
  const [sortKey, setSortKey] = useState<SortKey>('startAt');
  const [sortDir, setSortDir] = useState<SortDir>('asc');
  const [pageSize, setPageSize] = useState<number>(PAGE_SIZES[0]);
  const [page, setPage] = useState(1);
  // Màn "Chi tiết & chỉnh sửa" mở trên chính bản ghi đang xem — cùng đối tượng
  // `CatalogEventDto` đã tải sẵn, không có request nào mới.
  const [detailId, setDetailId] = useState<string | null>(initialEventId);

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

  const toggleSort = (key: SortKey) => {
    if (key === sortKey) {
      setSortDir((current) => (current === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortKey(key);
      setSortDir(key === 'startAt' || key === 'title' ? 'asc' : 'desc');
    }
    setPage(1);
  };

  const openDialog = (event: CatalogEventDto, action: ReviewAction) => {
    if (!canReview) return;
    setDialog({ event, action });
    setReason('');
    setFeatured(event.isFeatured === true);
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
    if (!dialog || !canReview || submitting.current) return;

    const trimmedReason = reason.trim();
    if (dialog.action === 'reject' && !trimmedReason) {
      setDialogError('Vui lòng nhập lý do từ chối.');
      return;
    }

    submitting.current = true;
    setBusyId(dialog.event.id);
    setDialogError(null);
    try {
      await catalogApi.reviewEvent(
        dialog.event.id,
        dialog.action === 'approve',
        dialog.action === 'reject' ? trimmedReason : undefined,
        dialog.event.updatedAt,
        dialog.action === 'approve' ? featured : undefined
      );
      setDialog(null);
      setReason('');
      setNotice(
        dialog.action === 'approve'
          ? featured
            ? `Đã phê duyệt “${dialog.event.title}” và đưa lên slide trang chủ.`
            : `Đã phê duyệt “${dialog.event.title}”.`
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
      submitting.current = false;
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
          onBack={() => {
            setDetailId(null);
            onLeaveDetail?.();
          }}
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
        eyebrow="Vận hành"
        title="Duyệt sự kiện"
        description="Phê duyệt hoặc từ chối sự kiện trước khi xuất bản."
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

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Chờ duyệt</span>
          <strong className="t-kpi-v">{pendingCount}</strong>
          <span className="t-kpi-d">
            {mfaRequired ? 'Cần MFA để phê duyệt' : 'Có thể phê duyệt không cần MFA'}
          </span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Đã xuất bản</span>
          <strong className="t-kpi-v">{publishedCount}</strong>
          <span className="t-kpi-d">Đang bán vé</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Tổng sự kiện</span>
          <strong className="t-kpi-v">{events.length}</strong>
          <span className="t-kpi-d">Toàn bộ trạng thái</span>
        </div>
      </div>

      <div className="t-filters">
        <div className="t-fcell">
          <label className="t-lab" htmlFor="event-review-query">
            Tìm kiếm
          </label>
          <input
            className="form-input"
            id="event-review-query"
            type="search"
            value={query}
            onChange={(inputEvent) => setQuery(inputEvent.target.value)}
            placeholder="Tên sự kiện, ban tổ chức hoặc danh mục…"
            autoComplete="off"
          />
        </div>
        <div className="t-fcell">
          <span className="t-lab" id="event-review-filter-label">
            Trạng thái
          </span>
          <div className="t-seg" role="group" aria-labelledby="event-review-filter-label">
            {(
              [
                ['pending', 'Chờ duyệt', pendingCount],
                ['published', 'Đã xuất bản', publishedCount],
                ['all', 'Tất cả', events.length],
              ] as const
            ).map(([value, label, count]) => (
              <button
                key={value}
                type="button"
                aria-pressed={statusFilter === value}
                onClick={() => {
                  setStatusFilter(value);
                  setPage(1);
                }}
              >
                {label} <span className="t-num">{count}</span>
              </button>
            ))}
          </div>
        </div>
        <div className="t-fcell">
          <span className="t-lab">Kết quả</span>
          <p className="t-hint t-num" style={{ margin: 0, lineHeight: '26px' }}>
            {sortedEvents.length} / {events.length} sự kiện
          </p>
        </div>
        <div className="t-fcell t-fcell-act">
          <button
            className="btn btn-sm"
            type="button"
            disabled={!query && statusFilter === 'pending'}
            onClick={() => {
              setQuery('');
              setStatusFilter('all');
              setPage(1);
            }}
          >
            Xoá lọc
          </button>
        </div>
      </div>

      <div className="t-panel">
        <div className="t-tbl-wrap" role="region" aria-label="Sự kiện" tabIndex={0}>
          <table className="t-tbl" id="event-review-table">
            <caption className="t-sr">Danh sách sự kiện cần duyệt</caption>
            <thead>
              <tr>
                <th style={{ width: 96 }} scope="col">
                  Mã
                </th>
                {SORTABLE.map((column) => {
                  // aria-sort chỉ đặt trên cột đang sắp xếp: `th[aria-sort]` trong
                  // tbx-admin.css tô đậm cả nút lẫn icon, nên đặt "none" cho mọi
                  // cột sẽ làm mọi tiêu đề trông như đang active.
                  const active = sortKey === column.key;
                  return (
                    <th
                      key={column.key}
                      className={column.className}
                      aria-sort={
                        active ? (sortDir === 'asc' ? 'ascending' : 'descending') : undefined
                      }
                      scope="col"
                    >
                      <button
                        className="t-tbl-sort"
                        type="button"
                        onClick={() => toggleSort(column.key)}
                      >
                        {column.label}
                        {active ? (
                          sortDir === 'asc' ? (
                            <ArrowUp size={13} aria-hidden="true" />
                          ) : (
                            <ArrowDown size={13} aria-hidden="true" />
                          )
                        ) : null}
                      </button>
                    </th>
                  );
                })}
                {/* Ô chế độ (Offline/Trực tuyến) là một ô riêng trong thân bảng —
                    phải có tiêu đề tương ứng, nếu không số <th> lệch với số <td>
                    và trình đọc màn hình gán cột sai. */}
                <th style={{ width: 96 }} scope="col">
                  Chế độ
                </th>
                <th style={{ width: 120 }} className="num" scope="col">
                  Lịch &amp; vé
                </th>
                {/* HEAD hiện "Cập nhật" trên mỗi thẻ. Hàng duyệt cần biết
                    sự kiện thay đổi lúc nào, nên giữ lại thành cột riêng. */}
                <th style={{ width: 132 }} className="num" scope="col">
                  Cập nhật
                </th>
                <th style={{ width: 250 }} scope="col">
                  Thao tác
                </th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                // 9 cột: Mã + 4 cột sắp xếp + Chế độ + Lịch & vé + Cập nhật + Thao tác.
                <TableSkeleton cols={9} />
              ) : (
                pageEvents.map((event) => {
                  const showCount = event.shows?.length ?? 0;
                  const ticketCount =
                    event.shows?.reduce(
                      (total, show) => total + (show.ticketTypes?.length ?? 0),
                      0
                    ) ?? 0;
                  const isPending = event.status === 1;
                  const isBusy = busyId === event.id;
                  return (
                    <tr key={event.id}>
                      <td className="t-idc" data-label="Mã sự kiện">
                        {event.id.length > 12 ? `${event.id.slice(0, 12)}…` : event.id}
                      </td>
                      <td data-label="Sự kiện">
                        {/* Tên sự kiện là dữ liệu trong một ô bảng, không phải
                              mục trong dàn ý tài liệu: tối đa 50 <h2>/trang sẽ
                              xoá sạch outline của trang. */}
                        <span
                          className="t-ev-t"
                          style={{ display: 'block', fontSize: 'var(--t-fs-0)' }}
                        >
                          {event.title}
                        </span>
                        <div className="t-ev-s">
                          {event.organizerName || 'Ban tổ chức chưa cung cấp tên'}
                          {event.categoryName ? ` · ${event.categoryName}` : ''}
                        </div>
                        {/* HEAD hiện mô tả trên mỗi thẻ. Ở dạng bảng phải
                              kẹp một dòng, nội dung đầy đủ nằm ở màn Chi tiết. */}
                        {event.description && (
                          <div className="t-ev-s t-ev-d">{event.description}</div>
                        )}
                        {event.status === 0 && event.cancelReason && (
                          <div className="t-ev-s">
                            <strong>Lý do trả lại:</strong> {event.cancelReason}
                          </div>
                        )}
                        {event.status === 2 && event.approvedAt && (
                          <div className="t-ev-s">
                            Đã phê duyệt lúc {formatDateTime(event.approvedAt)}
                          </div>
                        )}
                      </td>
                      <td data-label="Ban tổ chức" className="t-ev-s" style={{ maxWidth: '18ch' }}>
                        {event.organizerName || event.organizerId}
                      </td>
                      <td data-label="Thời gian" className="t-num t-idc">
                        {formatDateTime(event.startAt)}
                        {event.endAt ? ` – ${formatDateTime(event.endAt)}` : ''}
                      </td>
                      <td data-label="Trạng thái">
                        <StatusBadge tone={STATUS_TONES[event.status]}>
                          {statusLabel(event.status)}
                        </StatusBadge>
                        {event.isFeatured && (
                          <span className="t-bd bd-plain" data-kind="featured" title="Đang hiện trên slide trang chủ">
                            ★ Nổi bật
                          </span>
                        )}
                      </td>
                      <td data-label="Hình thức">
                        <span className="t-bd bd-plain" data-kind="mode" data-st={event.mode}>
                          {eventModeLabel(event.mode)}
                        </span>
                      </td>
                      <td data-label="Lịch diễn · loại vé" className="num t-idc">
                        {showCount} · {ticketCount}
                      </td>
                      <td data-label="Cập nhật" className="t-num t-idc">
                        {formatDateTime(event.updatedAt)}
                      </td>
                      <td data-label="Thao tác">
                        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                          <button
                            className="btn btn-sm"
                            type="button"
                            onClick={() => setDetailId(event.id)}
                          >
                            <Eye className="t-ic t-ic-s" aria-hidden="true" />
                            Chi tiết
                          </button>
                          {isPending && canReview ? (
                            <>
                              <button
                                className="btn btn-sm btn-accent"
                                type="button"
                                onClick={() => openDialog(event, 'approve')}
                                disabled={busyId !== null}
                              >
                                <Check className="t-ic t-ic-s" aria-hidden="true" />
                                Phê duyệt
                              </button>
                              <button
                                className="btn btn-sm btn-danger"
                                type="button"
                                onClick={() => openDialog(event, 'reject')}
                                disabled={busyId !== null}
                              >
                                <Ban className="t-ic t-ic-s" aria-hidden="true" />
                                {isBusy ? 'Đang xử lý…' : 'Từ chối'}
                              </button>
                            </>
                          ) : isPending && mfaBlocked ? (
                            <span className="t-hint">Cần MFA</span>
                          ) : isPending && !canApprove ? (
                            <span className="t-hint">Chưa có quyền</span>
                          ) : (
                            <span className="t-hint">—</span>
                          )}
                        </div>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>

          {!loading && !error && pageEvents.length === 0 && (
            <div className="t-empty">
              <Info className="t-ic" aria-hidden="true" />
              <h2>{query ? 'Không tìm thấy sự kiện' : 'Không có sự kiện phù hợp'}</h2>
              <p>
                {query
                  ? 'Thử xóa từ khóa hoặc chọn bộ lọc khác.'
                  : 'Tất cả sự kiện hiện tại đã được xử lý.'}
              </p>
            </div>
          )}
        </div>

        {sortedEvents.length > 0 && (
          <div className="t-pager">
            <Pagination
              page={page}
              pageCount={totalPages}
              onChange={setPage}
              summary={`${sortedEvents.length} sự kiện · Trang ${currentPage}/${totalPages}`}
            />
            <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <span className="t-lab">Mỗi trang</span>
              <select
                className="form-select"
                style={{ width: 72, height: 26, fontSize: 'var(--t-fs-m1)' }}
                value={pageSize}
                onChange={(inputEvent) => {
                  setPageSize(Number(inputEvent.target.value));
                  setPage(1);
                }}
              >
                {PAGE_SIZES.map((size) => (
                  <option key={size} value={size}>
                    {size}
                  </option>
                ))}
              </select>
            </label>
          </div>
        )}
      </div>

      {loading && (
        <div aria-busy="true">
          <LoadingState label="Đang tải sự kiện cần duyệt…" />
        </div>
      )}

      {dialog && renderReviewDialog()}
    </section>
  );

  // Hộp thoại phê duyệt / từ chối — dùng chung cho cả chế độ bảng và chế độ chi tiết.
  function renderReviewDialog() {
    if (!dialog) return null;
    return (
      <Modal
        open
        onClose={closeDialog}
        title={dialog.action === 'approve' ? 'Phê duyệt sự kiện' : 'Từ chối sự kiện'}
        initialFocus="#event-review-cancel"
        footer={
          <>
            <button
              id="event-review-cancel"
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
              form="event-review-form"
              disabled={busyId !== null}
            >
              {busyId
                ? 'Đang gửi…'
                : dialog.action === 'approve'
                  ? 'Xác nhận phê duyệt'
                  : 'Xác nhận từ chối'}
            </button>
          </>
        }
      >
        <form id="event-review-form" onSubmit={submitReview}>
          <p className="event-review-dialog-event">
            <strong>{dialog.event.title}</strong>
            <br />
            {formatDateTime(dialog.event.startAt)} · {eventModeLabel(dialog.event.mode)}
          </p>
          {dialog.action === 'approve' ? (
            <>
              <p className="event-review-dialog-note">
                Sau khi phê duyệt, sự kiện sẽ chuyển sang trạng thái <strong>Đã xuất bản</strong>.
              </p>
              <label className="form-group" htmlFor="event-review-featured">
                <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <input
                    id="event-review-featured"
                    type="checkbox"
                    checked={featured}
                    onChange={(inputEvent) => setFeatured(inputEvent.target.checked)}
                    disabled={busyId !== null}
                  />
                  <span className="form-label" style={{ margin: 0 }}>
                    Đưa lên slide trang chủ (sự kiện nổi bật)
                  </span>
                </span>
                <span className="event-review-field-hint">
                  Sự kiện nổi bật xuất hiện ở slide đầu trang chủ và mục “Sự kiện đặc biệt”.
                  Bỏ chọn để chỉ xuất bản bình thường.
                </span>
              </label>
            </>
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
        </form>
      </Modal>
    );
  }
}
