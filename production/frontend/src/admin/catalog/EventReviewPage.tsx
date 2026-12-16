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
import { AdminButton, AdminCheckbox, AdminSelect, AdminTextArea, AdminTextField } from '../ui/arc';

type ReviewAction = 'approve' | 'reject';
type StatusFilter = 'pending' | 'all' | 'published';
type ReviewDialog = { event: CatalogEventDto; action: ReviewAction };
type BulkFailure = { id: string; title: string; message: string };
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
      initialOrganizerId={params.get('organizerId')}
      onOrganizerChange={(organizerId) => {
        const next = new URLSearchParams(params);
        if (organizerId) next.set('organizerId', organizerId);
        else next.delete('organizerId');
        setParams(next, { replace: true });
      }}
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
  initialOrganizerId = null,
  onOrganizerChange,
  onLeaveDetail,
}: {
  initialEventId?: string | null;
  initialOrganizerId?: string | null;
  onOrganizerChange?: (id: string | null) => void;
  onLeaveDetail?: () => void;
} = {}) {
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
  const [statusFilter, setStatusFilter] = useState<StatusFilter>(
    initialOrganizerId ? 'all' : 'pending'
  );
  const [organizerFilter, setOrganizerFilter] = useState(initialOrganizerId ?? '');
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [bulkEvents, setBulkEvents] = useState<CatalogEventDto[] | null>(null);
  const [bulkProgress, setBulkProgress] = useState<number | null>(null);
  const [bulkFailures, setBulkFailures] = useState<BulkFailure[]>([]);
  const bulkBusy = bulkProgress !== null;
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
    setSelectedIds(new Set());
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

  useEffect(() => {
    setOrganizerFilter(initialOrganizerId ?? '');
    setPage(1);
  }, [initialOrganizerId]);

  // Selection is limited to the current page/filter; hidden rows are never approved.
  useEffect(() => {
    setSelectedIds(new Set());
  }, [query, statusFilter, organizerFilter, page, pageSize, sortKey, sortDir]);

  const organizers = useMemo(() => {
    const groups = new Map<string, { name: string; count: number }>();
    for (const event of events) {
      const current = groups.get(event.organizerId);
      groups.set(event.organizerId, {
        name: current?.name || event.organizerName?.trim() || event.organizerId,
        count: (current?.count ?? 0) + 1,
      });
    }
    return [...groups].sort((a, b) => a[1].name.localeCompare(b[1].name, 'vi-VN'));
  }, [events]);

  const filterOrganizer = (id: string) => {
    setOrganizerFilter(id);
    setPage(1);
    onOrganizerChange?.(id || null);
  };

  const organizerEvents = useMemo(
    () => events.filter((event) => !organizerFilter || event.organizerId === organizerFilter),
    [events, organizerFilter]
  );

  const pendingCount = useMemo(
    () => organizerEvents.filter((event) => event.status === 1).length,
    [organizerEvents]
  );
  const publishedCount = useMemo(
    () => organizerEvents.filter((event) => event.status === 2).length,
    [organizerEvents]
  );
  const visibleEvents = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    return organizerEvents.filter((event) => {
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
  }, [organizerEvents, query, statusFilter]);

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
  const selectableEvents = pageEvents.filter((event) => event.status === 1);
  const selectedEvents = selectableEvents.filter((event) => selectedIds.has(event.id));
  const allSelected =
    selectableEvents.length > 0 && selectedEvents.length === selectableEvents.length;

  const selectPage = (checked: boolean) => {
    setSelectedIds(new Set(checked ? selectableEvents.map((event) => event.id) : []));
  };

  const submitBulkApproval = async (formEvent: FormEvent<HTMLFormElement>) => {
    formEvent.preventDefault();
    if (!bulkEvents?.length || !canReview || submitting.current) return;
    submitting.current = true;
    setBulkProgress(0);
    setBulkFailures([]);
    setNotice(null);
    const failures: BulkFailure[] = [];
    let approved = 0;
    try {
      for (let index = 0; index < bulkEvents.length; index += 1) {
        const event = bulkEvents[index];
        try {
          // Reuse all server publication gates, audit and optimistic concurrency.
          // Undefined featured preserves each event's current setting.
          await catalogApi.reviewEvent(event.id, true, undefined, event.updatedAt, undefined);
          approved += 1;
        } catch (reason) {
          failures.push({
            id: event.id,
            title: event.title,
            message: errorMessage(reason, 'Không thể phê duyệt.'),
          });
          if (!(reason instanceof ApiError) || [401, 403, 429].includes(reason.status)) {
            failures.push(
              ...bulkEvents.slice(index + 1).map((remaining) => ({
                id: remaining.id,
                title: remaining.title,
                message:
                  'Chưa xử lý vì lượt duyệt đã dừng. Kiểm tra kết nối, phiên đăng nhập hoặc quyền trước khi thử lại.',
              }))
            );
            break;
          }
        }
        setBulkProgress(index + 1);
      }
      setBulkEvents(null);
      setBulkFailures(failures);
      setNotice(
        `Đã phê duyệt ${approved}/${bulkEvents.length} sự kiện.${failures.length ? ` ${failures.length} sự kiện chưa được phê duyệt; xem chi tiết bên dưới.` : ''}`
      );
      await load();
    } finally {
      submitting.current = false;
      setBulkProgress(null);
    }
  };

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
            <AdminButton variant="secondary" type="button" onClick={() => void load()}>
              Thử lại
            </AdminButton>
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
            <AdminButton
              variant="secondary"
              type="button"
              onClick={() => void load()}
              loading={loading}
              disabled={bulkBusy}
            >
              <RefreshCw
                className={loading ? 't-ic t-ic-s t-spin' : 't-ic t-ic-s'}
                aria-hidden="true"
              />
              {loading ? 'Đang tải…' : 'Làm mới'}
            </AdminButton>
            <AppLink className="event-review-overview-link" to="/admin/dashboard">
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
          <a className="event-review-login-link" href="/auth?redirect=%2Fadmin%2Fevent-review">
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
          <AdminButton variant="secondary" type="button" onClick={() => void load()}>
            Thử lại
          </AdminButton>
        </div>
      )}

      {bulkFailures.length > 0 && (
        <div className="event-review-alert" role="alert">
          <div>
            <strong>Sự kiện chưa được phê duyệt</strong>
            <ul>
              {bulkFailures.map((failure) => (
                <li key={failure.id}>
                  {failure.title} ({failure.id}): {failure.message}
                </li>
              ))}
            </ul>
          </div>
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
          <strong className="t-kpi-v">{organizerEvents.length}</strong>
          <span className="t-kpi-d">Toàn bộ trạng thái</span>
        </div>
      </div>

      <div className="t-filters">
        <div className="t-fcell">
          <AdminSelect
            id="event-review-organizer"
            label="Ban tổ chức (BTC)"
            value={organizerFilter || '__all'}
            onValueChange={(value) => {
              filterOrganizer(value === '__all' ? '' : value);
              setStatusFilter('all');
            }}
            options={[
              { value: '__all', label: `Tất cả BTC (${events.length} sự kiện)` },
              ...organizers.map(([id, organizer]) => ({
                value: id,
                label: `${organizer.name || id} · ${id} (${organizer.count})`,
              })),
              ...(organizerFilter && !organizers.some(([id]) => id === organizerFilter)
                ? [{ value: organizerFilter, label: `BTC ${organizerFilter} (0)` }]
                : []),
            ]}
          />
        </div>
        <div className="t-fcell">
          <AdminTextField
            id="event-review-query"
            label="Tìm kiếm"
            type="search"
            value={query}
            onChange={(inputEvent) => {
              setQuery(inputEvent.target.value);
              setPage(1);
            }}
            placeholder="Tên sự kiện, ban tổ chức hoặc danh mục…"
            autoComplete="off"
          />
        </div>
        <div className="t-fcell">
          <AdminSelect
            id="event-review-status"
            label="Trạng thái"
            value={statusFilter}
            onValueChange={(value) => {
              setStatusFilter(value as StatusFilter);
              setPage(1);
            }}
            options={(
              [
                ['pending', 'Chờ duyệt', pendingCount],
                ['published', 'Đã xuất bản', publishedCount],
                ['all', 'Tất cả', organizerEvents.length],
              ] as const
            ).map(([value, label, count]) => ({ value, label: `${label} (${count})` }))}
          />
        </div>
        <div className="t-fcell">
          <span className="t-lab">Kết quả</span>
          <p className="t-hint t-num" style={{ margin: 0, lineHeight: '26px' }}>
            {sortedEvents.length} / {organizerEvents.length} sự kiện
          </p>
        </div>
        <div className="t-fcell t-fcell-act">
          <AdminButton
            variant="secondary"
            size="sm"
            type="button"
            disabled={!query && !organizerFilter && statusFilter === 'all'}
            onClick={() => {
              setQuery('');
              filterOrganizer('');
              setStatusFilter('all');
              setPage(1);
            }}
          >
            Xoá lọc
          </AdminButton>
        </div>
      </div>

      <div className="t-panel">
        {canReview && (
          <div className="t-panel-hd" style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
            <AdminCheckbox
              label="Chọn sự kiện chờ duyệt trên trang này"
              checked={allSelected ? true : selectedEvents.length > 0 ? 'indeterminate' : false}
              onCheckedChange={(checked) => selectPage(checked === true)}
              disabled={loading || !!error || bulkBusy || selectableEvents.length === 0}
            />
            <span aria-live="polite">Đã chọn {selectedEvents.length} sự kiện</span>
            <span className="t-hint">Đổi trang hoặc bộ lọc sẽ bỏ chọn.</span>
            <AdminButton
              type="button"
              disabled={loading || !!error || bulkBusy || selectedEvents.length === 0}
              onClick={() => setBulkEvents([...selectedEvents])}
            >
              <Check className="t-ic t-ic-s" aria-hidden="true" />
              Phê duyệt đã chọn ({selectedEvents.length})
            </AdminButton>
            <AdminButton
              type="button"
              variant="ghost"
              disabled={bulkBusy || selectedEvents.length === 0}
              onClick={() => setSelectedIds(new Set())}
            >
              Bỏ chọn
            </AdminButton>
          </div>
        )}
        <div className="t-tbl-wrap" role="region" aria-label="Sự kiện" tabIndex={0}>
          <table className="t-tbl" id="event-review-table">
            <caption className="t-sr">Danh sách sự kiện cần duyệt</caption>
            <thead>
              <tr>
                {canReview && (
                  <th scope="col">
                    <AdminCheckbox
                      aria-label="Chọn tất cả sự kiện chờ duyệt trên trang này"
                      checked={
                        allSelected ? true : selectedEvents.length > 0 ? 'indeterminate' : false
                      }
                      onCheckedChange={(checked) => selectPage(checked === true)}
                      disabled={loading || !!error || bulkBusy || selectableEvents.length === 0}
                    />
                  </th>
                )}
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
                <TableSkeleton cols={canReview ? 10 : 9} />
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
                      {canReview && (
                        <td data-label="Chọn">
                          <AdminCheckbox
                            aria-label={`Chọn sự kiện ${event.title} (${event.id})`}
                            checked={isPending && selectedIds.has(event.id)}
                            disabled={!isPending || loading || !!error || bulkBusy}
                            onCheckedChange={(checked) =>
                              setSelectedIds((current) => {
                                const next = new Set(current);
                                if (checked === true) next.add(event.id);
                                else next.delete(event.id);
                                return next;
                              })
                            }
                          />
                        </td>
                      )}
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
                        <AdminButton
                          type="button"
                          variant="ghost"
                          size="sm"
                          aria-label={`Xem sự kiện của BTC ${event.organizerName || event.organizerId} (${event.organizerId})`}
                          onClick={() => {
                            filterOrganizer(event.organizerId);
                            setStatusFilter('all');
                          }}
                        >
                          {event.organizerName || event.organizerId}
                        </AdminButton>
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
                          <span
                            className="t-bd bd-plain"
                            data-kind="featured"
                            title="Đang hiện trên slide trang chủ"
                          >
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
                          <AdminButton
                            variant="secondary"
                            size="sm"
                            type="button"
                            onClick={() => setDetailId(event.id)}
                          >
                            <Eye className="t-ic t-ic-s" aria-hidden="true" />
                            Chi tiết
                          </AdminButton>
                          {isPending && canReview ? (
                            <>
                              <AdminButton
                                variant="primary"
                                size="sm"
                                type="button"
                                onClick={() => openDialog(event, 'approve')}
                                disabled={busyId !== null}
                              >
                                <Check className="t-ic t-ic-s" aria-hidden="true" />
                                Phê duyệt
                              </AdminButton>
                              <AdminButton
                                variant="danger"
                                size="sm"
                                type="button"
                                onClick={() => openDialog(event, 'reject')}
                                loading={isBusy}
                              >
                                <Ban className="t-ic t-ic-s" aria-hidden="true" />
                                {isBusy ? 'Đang xử lý…' : 'Từ chối'}
                              </AdminButton>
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
              page={currentPage}
              pageCount={totalPages}
              onChange={setPage}
              summary={`${sortedEvents.length} sự kiện · Trang ${currentPage}/${totalPages}`}
            />
            <AdminSelect
              id="event-review-page-size"
              label="Mỗi trang"
              value={String(pageSize)}
              onValueChange={(value) => {
                setPageSize(Number(value) as (typeof PAGE_SIZES)[number]);
                setPage(1);
              }}
              options={PAGE_SIZES.map((size) => ({ value: String(size), label: String(size) }))}
              className="event-review-page-size"
            />
          </div>
        )}
      </div>

      {loading && (
        <div aria-busy="true">
          <LoadingState label="Đang tải sự kiện cần duyệt…" />
        </div>
      )}

      {dialog && renderReviewDialog()}
      {bulkEvents && (
        <Modal
          open
          title={`Phê duyệt ${bulkEvents.length} sự kiện`}
          description="Các sự kiện được chọn sẽ được xuất bản. Giữ nguyên thiết lập nổi bật của từng sự kiện."
          initialFocus="#event-review-bulk-cancel"
          onClose={() => {
            if (!submitting.current) setBulkEvents(null);
          }}
          footer={
            <>
              <AdminButton
                id="event-review-bulk-cancel"
                type="button"
                variant="secondary"
                disabled={bulkBusy}
                onClick={() => setBulkEvents(null)}
              >
                Hủy
              </AdminButton>
              <AdminButton
                type="submit"
                form="event-review-bulk-form"
                disabled={!canReview}
                loading={bulkBusy}
              >
                Xác nhận phê duyệt hàng loạt
              </AdminButton>
            </>
          }
        >
          <form id="event-review-bulk-form" onSubmit={submitBulkApproval}>
            <ul>
              {bulkEvents.map((event) => (
                <li key={event.id}>
                  {event.title} · {event.organizerName || event.organizerId} ({event.id})
                </li>
              ))}
            </ul>
            {bulkProgress !== null && (
              <div>
                <label htmlFor="event-review-bulk-progress">
                  Đã xử lý {bulkProgress}/{bulkEvents.length}
                </label>
                <progress
                  id="event-review-bulk-progress"
                  value={bulkProgress}
                  max={bulkEvents.length}
                />
              </div>
            )}
          </form>
        </Modal>
      )}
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
            <AdminButton
              id="event-review-cancel"
              variant="secondary"
              type="button"
              onClick={closeDialog}
              disabled={busyId !== null}
            >
              Hủy
            </AdminButton>
            <AdminButton
              variant={dialog.action === 'approve' ? 'primary' : 'danger'}
              type="submit"
              form="event-review-form"
              loading={busyId !== null}
            >
              {busyId
                ? 'Đang gửi…'
                : dialog.action === 'approve'
                  ? 'Xác nhận phê duyệt'
                  : 'Xác nhận từ chối'}
            </AdminButton>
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
              <AdminCheckbox
                id="event-review-featured"
                label="Đưa lên slide trang chủ (sự kiện nổi bật)"
                description="Sự kiện nổi bật xuất hiện ở slide đầu trang chủ và mục “Sự kiện đặc biệt”. Bỏ chọn để chỉ xuất bản bình thường."
                checked={featured}
                onCheckedChange={(checked) => setFeatured(checked === true)}
                disabled={busyId !== null}
              />
            </>
          ) : (
            <AdminTextArea
              id="event-review-reason"
              label="Lý do từ chối *"
              className="event-review-textarea"
              rows={4}
              maxLength={1000}
              value={reason}
              onChange={(inputEvent) => setReason(inputEvent.target.value)}
              placeholder="Nêu rõ nội dung cần được bổ sung hoặc chỉnh sửa…"
              disabled={busyId !== null}
              description="Lý do sẽ được ghi nhận và gửi cho ban tổ chức."
            />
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
