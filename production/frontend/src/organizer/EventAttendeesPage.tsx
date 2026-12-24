import { DEFAULT_EVENT_TIME_ZONE, formatInEventZone, zoneLabel } from '../shared/eventTime';
import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import EventWorkspace, { WorkspacePagination, WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerAttendee, OrganizerAttendeePage } from '../shared/organizerApi';
import { CheckCircle2, X } from 'lucide-react';
import { OcButton, PrefixSelect, SearchField, StateBlock, StatusBadge } from './ui';

// ============================================================
// Thành viên = NGƯỜI THAM DỰ của sự kiện (vé đã phát hành), KHÔNG phải thành viên
// tổ chức. Thành viên tổ chức đã có API riêng ở Identity
// (/api/v1/orgs/{orgId}/members) và màn hình riêng ở /admin/orgs — trộn hai khái
// niệm này là lộ danh sách nhân sự tổ chức cho người chỉ có quyền sự kiện.
// ============================================================

const PAGE_SIZE = 20;

const STATUS_FILTERS = [
  { key: '', label: 'Tất cả' },
  { key: 'issued', label: 'Còn hiệu lực' },
  { key: 'revoked', label: 'Đã thu hồi' },
] as const;


/**
 * Nhãn hiển thị của người tham dự.
 *
 * Chỉ dùng dữ liệu người dùng được phép thấy (email người mua). TUYỆT ĐỐI không dùng
 * `actorId`/mã đơn làm "tên": đó là định danh kỹ thuật, đưa lên UI sẽ biến bảng dữ liệu thành
 * một danh sách mã khó đọc.
 */
function attendeeLabel(attendee: OrganizerAttendee): string {
  return attendee.buyerEmail?.trim() || 'Người mua không cung cấp email';
}

export default function EventAttendeesPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState<string>('');
  const [showId, setShowId] = useState<string>('');
  // `?q=` giữ trong URL để Tra cứu vé ở tầng tổ chức mở thẳng tới đúng vé.
  const [params, setParams] = useSearchParams();
  const q = params.get('q')?.trim() ?? '';
  const [search, setSearch] = useState(q);
  useEffect(() => { setSearch(q); setPage(1); }, [q]);
  const [data, setData] = useState<OrganizerAttendeePage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const latestRequest = useRef(0);

  // KHÔNG gọi /overview ở đây: nó cần catalog.events.reports.read, còn route này chỉ cần
  // attendees.read. Tên sự kiện và danh sách suất diễn là tên miền của chính bộ lọc vé nên
  // API đã trả kèm trong response — trước đây gọi overview bị 403 và bị nuốt, khiến
  // người chỉ có quyền thành viên không thấy tên sự kiện lẫn bộ lọc suất diễn.
  const load = useCallback(async () => {
    if (!eventId) return;
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    try {
      const next = await organizerApi.getEventAttendees(eventId, {
        page,
        pageSize: PAGE_SIZE,
        showId: showId || undefined,
        status: (status || undefined) as 'issued' | 'revoked' | undefined,
        q: q || undefined,
      });
      if (requestId === latestRequest.current) setData(next);
    } catch (err) {
      if (requestId === latestRequest.current) {
        setError(err instanceof Error ? err.message : 'Không thể tải danh sách người tham dự.');
      }
    } finally {
      if (requestId === latestRequest.current) setLoading(false);
    }
  }, [eventId, page, q, showId, status]);

  useEffect(() => { void load(); }, [load]);

  // Đổi bộ lọc luôn quay về trang 1 — trang 5 của bộ lọc cũ không có ý nghĩa với bộ lọc mới.
  const changeFilter = (apply: () => void) => { apply(); setPage(1); };
  const setQuery = (value: string) => {
    const next = new URLSearchParams(params);
    if (value) next.set('q', value);
    else next.delete('q');
    setParams(next, { replace: true });
  };
  const queryLabel = /^[0-9a-f]{8}-[0-9a-f]{4}-/i.test(q) ? q.slice(0, 8).toUpperCase() : q;
  const filtered = Boolean(status || showId || q);
  const showStarts = new Map((data?.shows ?? []).map((show) => [show.showId, show.startAt]));
  // Giờ hiển thị theo múi giờ của sự kiện, không theo máy người xem.
  const zone = data?.event.timeZone ?? DEFAULT_EVENT_TIME_ZONE;
  const zoneName = zoneLabel(zone, data?.event.startAt);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="attendees"
      title={data?.event.title ?? 'Đang tải sự kiện…'}
      subtitle="Người có vé của sự kiện này, theo suất và trạng thái vé — mỗi dòng là một vé."
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <div className="flex flex-wrap items-center gap-2">
        {data && data.shows.length > 1 && (
          <PrefixSelect
            prefix="Suất diễn"
            aria-label="Lọc theo suất diễn"
            value={showId}
            onChange={(event) => changeFilter(() => setShowId(event.target.value))}
          >
            <option value="">Tất cả suất</option>
            {data.shows.map((show) => (
              <option key={show.showId} value={show.showId}>{formatInEventZone(show.startAt, zone)} {zoneName}</option>
            ))}
          </PrefixSelect>
        )}
        <div role="group" aria-label="Lọc theo trạng thái vé" className="inline-flex gap-0.5 rounded-[10px] border border-[var(--tbx-border)] bg-[var(--tbx-surface-muted)] p-[3px]">
          {STATUS_FILTERS.map((filter) => (
            <button
              key={filter.key || 'all'}
              type="button"
              aria-pressed={status === filter.key}
              onClick={() => changeFilter(() => setStatus(filter.key))}
              className={`h-[30px] rounded-[7px] px-3 text-[13px] transition-colors ${
                status === filter.key
                  ? 'bg-[var(--tbx-surface-elevated)] text-[var(--tbx-ink)]'
                  : 'text-[var(--tbx-text-secondary)] hover:text-[var(--tbx-ink)]'
              }`}
            >
              {filter.label}
            </button>
          ))}
        </div>
        <form
          role="search"
          className="w-full sm:ml-auto sm:w-72"
          onSubmit={(formEvent: FormEvent) => { formEvent.preventDefault(); setQuery(search.trim()); }}
        >
          <SearchField label="Tìm mã vé đầy đủ hoặc ghế" placeholder="Mã vé đầy đủ hoặc ghế" value={search} maxLength={100} onChange={(event) => setSearch(event.target.value)} />
        </form>
      </div>
      {q && (
        <p className="mt-3 inline-flex items-center gap-2 rounded-lg border border-[var(--tbx-border)] bg-[var(--tbx-surface)] py-1 pl-3 pr-1 text-[13px] text-[var(--tbx-text-secondary)]">
          Đang lọc theo <span className="oc-mono font-medium text-[var(--tbx-ink)]">{queryLabel}</span>
          <button type="button" onClick={() => setQuery('')} aria-label="Bỏ lọc theo vé" className="grid h-6 w-6 place-items-center rounded-md hover:bg-[var(--tbx-surface-elevated)]">
            <X className="h-3.5 w-3.5" aria-hidden="true" />
          </button>
        </p>
      )}

      <div className="mt-5">
        {/* "Trang rỗng" và "không có vé" là hai chuyện khác nhau: người dùng có thể đang ở
            trang vượt quá trang cuối. Coi cả hai là "chưa có vé" là nói dối và giấu luôn cả
            phân trang — tức là không có đường quay lại. */}
        <WorkspaceState
          loading={loading && !data}
          error={data ? null : error}
          isEmpty={!data || data.attendees.totalCount === 0}
          emptyTitle={filtered ? 'Không có vé khớp với bộ lọc này.' : 'Chưa có vé nào được phát hành cho sự kiện này.'}
          emptyHint={filtered ? 'Thử mã vé, trạng thái hoặc suất diễn khác.' : 'Vé chỉ xuất hiện sau khi hệ thống xác nhận thanh toán — giữ chỗ và đơn chờ trả tiền không tính là vé.'}
          onRetry={load}
        >
          {data && data.attendees.items.length > 0 ? (
            <div className="oc-panel overflow-x-auto" role="region" aria-label="Bảng vé người tham dự; cuộn ngang để xem toàn bộ cột" tabIndex={0}>
              <table className="oc-table min-w-[860px]" aria-busy={loading}>
                <caption className="sr-only">Danh sách vé đã phát hành của sự kiện</caption>
                <thead>
                  <tr>
                    <th scope="col">Mã vé</th>
                    <th scope="col">Người tham dự</th>
                    <th scope="col">Suất</th>
                    <th scope="col">Ghế</th>
                    <th scope="col">Phát hành ({zoneName})</th>
                    <th scope="col">Trạng thái</th>
                    <th scope="col">Check-in</th>
                  </tr>
                </thead>
                <tbody>
                  {data.attendees.items.map((attendee) => (
                    <tr key={attendee.ticketId}>
                      <td className="oc-mono whitespace-nowrap text-xs"><span title={attendee.ticketId}>{attendee.ticketId.slice(0, 8).toUpperCase()}</span></td>
                      <th scope="row" className="font-normal text-[var(--tbx-ink)]">{attendeeLabel(attendee)}</th>
                      <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-text-secondary)]">{formatInEventZone(showStarts.get(attendee.showId), zone)}</td>
                      <td className="oc-mono text-xs">{attendee.seatLabel?.trim() || <span title="Vé không chọn ghế" className="text-[var(--tbx-muted)]">—</span>}</td>
                      <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-muted)]">{formatInEventZone(attendee.issuedAt, zone)}</td>
                      <td>
                        <span title={attendee.status === 0 ? undefined : attendee.revokeReason ?? undefined}>
                          <StatusBadge tone={attendee.status === 0 ? 'success' : 'neutral'}>{attendee.status === 0 ? 'Còn hiệu lực' : 'Đã thu hồi'}</StatusBadge>
                        </span>
                      </td>
                      <td>
                        {attendee.checkedIn
                          ? <span className="inline-flex items-center gap-1.5 text-[var(--tbx-ink)]"><CheckCircle2 className="h-3.5 w-3.5 text-[var(--tbx-accent)]" aria-hidden="true" />Đã vào cổng</span>
                          : <span className="text-[var(--tbx-muted)]">Chưa</span>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            // Còn vé nhưng trang này trống — nghĩa là đang ở trang vượt quá trang cuối.
            <StateBlock
              kind="empty"
              title={`Trang ${data?.attendees.pageNumber ?? ''} không có dòng nào, nhưng sự kiện còn ${data?.attendees.totalCount.toLocaleString('vi-VN') ?? 0} vé.`}
              action={<OcButton size="sm" onClick={() => setPage(1)}>Về trang đầu</OcButton>}
            />
          )}
        </WorkspaceState>

        {data && loading && <p className="mt-3 text-xs text-[var(--tbx-muted)]" role="status">Đang cập nhật dữ liệu…</p>}
        {data && error && (
          <p className="mt-3 text-xs text-[var(--tbx-warning)]" role="alert">
            {error}{' '}
            <button type="button" onClick={() => void load()} className="underline">Thử lại</button>
          </p>
        )}

        {data && data.attendees.totalCount > 0 && (
          <WorkspacePagination
            page={data.attendees.pageNumber}
            totalPages={data.attendees.totalPages}
            totalCount={data.attendees.totalCount}
            unit="vé đã phát hành"
            pageSize={PAGE_SIZE}
            onChange={setPage}
          />
        )}
      </div>
    </EventWorkspace>
  );
}
