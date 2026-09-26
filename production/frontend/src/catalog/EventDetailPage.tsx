import { useEffect, useMemo, useState } from 'react';
import { CalendarDays, ChevronDown, MapPin, Ticket, User } from 'lucide-react';
import { useParams } from 'react-router-dom';
import { catalogApi, type PublicEventDto, type VenueDto } from '../shared/catalogApi';
import { ApiError } from '../shared/apiTypes';
import { type VenueMapDto } from '../shared/mapApi';
import VenueSeatingMapView from '../map/VenueSeatingMapView';
import { formatCurrency, formatEventTimeRange, mediaUrl } from './catalogUtils';
import { LoadingState } from '../components/ui/LoadingState';
import { ErrorState } from '../shared/ErrorState';
import { SafeDescription } from './SafeDescription';
import { SafeImage } from './SafeImage';
import { getCategoryName } from '../shared/eventCategories';

const checkoutReason = 'Chưa thể mua vé tại đây: luồng giữ chỗ và thanh toán Booking/Inventory chưa được tích hợp.';

export default function EventDetailPage() {
  const { id = '' } = useParams<{ id: string }>();
  return <EventDetail key={id} eventId={id} />;
}

function EventDetail({ eventId }: { eventId: string }) {
  const [event, setEvent] = useState<PublicEventDto | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [map, setMap] = useState<VenueMapDto | null>(null);
  const [usingLegacyMap, setUsingLegacyMap] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<'not-found' | 'failed' | null>(null);
  const [attempt, setAttempt] = useState(0);
  const [showId, setShowId] = useState('');

  useEffect(() => {
    const abort = new AbortController();
    setLoading(true);
    setError(null);
    setEvent(null);
    setVenue(null);
    setMap(null);
    catalogApi.getPublicEvent(eventId, abort.signal).then((value) => {
      if (abort.signal.aborted) return;
      if (value.status !== 2 && value.status !== 3) {
        setError('not-found');
        return;
      }
      setEvent(value);
      setShowId(value.shows[0]?.id ?? '');
      if (value.venueId) {
        catalogApi.getVenue(value.venueId, abort.signal).then((result) => {
          if (!abort.signal.aborted) setVenue(result);
        }).catch(() => { /* Optional public venue read. */ });
        // Map resolution starts with the selected show's immutable snapshot below;
        // only the explicit legacy/unassigned endpoint may return a mutable venue map.
      }
    }).catch((err: unknown) => {
      if (!abort.signal.aborted) setError(err instanceof ApiError && err.status === 404 ? 'not-found' : 'failed');
    }).finally(() => {
      if (!abort.signal.aborted) setLoading(false);
    });
    return () => abort.abort();
  }, [eventId, attempt]);

  const selectedShow = event?.shows.find((show) => show.id === showId) ?? event?.shows[0];

  useEffect(() => {
    const selectedShowId = selectedShow?.id;
    if (!selectedShowId || event?.mode === 1) {
      setMap(null);
      setUsingLegacyMap(false);
      return;
    }
    const abort = new AbortController();
    setMap(null);
    setUsingLegacyMap(false);
    catalogApi.getPublicShowMap(selectedShowId, abort.signal)
      .then(async (snapshot) => {
        if (abort.signal.aborted) return;
        if (snapshot) {
          setMap(snapshot);
          return;
        }
        const legacyMap = await catalogApi.getPublicLegacyShowMap(selectedShowId, abort.signal);
        if (!abort.signal.aborted) {
          setMap(legacyMap);
          setUsingLegacyMap(legacyMap !== null);
        }
      })
      .catch(() => {
        if (!abort.signal.aborted) {
          setMap(null);
          setUsingLegacyMap(false);
        }
      });
    return () => abort.abort();
  }, [event?.mode, selectedShow?.id]);
  const minPrice = useMemo(() => {
    const prices = event?.shows.flatMap((show) => show.ticketTypes.map((ticket) => ticket.price)) ?? [];
    return prices.length ? Math.min(...prices) : null;
  }, [event]);

  if (loading) return <main className="page"><LoadingState label="Đang tải sự kiện..." /></main>;
  if (error === 'not-found') return (
    <main className="mx-auto max-w-page px-4 py-16 text-center">
      <h1 className="text-2xl font-bold">404 — Không tìm thấy sự kiện</h1>
      <p>Sự kiện không tồn tại hoặc chưa được công khai.</p>
    </main>
  );
  if (error || !event) return <main className="page"><ErrorState onRetry={() => setAttempt((n) => n + 1)} /></main>;

  const location = event.mode === 1 ? 'Sự kiện online' : venue
    ? [venue.name, venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean).join(', ')
    : 'Địa điểm đang cập nhật';
  const venueName = venue?.name ?? (event.mode === 1 ? 'Sự kiện online' : 'Địa điểm đang cập nhật');

  return (
    <div className="min-h-full bg-base">
      <main className="mx-auto max-w-5xl px-4 py-6 sm:py-8">
        <section className="overflow-hidden rounded-2xl border border-border bg-surface shadow-card">
          <div className="flex flex-col md:flex-row">
            <div className="flex flex-1 flex-col bg-[#38383d] p-6 sm:p-8">
              <span className="mb-3 w-fit rounded-full bg-accent-soft px-3 py-1 text-[11px] font-black uppercase tracking-wide text-accent">
                {event.categories?.[0]?.name ?? event.categoryName
                  ?? (event.categorySlugs?.[0] ? getCategoryName(event.categorySlugs[0]) : 'Sự kiện')}
              </span>

              <h1 className="text-2xl font-black leading-tight text-ink sm:text-3xl">
                {event.title}
              </h1>

              <div className="mt-5 space-y-3 text-sm">
                <p className="flex items-start gap-2.5">
                  <CalendarDays className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                  <span className="font-semibold text-accent">{formatEventTimeRange(event.startAt, event.endAt)}</span>
                </p>
                <p className="flex items-start gap-2.5">
                  <MapPin className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                  <span>
                    <span className="font-semibold text-accent">{venueName}</span>
                    <span className="block text-sm text-muted">{location}</span>
                  </span>
                </p>
              </div>

              <div className="my-5 border-t border-border" />

              <div className="flex items-baseline gap-2">
                <span className="text-sm text-muted">Giá từ</span>
                <span className="text-xl font-extrabold text-accent">
                  {minPrice !== null ? formatCurrency(minPrice) : 'Đang cập nhật'}
                </span>
              </div>

              {event.status === 3 && <p className="mt-2 text-sm font-semibold text-muted">Sự kiện đã kết thúc</p>}
              <button
                type="button"
                disabled
                aria-describedby="checkout-reason"
                className="mt-4 w-full rounded-lg bg-accent px-6 py-3 text-sm font-bold text-black opacity-50"
              >
                Mua vé ngay
              </button>
              <p id="checkout-reason" className="mt-2 text-xs text-muted">{checkoutReason}</p>
            </div>

            <div className="relative md:w-[320px]">
              <div aria-hidden className="absolute left-0 top-0 z-20 h-6 w-6 -translate-x-1/2 -translate-y-1/2 rounded-full bg-base" />
              <div aria-hidden className="absolute right-0 top-0 z-20 h-6 w-6 translate-x-1/2 -translate-y-1/2 rounded-full bg-base md:bottom-0 md:left-0 md:right-auto md:top-auto md:-translate-x-1/2 md:translate-y-1/2" />
              <div aria-hidden className="absolute left-0 top-0 z-10 h-px w-full bg-border/80 md:hidden" />
              <div aria-hidden className="absolute left-0 top-0 z-10 hidden h-full w-px bg-border/80 md:block" />
              <SafeImage src={mediaUrl(event.bannerMediaId)} alt={event.title} className="h-full min-h-[220px] w-full rounded-b-2xl object-cover md:rounded-bl-none md:rounded-r-2xl" />
            </div>
          </div>
        </section>

        <section className="mt-6 rounded-2xl border border-border bg-surface p-5 sm:p-6">
          <h2 className="flex items-center gap-2 text-sm font-bold uppercase tracking-wider text-ink">
            <User className="h-4 w-4 text-accent" />
            Người tổ chức sự kiện
          </h2>
          <div className="mt-4 flex items-start gap-4">
            {event.organizerLogoMediaId ? (
              <SafeImage src={mediaUrl(event.organizerLogoMediaId)} alt="Logo ban tổ chức" fallback="🏛️" className="h-14 w-14 rounded-xl border border-border object-cover" />
            ) : (
              <span className="grid h-14 w-14 shrink-0 place-items-center rounded-xl bg-accent-soft text-lg font-black text-accent">
                {(event.organizerName ?? 'B').slice(0, 1).toUpperCase()}
              </span>
            )}
            <div className="min-w-0">
              <p className="text-sm font-bold text-ink">{event.organizerName ?? 'Ban tổ chức đang cập nhật'}</p>
              {event.organizerInfo && <p className="mt-1 whitespace-pre-line text-sm leading-relaxed text-muted">{event.organizerInfo}</p>}
            </div>
          </div>
        </section>

        {event.description && (
          <section className="mt-6 rounded-2xl border border-border bg-surface p-5 sm:p-6">
            <h2 className="mb-3 text-sm font-bold uppercase tracking-wider text-ink">Thông tin sự kiện</h2>
            <SafeDescription value={event.description} />
          </section>
        )}

        <section className="mt-6 space-y-3">
          <h2 className="text-xl font-bold text-ink">Sơ đồ địa điểm</h2>
          <p className="text-sm text-muted">Sơ đồ tham khảo, không thể hiện tồn vé hoặc giữ chỗ cho suất diễn.</p>
          {usingLegacyMap && (
            <p role="status" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs text-amber-300">
              Sơ đồ tương thích legacy/chưa gán (không giới hạn theo tuổi sự kiện): đây là bản trực tiếp của địa điểm, không phải ảnh chụp bất biến của suất diễn.
            </p>
          )}
          {map && Array.isArray(map.sections)
            ? <VenueSeatingMapView map={map} />
            : <p className="text-sm text-muted">Sơ đồ chưa có hoặc hiện không tải được.</p>}
        </section>

        <section className="mt-8 rounded-2xl border border-border bg-surface p-5 sm:p-6">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="relative">
              <select
                aria-label="Suất diễn"
                value={selectedShow?.id ?? ''}
                onChange={(e) => setShowId(e.target.value)}
                className="appearance-none rounded-lg border border-border bg-surface py-2.5 pl-4 pr-10 text-sm font-semibold text-ink outline-none transition focus:border-accent [color-scheme:dark]"
                disabled={!event.shows.length}
              >
                {!event.shows.length && <option value="">Chưa có suất diễn</option>}
                {event.shows.map((show) => <option key={show.id} value={show.id}>{formatEventTimeRange(show.startAt, show.endAt)}</option>)}
              </select>
              <ChevronDown className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
            </div>
            <button type="button" disabled className="rounded-lg bg-accent px-5 py-2.5 text-sm font-bold text-black opacity-50">Chưa thể mua vé</button>
          </div>

          <div className="mt-6 flex items-center gap-3">
            <h2 className="shrink-0 text-base font-bold text-ink">Thông tin vé</h2>
            <div className="h-px flex-1 bg-border" />
          </div>

          <div className="mt-4 space-y-3">
            {!selectedShow?.ticketTypes.length ? (
              <div className="rounded-xl border border-dashed border-border bg-surface px-6 py-10 text-center">
                <Ticket className="mx-auto h-8 w-8 text-muted" />
                <p className="mt-2 text-sm font-semibold text-muted">Chưa có hạng vé cho suất diễn này</p>
              </div>
            ) : selectedShow.ticketTypes.map((ticket) => (
              <article key={ticket.id} className="rounded-lg bg-[#2d323f] px-4 py-4">
                <div className="flex items-center justify-between gap-4">
                  <h3 className="text-sm font-bold uppercase tracking-wide text-white">
                    {ticket.name} — {formatCurrency(ticket.price)}
                    {ticket.status === 2 && <span className="ml-2 rounded bg-red-500/20 px-1.5 py-0.5 text-[10px] font-bold text-red-400">Hết vé</span>}
                  </h3>
                  <span className="text-sm font-bold text-accent">{formatCurrency(ticket.price)}</span>
                </div>
                <p className="mt-2 text-xs text-muted">{['Chưa mở bán', 'Theo lịch mở bán', 'Hết vé', 'Đã đóng'][ticket.status]}</p>
                <p className="mt-1 text-xs text-muted">Mỗi đơn: {ticket.minPerOrder}–{ticket.maxPerOrder} vé</p>
                {ticket.imageMediaId && <SafeImage src={mediaUrl(ticket.imageMediaId)} alt={ticket.name} className="mt-3 h-24 w-24 rounded-lg object-cover" />}
                {ticket.description && <div className="mt-3 text-sm text-muted"><SafeDescription value={ticket.description} /></div>}
              </article>
            ))}
          </div>
        </section>
      </main>
    </div>
  );
}
