import { useCallback, useEffect, useMemo, useState } from 'react';
import { Pencil, RefreshCw } from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerInventoryReport } from '../shared/organizerApi';
import { useAuth } from '../shared/auth';
import { OcButton, PrefixSelect, StateBlock, StatusBadge } from './ui';
import type { BadgeTone } from '../components/arc/badge/badge';

const copy = {
  title: 'Vé & giá',
  loading: 'Đang tải tồn kho…',
  error: 'Không thể tải tồn kho vé.',
  empty: 'Sự kiện chưa có hạng vé.',
  show: 'Suất diễn',
  type: 'Hạng vé',
  price: 'Giá vé',
  capacity: 'Sức chứa cấu hình',
  sold: 'Đã bán',
  held: 'Giữ chỗ',
  available: 'Còn bán',
  sale: 'Thời gian mở bán',
  notProvisioned: 'Tồn kho chưa khởi tạo',
  edit: 'Sửa hạng vé',
  retry: 'Thử lại',
  reload: 'Tải lại',
  allShows: 'Tất cả suất',
  soldOfCapacity: 'Đã bán / sức chứa',
  blocked: 'Khóa',
  status: 'Trạng thái',
  captured: 'Tồn kho lúc',
  note: 'Giá, sức chứa và thời gian mở bán sửa trong trình chỉnh sửa sự kiện.',
  states: { selling: 'Đang bán', soldOut: 'Hết vé', notOpen: 'Chưa mở', closed: 'Đã đóng', pending: 'Chưa cấp tồn kho' },
} as const;

function formatMoney(value: number, currency: string) {
  return new Intl.NumberFormat('vi-VN', {
    style: 'currency', currency,
  }).format(value);
}

function formatDate(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('vi-VN', {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false,
  }).format(date);
}

function formatShort(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  // vi-VN bỏ năm sẽ ra "05-12"; giữ năm để cùng một dạng "12:00 05/12/2026" với mọi trang.
  return new Intl.DateTimeFormat('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }).format(date);
}

type SaleState = 'selling' | 'soldOut' | 'notOpen' | 'closed' | 'pending';
const SALE_TONE: Record<SaleState, BadgeTone> = { selling: 'success', soldOut: 'neutral', notOpen: 'warning', closed: 'neutral', pending: 'neutral' };

function saleState(item: OrganizerInventoryReport['ticketTypes'][number], now: number): SaleState {
  // Hết thời gian mở bán thì là "Đã đóng" dù chưa từng cấp tồn kho (ví dụ early bird đã qua).
  if (!item.inventoryProvisioned) return Date.parse(item.saleEndAt) < now ? 'closed' : 'pending';
  if ((item.available ?? 0) <= 0) return 'soldOut';
  if (Date.parse(item.saleStartAt) > now) return 'notOpen';
  if (Date.parse(item.saleEndAt) < now) return 'closed';
  return 'selling';
}

function formatCount(value: number) {
  return value.toLocaleString('vi-VN');
}

export default function EventTicketsPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const { hasPermission } = useAuth();
  const t = copy;
  const [data, setData] = useState<OrganizerInventoryReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setError(null);
    setData(null);
    try {
      const next = await organizerApi.getEventInventory(eventId, signal);
      if (!signal?.aborted) setData(next);
    } catch (reason) {
      if (!signal?.aborted) setError(reason instanceof Error ? reason.message : t.error);
    } finally {
      if (!signal?.aborted) setLoading(false);
    }
  }, [eventId, t.error]);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const title = data?.event.title ?? t.title;
  const rows = useMemo(() => data?.ticketTypes ?? [], [data]);
  const [showId, setShowId] = useState('');
  const shows = useMemo(() => [...new Map(rows.map((row) => [row.showId, row.showStartAt])).entries()], [rows]);
  const visible = showId ? rows.filter((row) => row.showId === showId) : rows;
  const now = Date.now();

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="tickets"
      title={title}
      subtitle={t.note}
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading && !data}
        error={data ? null : error}
        isEmpty={!data}
        emptyTitle={t.error}
        onRetry={() => void load()}
      >
        {data && (rows.length === 0 ? (
          <StateBlock kind="empty" title={t.empty} />
        ) : (
          <section aria-label={t.title} className="space-y-4">
            <div className="flex flex-wrap items-center gap-2">
              {shows.length > 1 && (
                <PrefixSelect prefix={t.show} value={showId} onChange={(event) => setShowId(event.target.value)}>
                  <option value="">{t.allShows}</option>
                  {shows.map(([id, startAt]) => <option key={id} value={id}>{formatDate(startAt)}</option>)}
                </PrefixSelect>
              )}
              <span className="oc-mono ml-auto text-xs text-[var(--tbx-muted)]">{t.captured} {formatShort(data.capturedAtUtc)}</span>
              <OcButton size="sm" onClick={() => void load()}><RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />{t.reload}</OcButton>
              {hasPermission('catalog.tickettypes.manage') && (
                <OcButton size="sm" onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)}><Pencil className="h-3.5 w-3.5" aria-hidden="true" />{t.edit}</OcButton>
              )}
            </div>
            <div className="oc-panel overflow-x-auto" role="region" aria-label={t.title} tabIndex={0}>
              <table className="oc-table min-w-[960px]">
                <thead><tr>
                  <th scope="col">{t.type}</th>
                  <th scope="col" className="num">{t.price}</th>
                  <th scope="col">{t.soldOfCapacity}</th>
                  <th scope="col" className="num">{t.held}</th>
                  <th scope="col" className="num">{t.available}</th>
                  <th scope="col" className="num">{t.blocked}</th>
                  <th scope="col">{t.sale}</th>
                  <th scope="col">{t.status}</th>
                </tr></thead>
                <tbody>{visible.map((item) => {
                  const state = saleState(item, now);
                  const sold = item.inventorySold ?? 0;
                  const capacity = item.sellableCapacity ?? item.configuredCapacity;
                  const pct = capacity > 0 ? Math.min(100, Math.round((sold / capacity) * 100)) : 0;
                  const count = (value?: number | null) => item.inventoryProvisioned ? formatCount(value ?? 0) : '—';
                  return (
                    <tr key={`${item.showId}:${item.ticketTypeId}`}>
                      <th scope="row" className="font-normal">
                        <span className="font-medium text-[var(--tbx-ink)]">{item.ticketTypeName}</span>
                        {!showId && shows.length > 1 && <span className="oc-mono mt-0.5 block text-xs text-[var(--tbx-muted)]">{formatDate(item.showStartAt)}</span>}
                      </th>
                      <td className="num whitespace-nowrap">{formatMoney(item.price, item.currency)}</td>
                      <td>
                        <span className="oc-mono text-xs text-[var(--tbx-text-secondary)]">{item.inventoryProvisioned ? formatCount(sold) : '—'} / {formatCount(capacity)}</span>
                        <div className="mt-1.5 h-1 w-full max-w-[200px] overflow-hidden rounded-full bg-[var(--tbx-surface-muted)]" role="img" aria-label={`${pct}%`}>
                          <div className={`h-full rounded-full ${state === 'soldOut' ? 'bg-[var(--tbx-muted)]' : 'bg-[var(--tbx-accent)]'}`} style={{ width: `${pct}%` }} />
                        </div>
                      </td>
                      <td className="num">{count(item.held)}</td>
                      <td className="num">{count(item.available)}</td>
                      <td className="num">{count(item.blocked)}</td>
                      <td className="oc-mono whitespace-nowrap text-xs text-[var(--tbx-text-secondary)]">{formatShort(item.saleStartAt)} → {formatShort(item.saleEndAt)}</td>
                      <td><StatusBadge tone={SALE_TONE[state]}>{t.states[state]}</StatusBadge></td>
                    </tr>
                  );
                })}</tbody>
              </table>
            </div>
          </section>
        ))}
      </WorkspaceState>
      {data && error && <p role="alert" className="mt-3 text-xs text-[var(--tbx-warning)]">{error} <button type="button" onClick={() => void load()} className="underline">{t.retry}</button></p>}
    </EventWorkspace>
  );
}
