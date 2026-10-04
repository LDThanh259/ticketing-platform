import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspacePagination, WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerAttendee, OrganizerAttendeePage } from '../shared/organizerApi';

// ============================================================
// Thành viên = NGƯỜI THAM DỰ của sự kiện (vé đã phát hành), KHÔNG phải thành viên
// tổ chức. Thành viên tổ chức đã có API riêng ở Identity
// (/api/v1/orgs/{orgId}/members) và màn hình riêng ở /admin/orgs — trộn hai khái
// niệm này là lộ danh sách nhân sự tổ chức cho người chỉ có quyền sự kiện.
// ============================================================

const PAGE_SIZE = 20;

const STATUS_FILTERS = [
  { key: '', label: 'Tất cả vé' },
  { key: 'issued', label: 'Còn hiệu lực' },
  { key: 'revoked', label: 'Đã thu hồi' },
] as const;

function formatDateTime(iso?: string | null): string {
  if (!iso) return '—';
  const value = new Date(iso);
  if (Number.isNaN(value.getTime())) return '—';
  return value.toLocaleString('vi-VN', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  });
}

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
  const [data, setData] = useState<OrganizerAttendeePage | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // KHÔNG gọi /overview ở đây: nó cần catalog.events.reports.read, còn route này chỉ cần
  // attendees.read. Tên sự kiện và danh sách suất diễn là tên miền của chính bộ lọc vé nên
  // API đã trả kèm trong response — trước đây gọi overview bị 403 và bị nuốt, khiến
  // người chỉ có quyền thành viên không thấy tên sự kiện lẫn bộ lọc suất diễn.
  const load = useCallback(async () => {
    if (!eventId) return;
    setLoading(true);
    setError(null);
    try {
      setData(await organizerApi.getEventAttendees(eventId, {
        page,
        pageSize: PAGE_SIZE,
        showId: showId || undefined,
        status: (status || undefined) as 'issued' | 'revoked' | undefined,
      }));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể tải danh sách người tham dự.');
    } finally {
      setLoading(false);
    }
  }, [eventId, page, showId, status]);

  useEffect(() => { void load(); }, [load]);

  // Đổi bộ lọc luôn quay về trang 1 — trang 5 của bộ lọc cũ không có ý nghĩa với bộ lọc mới.
  const changeFilter = (apply: () => void) => { apply(); setPage(1); };

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="attendees"
      title={data?.event.title ?? 'Thành viên'}
      subtitle="Người đã mua vé của sự kiện — mỗi dòng là một vé đã phát hành."
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <div className="flex flex-wrap items-center gap-3">
        <div role="group" aria-label="Lọc theo trạng thái vé" className="flex flex-wrap gap-1.5">
          {STATUS_FILTERS.map((filter) => (
            <button
              key={filter.key || 'all'}
              type="button"
              aria-pressed={status === filter.key}
              onClick={() => changeFilter(() => setStatus(filter.key))}
              className={`rounded-lg px-3 py-2 text-xs font-bold transition ${
                status === filter.key
                  ? 'bg-[#22c55e] text-black'
                  : 'bg-[#1c212b] text-[#9ca3af] hover:bg-[#2d323f] hover:text-white'
              }`}
            >
              {filter.label}
            </button>
          ))}
        </div>

        {data && data.shows.length > 1 && (
          <div>
            <label htmlFor="attendee-show" className="sr-only">Lọc theo suất diễn</label>
            <select
              id="attendee-show"
              value={showId}
              onChange={(event) => changeFilter(() => setShowId(event.target.value))}
              className="h-9 rounded-lg border border-[#1f2937] bg-[#1c212b] px-2 text-xs font-semibold text-white"
            >
              <option value="">Tất cả suất diễn</option>
              {data.shows.map((show) => (
                <option key={show.showId} value={show.showId}>
                  {formatDateTime(show.startAt)}
                </option>
              ))}
            </select>
          </div>
        )}
      </div>

      <div className="mt-5">
        {/* "Trang rỗng" và "không có vé" là hai chuyện khác nhau: người dùng có thể đang ở
            trang vượt quá trang cuối. Coi cả hai là "chưa có vé" là nói dối và giấu luôn cả
            phân trang — tức là không có đường quay lại. */}
        <WorkspaceState
          loading={loading}
          error={error}
          isEmpty={!data || data.attendees.totalCount === 0}
          emptyTitle="Chưa có vé nào được phát hành cho sự kiện này."
          emptyHint="Vé chỉ xuất hiện sau khi hệ thống xác nhận thanh toán — giữ chỗ và đơn chờ trả tiền không tính là vé."
          onRetry={load}
        >
          {data && data.attendees.items.length > 0 ? (
            <div className="overflow-x-auto rounded-xl border border-[#1f2937]">
              <table className="w-full min-w-[760px] border-collapse text-left text-xs">
                <caption className="sr-only">Danh sách vé đã phát hành của sự kiện</caption>
                <thead>
                  <tr className="bg-[#1c212b] text-[#9ca3af]">
                    <th scope="col" className="px-3 py-2.5 font-semibold">Người tham dự</th>
                    <th scope="col" className="px-3 py-2.5 font-semibold">Ghế</th>
                    <th scope="col" className="px-3 py-2.5 font-semibold">Thời điểm phát hành</th>
                    <th scope="col" className="px-3 py-2.5 font-semibold">Trạng thái</th>
                    <th scope="col" className="px-3 py-2.5 font-semibold">Check-in</th>
                  </tr>
                </thead>
                <tbody>
                  {data.attendees.items.map((attendee) => (
                    <tr key={attendee.ticketId} className="border-t border-[#1f2937]">
                      <th scope="row" className="px-3 py-2.5 font-medium text-white">
                        {attendeeLabel(attendee)}
                      </th>
                      <td className="px-3 py-2.5 text-[#d1d5db]">{attendee.seatLabel ?? 'Vé không chọn ghế'}</td>
                      <td className="px-3 py-2.5 text-[#9ca3af]">{formatDateTime(attendee.issuedAt)}</td>
                      <td className="px-3 py-2.5">
                        {attendee.status === 0 ? (
                          <span className="rounded-full bg-[#22c55e]/10 px-2 py-0.5 font-bold text-[#22c55e]">
                            Còn hiệu lực
                          </span>
                        ) : (
                          <span
                            title={attendee.revokeReason ?? undefined}
                            className="rounded-full bg-red-500/10 px-2 py-0.5 font-bold text-red-400"
                          >
                            Đã thu hồi
                          </span>
                        )}
                      </td>
                      <td className="px-3 py-2.5 text-[#d1d5db]">{attendee.checkedIn ? 'Đã vào cổng' : 'Chưa check-in'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            // Còn vé nhưng trang này trống — nghĩa là đang ở trang vượt quá trang cuối.
            // Nói đúng nguyên nhân và đưa người dùng về trang hợp lệ, thay vì báo
            // "chưa có vé nào" (đã bịa) hoặc để trắng trơn.
            <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] px-4 py-8 text-center">
              <p className="text-xs text-[#9ca3af]">
                Trang {data?.attendees.pageNumber} không có dòng nào, nhưng sự kiện còn{' '}
                <strong className="text-white">{data?.attendees.totalCount.toLocaleString('vi-VN')}</strong>{' '}
                vé.
              </p>
              <button
                type="button"
                onClick={() => setPage(1)}
                className="mt-3 rounded-lg bg-[#22c55e] px-3.5 py-2 text-xs font-bold text-black transition hover:bg-[#16a34a]"
              >
                Về trang đầu
              </button>
            </div>
          )}
        </WorkspaceState>

        {data && data.attendees.totalCount > 0 && (
          <WorkspacePagination
            page={data.attendees.pageNumber}
            totalPages={data.attendees.totalPages}
            totalCount={data.attendees.totalCount}
            unit="vé đã phát hành"
            onChange={setPage}
          />
        )}
      </div>
    </EventWorkspace>
  );
}