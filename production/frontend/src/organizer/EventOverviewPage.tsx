import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { CheckCircle2, Receipt, Ticket, TrendingUp } from 'lucide-react';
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
    <div className="min-w-0 rounded-xl border border-[#1f2937] bg-[#1c212b] p-4">
      <div className="flex items-center justify-between gap-3 text-[#9ca3af]">
        <span className="truncate text-xs font-semibold">{label}</span>
        <Icon className="h-4 w-4 shrink-0 text-[#9ca3af]" aria-hidden="true" />
      </div>
      <p className="mt-2 truncate text-2xl font-black text-white tabular-nums">{value}</p>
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
    timeZone: 'UTC',
  });
}

function formatOverviewMoney(amountMinor: number, currency: string): string {
  return formatMinor(amountMinor, currency, currency === 'VND' ? 'vi-VN' : 'en-US');
}

export default function EventOverviewPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const [data, setData] = useState<OrganizerEventOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const latestRequest = useRef(0);

  const load = useCallback(async () => {
    if (!eventId) return;
    const requestId = ++latestRequest.current;
    setLoading(true);
    setError(null);
    try {
      const next = await organizerApi.getEventOverview(eventId);
      if (requestId === latestRequest.current) setData(next);
    } catch (err) {
      if (requestId === latestRequest.current) setError(err instanceof Error ? err.message : 'Không thể tải tổng quan sự kiện.');
    } finally {
      if (requestId === latestRequest.current) setLoading(false);
    }
  }, [eventId]);

  useEffect(() => { void load(); }, [load]);

  const currency = data?.currency ?? 'VND';
  const hasSales =
    (data?.ticketsIssued ?? 0) > 0 ||
    (data?.byShow.length ?? 0) > 0 ||
    (data?.byTicketType.length ?? 0) > 0;
  const totalShowRevenue = data?.byShow.reduce((sum, show) => sum + show.netRevenueMinor, 0) ?? 0;
  const totalTypeTickets = data?.byTicketType.reduce((sum, row) => sum + row.ticketsIssued, 0) ?? 0;
  const checkInRate = data?.ticketsIssued ? Math.round((data.checkedIn / data.ticketsIssued) * 100) : 0;
  const showDates = new Map(data?.byShow.map((show) => [show.showId, show.startAt]) ?? []);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="overview"
      title={data?.event.title ?? 'Đang tải sự kiện…'}
      subtitle={data ? `${formatDateTime(data.event.startAt)} UTC · ${data.event.showCount} suất diễn` : undefined}
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading && !data}
        error={data ? null : error}
        isEmpty={!data}
        emptyTitle="Chưa có dữ liệu tổng quan cho sự kiện này."
        onRetry={load}
      >
        {data && (
          <>
            <div className="space-y-5">
              <header className="flex flex-wrap items-end justify-between gap-4 border-b border-[#1f2937] pb-4">
                <div>
                  <h2 className="text-xl font-black text-white">Tổng quan sự kiện</h2>
                  <p className="mt-1 text-xs text-[#9ca3af]">
                    Số liệu bán vé, check-in và doanh thu đã xác nhận · Mốc giờ UTC.
                  </p>
                </div>
              </header>

              <section aria-label="Chỉ số tổng quan" className="grid grid-cols-2 gap-3 lg:grid-cols-4">
              <KpiCard
                icon={Ticket}
                label="Vé còn hiệu lực"
                value={data.ticketsIssued.toLocaleString('vi-VN')}
                hint="Đã phát hành, chưa thu hồi"
              />
              <KpiCard
                icon={CheckCircle2}
                label="Đã check-in"
                value={`${data.checkedIn.toLocaleString('vi-VN')} / ${data.ticketsIssued.toLocaleString('vi-VN')}`}
                hint={`${checkInRate}% số vé còn hiệu lực đã check-in`}
              />
              <KpiCard
                icon={TrendingUp}
                label="Doanh thu thực"
                value={formatOverviewMoney(data.netRevenueMinor, currency)}
                hint={`Tổng thu ${formatOverviewMoney(data.grossRevenueMinor, currency)} · Hoàn ${formatOverviewMoney(data.refundedRevenueMinor, currency)}`}
              />
              <KpiCard
                icon={Receipt}
                label="Đơn đã thanh toán"
                value={data.paidOrders.toLocaleString('vi-VN')}
                hint={`${data.ticketsRevoked.toLocaleString('vi-VN')} vé đã thu hồi`}
              />
              </section>

              <div className="space-y-4">
                <section className="min-w-0 overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]" aria-labelledby="overview-shows-title">
                  <div className="flex min-h-14 flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] px-4 py-3 sm:px-5">
                    <div>
                      <h3 id="overview-shows-title" className="text-sm font-black text-white">Theo suất diễn</h3>
                      <p className="mt-1 text-xs text-[#9ca3af]">Vé, check-in và tỷ trọng doanh thu thực của từng suất.</p>
                    </div>
                    <span className="text-xs text-[#9ca3af]">{data.byShow.length} suất</span>
                  </div>
                  {data.byShow.length === 0 ? (
                    <div className="grid min-h-44 place-items-center px-5 py-8 text-center text-sm text-[#9ca3af]">
                      Sự kiện chưa có suất diễn nào.
                    </div>
                  ) : (
                    <div className="overflow-x-auto" role="region" aria-label="Bảng theo suất diễn" tabIndex={0}>
                      <table className="w-full min-w-[720px] border-collapse text-left text-xs">
                        <caption className="sr-only">Số vé, lượt check-in và doanh thu theo suất diễn</caption>
                        <thead>
                          <tr className="bg-[#111419] text-[#9ca3af]">
                            <th scope="col" className="px-4 py-3 font-semibold">Suất diễn (UTC)</th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">Vé hiệu lực</th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">Thu hồi</th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">Check-in</th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">Đơn hàng</th>
                            <th scope="col" className="px-4 py-3 text-right font-semibold">Doanh thu</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.byShow.map((show) => (
                            <tr key={show.showId} className="border-t border-[#1f2937]">
                              <th scope="row" className="whitespace-nowrap px-4 py-3 font-medium text-white">
                                {formatDateTime(show.startAt)}
                              </th>
                              <td className="px-3 py-3 text-right tabular-nums text-[#d1d5db]">{show.ticketsIssued}</td>
                              <td className="px-3 py-3 text-right tabular-nums text-[#d1d5db]">{show.ticketsRevoked}</td>
                              <td className="px-3 py-3 text-right tabular-nums text-[#d1d5db]">{show.checkedIn}</td>
                              <td className="px-3 py-3 text-right tabular-nums text-[#d1d5db]">{show.paidOrders}</td>
                              <td className="min-w-44 px-4 py-3 text-right text-white">
                                <div className="whitespace-nowrap font-semibold tabular-nums">
                                  {formatOverviewMoney(show.netRevenueMinor, currency)}
                                </div>
                                <div className="mt-1.5 flex items-center justify-end gap-2">
                                  <div className="h-1.5 w-20 overflow-hidden rounded-full bg-[#111419]" role="img" aria-label={`${totalShowRevenue > 0 ? Math.round((show.netRevenueMinor / totalShowRevenue) * 100) : 0}% tổng doanh thu`}>
                                    <div aria-hidden="true" className="h-full rounded-full bg-[#6b7280]" style={{ width: `${totalShowRevenue > 0 ? Math.max(0, (show.netRevenueMinor / totalShowRevenue) * 100) : 0}%` }} />
                                  </div>
                                  <span className="text-[11px] tabular-nums text-[#9ca3af]">
                                    {totalShowRevenue > 0 ? Math.round((show.netRevenueMinor / totalShowRevenue) * 100) : 0}%
                                  </span>
                                </div>
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </section>

                <section className="min-w-0 overflow-hidden rounded-xl border border-[#1f2937] bg-[#1c212b]" aria-labelledby="overview-ticket-types-title">
                  <div className="flex min-h-14 flex-wrap items-center justify-between gap-3 border-b border-[#1f2937] px-4 py-3 sm:px-5">
                    <div>
                      <h3 id="overview-ticket-types-title" className="text-sm font-black text-white">Theo hạng vé</h3>
                      <p className="mt-1 text-xs text-[#9ca3af]">Số vé và tỷ trọng trên tổng vé còn hiệu lực.</p>
                    </div>
                    <span className="text-xs text-[#9ca3af]">{data.byTicketType.length} hạng</span>
                  </div>
                  {!hasSales || data.byTicketType.length === 0 ? (
                    <div className="grid min-h-44 place-items-center px-5 py-8 text-center text-sm text-[#9ca3af]">
                      Chưa có hạng vé nào được bán.
                    </div>
                  ) : (
                    <div className="overflow-x-auto" role="region" aria-label="Bảng theo hạng vé" tabIndex={0}>
                      <table className="w-full min-w-[520px] border-collapse text-left text-xs">
                        <caption className="sr-only">Số vé và doanh thu theo hạng vé</caption>
                        <thead className="sticky top-0 bg-[#1c212b] text-[#9ca3af]">
                          <tr className="border-b border-[#1f2937]">
                            <th scope="col" className="px-4 py-3 font-semibold">Hạng vé</th>
                            <th scope="col" className="px-3 py-3 text-right font-semibold">Vé hiệu lực</th>
                            <th scope="col" className="px-4 py-3 text-right font-semibold">Doanh thu</th>
                          </tr>
                        </thead>
                        <tbody>
                          {data.byTicketType.map((row) => (
                            <tr key={`${row.showId}-${row.ticketTypeId}`} className="border-b border-[#1f2937] last:border-0">
                              <th scope="row" className="px-4 py-3 font-medium text-white">
                                <span className="block">{row.ticketTypeName}</span>
                                <span className="mt-1 block text-[11px] font-normal text-[#9ca3af]">
                                  {formatDateTime(showDates.get(row.showId))} UTC
                                </span>
                              </th>
                              <td className="px-3 py-3 text-right text-[#d1d5db]">
                                <div className="font-semibold tabular-nums text-white">{row.ticketsIssued.toLocaleString('vi-VN')}</div>
                                <div className="mt-1.5 flex items-center justify-end gap-2">
                                  <div className="h-1.5 w-20 overflow-hidden rounded-full bg-[#111419]" role="img" aria-label={`${totalTypeTickets > 0 ? Math.round((row.ticketsIssued / totalTypeTickets) * 100) : 0}% tổng số vé`}>
                                    <div aria-hidden="true" className="h-full rounded-full bg-[#6b7280]" style={{ width: `${totalTypeTickets > 0 ? (row.ticketsIssued / totalTypeTickets) * 100 : 0}%` }} />
                                  </div>
                                  <span className="text-[11px] tabular-nums text-[#9ca3af]">
                                    {totalTypeTickets > 0 ? Math.round((row.ticketsIssued / totalTypeTickets) * 100) : 0}%
                                  </span>
                                </div>
                              </td>
                              <td className="whitespace-nowrap px-4 py-3 text-right font-semibold tabular-nums text-white">
                                {formatOverviewMoney(row.revenueMinor, currency)}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
                </section>
              </div>

              <p className="text-xs leading-relaxed text-[#9ca3af]">
                Mốc thời gian theo UTC. Vé hiệu lực là vé đã phát hành chưa bị thu hồi. Doanh thu thực
                trừ các khoản hoàn đã được xác nhận; đơn chưa thanh toán không được tính.
              </p>
            </div>
          </>
        )}
      </WorkspaceState>
      {data && loading && <p className="mt-3 text-xs text-[#9ca3af]" role="status">Đang cập nhật dữ liệu…</p>}
      {data && error && (
        <p className="mt-3 text-xs text-amber-400" role="alert">
          {error}{' '}
          <button type="button" onClick={() => void load()} className="font-bold underline">Thử lại</button>
        </p>
      )}
    </EventWorkspace>
  );
}
