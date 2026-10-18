import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerInventoryReport } from '../shared/organizerApi';
import { useAuth } from '../shared/auth';
import { useOrganizerLocale } from './OrganizerLocaleContext';

const copy = {
  vi: {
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
    edit: 'Chỉnh sửa hạng vé',
    retry: 'Thử lại',
  },
  en: {
    title: 'Tickets & pricing',
    loading: 'Loading inventory…',
    error: 'Could not load ticket inventory.',
    empty: 'This event has no ticket types.',
    show: 'Show',
    type: 'Ticket type',
    price: 'Price',
    capacity: 'Configured capacity',
    sold: 'Sold',
    held: 'On hold',
    available: 'Available',
    sale: 'Sale window',
    notProvisioned: 'Inventory not provisioned',
    edit: 'Edit ticket types',
    retry: 'Try again',
  },
} as const;

function formatMoney(value: number, currency: string, locale: 'vi' | 'en') {
  return new Intl.NumberFormat(locale === 'en' ? 'en-US' : 'vi-VN', {
    style: 'currency', currency,
  }).format(value);
}

function formatDate(value: string, locale: 'vi' | 'en') {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat(locale === 'en' ? 'en-US' : 'vi-VN', {
    day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit',
  }).format(date);
}

function formatCount(value: number, locale: 'vi' | 'en') {
  return value.toLocaleString(locale === 'en' ? 'en-US' : 'vi-VN');
}

export default function EventTicketsPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const { locale } = useOrganizerLocale();
  const { hasPermission } = useAuth();
  const t = copy[locale];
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
  const rows = data?.ticketTypes ?? [];

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="tickets"
      title={title}
      subtitle={t.title}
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
          <p className="rounded-xl border border-[#1f2937] bg-[#1c212b] px-5 py-8 text-center text-sm text-[#d1d5db]">{t.empty}</p>
        ) : (
          <section aria-label={t.title} className="space-y-3">
            {hasPermission('catalog.tickettypes.manage') && (
              <div className="flex justify-end">
                <button type="button" onClick={() => navigate(`/edit/${encodeURIComponent(eventId)}`)} className="min-h-10 rounded-lg bg-[#22c55e] px-3.5 text-xs font-bold text-black focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#86efac]">{t.edit}</button>
              </div>
            )}
            {rows.map((item) => (
              <article key={`${item.showId}:${item.ticketTypeId}`} className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
                <div className="flex flex-wrap items-start justify-between gap-2">
                  <div className="min-w-0">
                    <h2 className="truncate text-base font-bold text-white">{item.ticketTypeName}</h2>
                    <p className="mt-1 text-xs text-[#cbd5e1]">{t.show}: {formatDate(item.showStartAt, locale)}</p>
                  </div>
                  <span className="text-sm font-semibold tabular-nums text-white">{formatMoney(item.price, item.currency, locale)}</span>
                </div>
                <dl className="mt-4 grid grid-cols-2 gap-3 text-xs sm:grid-cols-4">
                  <div><dt className="text-[#cbd5e1]">{t.capacity}</dt><dd className="mt-1 font-semibold tabular-nums text-white">{formatCount(item.configuredCapacity, locale)}</dd></div>
                  <div><dt className="text-[#cbd5e1]">{t.sold}</dt><dd className="mt-1 font-semibold tabular-nums text-white">{item.inventoryProvisioned ? formatCount(item.inventorySold ?? 0, locale) : '—'}</dd></div>
                  <div><dt className="text-[#cbd5e1]">{t.held}</dt><dd className="mt-1 font-semibold tabular-nums text-white">{item.inventoryProvisioned ? formatCount(item.held ?? 0, locale) : '—'}</dd></div>
                  <div><dt className="text-[#cbd5e1]">{t.available}</dt><dd className="mt-1 font-semibold tabular-nums text-white">{item.inventoryProvisioned ? formatCount(item.available ?? 0, locale) : '—'}</dd></div>
                  <div className="col-span-2 sm:col-span-4"><dt className="text-[#cbd5e1]">{t.sale}</dt><dd className="mt-1 text-white">{formatDate(item.saleStartAt, locale)} – {formatDate(item.saleEndAt, locale)}</dd></div>
                </dl>
                {!item.inventoryProvisioned && <p className="mt-3 text-xs text-amber-100">{t.notProvisioned}</p>}
              </article>
            ))}
          </section>
        ))}
      </WorkspaceState>
      {data && error && <p role="alert" className="mt-3 text-xs text-amber-200">{error} <button type="button" onClick={() => void load()} className="font-bold underline">{t.retry}</button></p>}
    </EventWorkspace>
  );
}
