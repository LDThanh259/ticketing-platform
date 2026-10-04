import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { CheckCircle2, Ticket, TrendingUp, Users } from 'lucide-react';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerEventOverview } from '../shared/organizerApi';
import { formatMinor } from '../shared/money';

// ============================================================
// Tổng quan sự kiện — mọi chỉ số đến từ API, không có số 0 giả.
// Mỗi thẻ ghi rõ nguồn để người đọc không phải đoán con số từ đâu ra.
// ============================================================

function KpiCard({
  icon: Icon,
  label,
  value,
  hint,
}: {
  icon: typeof Ticket;
  label: string;
  value: string;
  hint: string;
}) {
  return (
    <div className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      <div className="flex items-center gap-2 text-[#9ca3af]">
        <Icon className="h-4 w-4" aria-hidden="true" />
        <span className="text-xs font-semibold">{label}</span>
      </div>
      <p className="mt-2 text-2xl font-black text-white">{value}</p>
      <p className="mt-1 text-xs leading-snug text-[#9ca3af]">{hint}</p>
    </div>
  );
}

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

export default function EventOverviewPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const [data, setData] = useState<OrganizerEventOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!eventId) return;
    setLoading(true);
    setError(null);
    try {
      setData(await organizerApi.getEventOverview(eventId));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Không thể tải tổng quan sự kiện.');
    } finally {
      setLoading(false);
    }
  }, [eventId]);

  useEffect(() => { void load(); }, [load]);

  const currency = data?.currency ?? 'VND';
  const hasSales =
    (data?.ticketsIssued ?? 0) > 0 ||
    (data?.byShow.length ?? 0) > 0 ||
    (data?.byTicketType.length ?? 0) > 0;

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="overview"
      title={data?.event.title ?? 'Tổng quan sự kiện'}
      subtitle={
        data ? `${formatDateTime(data.event.startAt)} · ${data.event.showCount} suất diễn` : undefined
      }
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading}
        error={error}
        isEmpty={!data}
        emptyTitle="Chưa có dữ liệu tổng quan cho sự kiện này."
        onRetry={load}
      >
        {data && (
          <>
            <h2 className="sr-only">Chỉ số tổng quan</h2>
            <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
              <KpiCard
                icon={Ticket}
                label="Vé đã bán"
                value={data.ticketsIssued.toLocaleString('vi-VN')}
                hint="Vé đã phát hành và còn hiệu lực (nguồn Ticketing)."
              />
              <KpiCard
                icon={CheckCircle2}
                label="Đã check-in"
                value={data.checkedIn.toLocaleString('vi-VN')}
                hint="Lượt quét vé được chấp nhận (nguồn Admission)."
              />
              <KpiCard
                icon={TrendingUp}
                label="Doanh thu thực"
                value={formatMinor(data.netRevenueMinor, currency)}
                hint={`Gross ${formatMinor(data.grossRevenueMinor, currency)} − hoàn ${formatMinor(
                  data.refundedRevenueMinor,
                  currency,
                )} (nguồn Booking + Payment).`}
              />
              <KpiCard
                icon={Users}
                label="Đơn đã thanh toán"
                value={data.paidOrders.toLocaleString('vi-VN')}
                hint={`${data.ticketsRevoked.toLocaleString('vi-VN')} vé đã bị thu hồi.`}
              />
            </div>

            <section className="mt-8">
              <h2 className="text-sm font-black text-white">Theo suất diễn</h2>
              {data.byShow.length === 0 ? (
                <p className="mt-3 text-xs text-[#9ca3af]">Sự kiện chưa có suất diễn nào.</p>
              ) : (
                <div className="mt-3 overflow-x-auto rounded-xl border border-[#1f2937]">
                  <table className="w-full min-w-[720px] border-collapse text-left text-xs">
                    <caption className="sr-only">Số vé, lượt check-in và doanh thu theo suất diễn</caption>
                    <thead>
                      <tr className="bg-[#1c212b] text-[#9ca3af]">
                        <th scope="col" className="px-3 py-2.5 font-semibold">Suất diễn</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Vé bán</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đã thu hồi</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Check-in</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Đơn</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Doanh thu thực</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.byShow.map((show) => (
                        <tr key={show.showId} className="border-t border-[#1f2937]">
                          <th scope="row" className="px-3 py-2.5 font-medium text-white">
                            {formatDateTime(show.startAt)}
                          </th>
                          <td className="px-3 py-2.5 text-right text-[#d1d5db]">{show.ticketsIssued}</td>
                          <td className="px-3 py-2.5 text-right text-[#d1d5db]">{show.ticketsRevoked}</td>
                          <td className="px-3 py-2.5 text-right text-[#d1d5db]">{show.checkedIn}</td>
                          <td className="px-3 py-2.5 text-right text-[#d1d5db]">{show.paidOrders}</td>
                          <td className="px-3 py-2.5 text-right text-white">
                            {formatMinor(show.netRevenueMinor, currency)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>

            <section className="mt-8">
              <h2 className="text-sm font-black text-white">Theo hạng vé</h2>
              {!hasSales || data.byTicketType.length === 0 ? (
                <p className="mt-3 text-xs text-[#9ca3af]">Chưa có hạng vé nào được bán.</p>
              ) : (
                <div className="mt-3 overflow-x-auto rounded-xl border border-[#1f2937]">
                  <table className="w-full min-w-[520px] border-collapse text-left text-xs">
                    <caption className="sr-only">Số vé và doanh thu theo hạng vé</caption>
                    <thead>
                      <tr className="bg-[#1c212b] text-[#9ca3af]">
                        <th scope="col" className="px-3 py-2.5 font-semibold">Hạng vé</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Số vé</th>
                        <th scope="col" className="px-3 py-2.5 text-right font-semibold">Doanh thu</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.byTicketType.map((row) => (
                        <tr key={`${row.showId}-${row.ticketTypeId}`} className="border-t border-[#1f2937]">
                          <th scope="row" className="px-3 py-2.5 font-medium text-white">
                            {row.ticketTypeName}
                          </th>
                          <td className="px-3 py-2.5 text-right text-[#d1d5db]">{row.ticketsIssued}</td>
                          <td className="px-3 py-2.5 text-right text-white">
                            {formatMinor(row.revenueMinor, currency)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </section>

            <p className="mt-6 text-xs leading-relaxed text-[#9ca3af]">
              Mọi mốc thời gian theo UTC. Vé đã bán là vé đã phát hành và còn hiệu lực — không suy từ
              sức chứa của hạng vé. Doanh thu thực = tổng đơn đã thanh toán trừ phần đã hoàn mà hệ
              thống đã xác nhận tiền về tới khách. Doanh thu không cộng các giao dịch chưa quyết
              toán.
            </p>
          </>
        )}
      </WorkspaceState>
    </EventWorkspace>
  );
}