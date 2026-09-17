import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { catalogApi, type PublicEventDto, type VenueDto } from '../shared/catalogApi';
import { ApiError } from '../shared/apiTypes';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import VenueSeatingMapView from '../map/VenueSeatingMapView';
import { formatCurrency, formatEventTimeRange, mediaUrl } from './catalogUtils';
import { LoadingState } from '../components/ui/LoadingState';
import { ErrorState } from '../shared/ErrorState';
import { SafeDescription } from './SafeDescription';

// Booking/Inventory endpoints exist, but discovery has no integrated hold/checkout
// flow or server capability contract. Never treat Catalog status/capacity as stock.
const checkoutReason = 'Chưa thể mua vé tại đây: luồng giữ chỗ và thanh toán Booking/Inventory chưa được tích hợp.';

export default function EventDetailPage() {
  const { id = '' } = useParams<{ id: string }>();
  // Remount state on ID change so even the first render cannot show the old event.
  return <EventDetail key={id} eventId={id} />;
}

function EventDetail({ eventId }: { eventId: string }) {
  const [event, setEvent] = useState<PublicEventDto | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [map, setMap] = useState<VenueMapDto | null>(null);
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
        mapApi.getVenueMap(value.venueId, abort.signal).then((result) => {
          if (!abort.signal.aborted) setMap(result);
        }).catch(() => { /* Missing/unavailable map must not hide the event. */ });
      }
    }).catch((err: unknown) => {
      if (!abort.signal.aborted) setError(err instanceof ApiError && err.status === 404 ? 'not-found' : 'failed');
    }).finally(() => {
      if (!abort.signal.aborted) setLoading(false);
    });
    return () => abort.abort();
  }, [eventId, attempt]);

  if (loading) return <main className="page"><LoadingState label="Đang tải sự kiện..." /></main>;
  if (error === 'not-found') return (
    <main className="mx-auto max-w-page px-4 py-16 text-center">
      <h1 className="text-2xl font-bold">404 — Không tìm thấy sự kiện</h1>
      <p>Sự kiện không tồn tại hoặc chưa được công khai.</p>
      <Link to="/catalog">Quay lại danh sách</Link>
    </main>
  );
  if (error || !event) return <main className="page"><ErrorState onRetry={() => setAttempt((n) => n + 1)} /><Link to="/catalog">Quay lại danh sách</Link></main>;

  const selectedShow = event.shows.find((show) => show.id === showId);
  const prices = event.shows.flatMap((show) => show.ticketTypes.map((ticket) => ticket.price));
  const poster = mediaUrl(event.bannerMediaId);
  const location = event.mode === 1 ? 'Sự kiện online' : venue
    ? [venue.name, venue.addressDetail, venue.ward, venue.district, venue.province].filter(Boolean).join(', ')
    : 'Địa điểm đang cập nhật';

  return (
    <main className="mx-auto max-w-5xl space-y-6 px-4 py-8">
      <Link to="/catalog" className="text-accent">← Danh sách sự kiện</Link>
      <section className="flex flex-col overflow-hidden rounded-2xl border border-border bg-surface md:flex-row">
        <div className="flex-1 space-y-4 p-6">
          <p className="text-accent">{event.category || 'Sự kiện'}</p>
          <h1 className="text-3xl font-black text-ink">{event.title}</h1>
          <p>{formatEventTimeRange(event.startAt, event.endAt)}</p>
          <p>{location}</p>
          {event.status === 3 && <p>Sự kiện đã kết thúc</p>}
          <p className="font-bold text-accent">{prices.length ? `Giá từ ${formatCurrency(Math.min(...prices))}` : 'Giá vé đang cập nhật'}</p>
          <button type="button" disabled aria-describedby="checkout-reason" className="rounded-lg bg-accent px-6 py-3 font-bold text-black opacity-50">Mua vé ngay</button>
          <p id="checkout-reason" className="text-sm text-muted">{checkoutReason}</p>
        </div>
        {poster && <img src={poster} alt={event.title} className="max-h-96 object-contain md:w-80" onError={(e) => { e.currentTarget.hidden = true; }} />}
      </section>

      <section className="space-y-3 rounded-2xl border border-border bg-surface p-6">
        <h2 className="text-xl font-bold">Người tổ chức sự kiện</h2>
        {event.organizerLogoMediaId && <img src={mediaUrl(event.organizerLogoMediaId)} alt="Logo ban tổ chức" className="h-14 w-14 object-contain" onError={(e) => { e.currentTarget.hidden = true; }} />}
        <p>{event.organizerName || 'Ban tổ chức đang cập nhật'}</p>
        {event.organizerInfo && <p className="whitespace-pre-wrap">{event.organizerInfo}</p>}
      </section>

      {event.description && <section className="space-y-3 rounded-2xl border border-border bg-surface p-6">
        <h2 className="text-xl font-bold">Thông tin sự kiện</h2>
        <SafeDescription value={event.description} />
      </section>}

      <section className="space-y-3">
        <h2 className="text-xl font-bold">Sơ đồ địa điểm</h2>
        <p className="text-sm text-muted">Sơ đồ tham khảo, không thể hiện tồn vé hoặc giữ chỗ cho suất diễn.</p>
        {map && (map.sections.length > 0 || map.mapImageUrl)
          ? <VenueSeatingMapView map={map} />
          : <p>Sơ đồ chưa có hoặc hiện không tải được.</p>}
      </section>

      <section className="space-y-4 rounded-2xl border border-border bg-surface p-6">
        <h2 className="text-xl font-bold">Thông tin vé</h2>
        <label className="block">Suất diễn
          <select aria-label="Suất diễn" className="ml-3 rounded border border-border bg-surface p-2" value={showId} onChange={(e) => setShowId(e.target.value)} disabled={!event.shows.length}>
            {!event.shows.length && <option value="">Chưa có suất diễn</option>}
            {event.shows.map((show) => <option key={show.id} value={show.id}>{formatEventTimeRange(show.startAt, show.endAt)}</option>)}
          </select>
        </label>
        {selectedShow && <p>{['Đã lên lịch', 'Đang diễn ra', 'Đã kết thúc', 'Đã hủy'][selectedShow.status]}</p>}
        {!selectedShow?.ticketTypes.length && <p>Chưa có hạng vé cho suất diễn này</p>}
        {selectedShow?.ticketTypes.map((ticket) => <article key={ticket.id} className="space-y-2 border-t border-border py-4">
          <h3 className="font-bold">{ticket.name} — {formatCurrency(ticket.price)}</h3>
          <p>{['Chưa mở bán', 'Theo lịch mở bán', 'Hết vé', 'Đã đóng'][ticket.status]}</p>
          <p>Mỗi đơn: {ticket.minPerOrder}–{ticket.maxPerOrder} vé</p>
          {ticket.imageMediaId && <img src={mediaUrl(ticket.imageMediaId)} alt={ticket.name} className="h-24 object-contain" onError={(e) => { e.currentTarget.hidden = true; }} />}
          {ticket.description && <SafeDescription value={ticket.description} />}
        </article>)}
      </section>
    </main>
  );
}
