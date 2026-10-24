import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CalendarDays, ChevronDown, ChevronUp, MapPin, Ticket, User } from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import { catalogApi, type PublicEventDto, type VenueDto } from '../shared/catalogApi';
import { ApiError } from '../shared/apiTypes';
import { type VenueMapDto } from '../shared/mapApi';
import VenueSeatingMapView from '../map/VenueSeatingMapView';
import { formatCurrency, formatEventTimeRange, mediaUrl } from './catalogUtils';
import { resolveCurrency } from '../shared/money';
import { LoadingState } from '../components/ui/LoadingState';
import { ErrorState } from '../shared/ErrorState';
import { SafeDescription } from './SafeDescription';
import { SafeImage } from './SafeImage';
import { getCategoryName } from '../shared/eventCategories';
import { inventoryApi, type AvailabilitySnapshot } from '../shared/inventoryApi';
import { createAvailabilityRealtime, type AvailabilityChangedMessage, type AvailabilityRealtime } from '../shared/realtime/availabilityRealtime';
import { useAuth } from '../shared/auth';
import { bookingApi, bookingErrorCode, existingHoldId } from '../shared/bookingApi';
import { IdempotencyKey, buildHoldRequest } from '../checkout/checkoutFlow';
import { checkoutStorage } from '../checkout/checkoutStorage';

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
  const [availability, setAvailability] = useState<AvailabilitySnapshot | null>(null);
  const [availabilityError, setAvailabilityError] = useState(false);
  const [realtimeError, setRealtimeError] = useState(false);
  const [selectedSeatIds, setSelectedSeatIds] = useState<string[]>([]);
  const [gaQuantities, setGaQuantities] = useState<Record<string, number>>({});
  const [expandedTicketIds, setExpandedTicketIds] = useState<string[]>([]);
  const [holding, setHolding] = useState(false);
  const [holdError, setHoldError] = useState('');
  const [recoverableHoldId, setRecoverableHoldId] = useState('');
  const availabilityRealtime = useRef<AvailabilityRealtime | null>(null);
  const availabilityRef = useRef<AvailabilitySnapshot | null>(null);
  const periodicSnapshotInFlight = useRef(false);
  const holdKey = useRef(new IdempotencyKey());
  const navigate = useNavigate();
  const { isAuthenticated } = useAuth();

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
    const id = selectedShow?.id;
    setAvailability(null);
    setAvailabilityError(false);
    setRealtimeError(false);
    setSelectedSeatIds([]);
    setGaQuantities({});
    setHoldError('');
    setRecoverableHoldId('');
    availabilityRef.current = null;
    if (!id) return;
    const abort = new AbortController();
    const client = createAvailabilityRealtime({
      onSnapshot: (snapshot) => {
        if (snapshot.showId !== id || abort.signal.aborted) return;
        availabilityRef.current = snapshot;
        setAvailability(snapshot);
        setAvailabilityError(false);
        setRealtimeError(false);
        setSelectedSeatIds((ids) => ids.filter((seatId) => snapshot.seats.some((seat) => seat.id === seatId && seat.status === 0)));
        setGaQuantities((quantities) => clampGaQuantities(quantities, snapshot, selectedShow?.ticketTypes ?? []));
      },
      onChange: (change) => {
        if (abort.signal.aborted) return;
        const current = availabilityRef.current;
        if (!current) return;
        const next = applyAvailabilityChange(current, change);
        availabilityRef.current = next;
        setAvailability(next);
        setSelectedSeatIds((ids) => ids.filter((seatId) => next.seats.some((seat) => seat.id === seatId && seat.status === 0)));
        setGaQuantities((quantities) => clampGaQuantities(quantities, next, selectedShow?.ticketTypes ?? []));
      },
      onDiagnostic: ({ kind }) => {
        if (kind === 'reconnecting' || kind === 'closed' || kind === 'malformed') setRealtimeError(true);
        if (kind === 'connected' || kind === 'reconnected') setRealtimeError(false);
      },
    });
    availabilityRealtime.current = client;
    client.start(id).catch(async () => {
      if (abort.signal.aborted) return;
      setRealtimeError(true);
      try {
        const snapshot = await inventoryApi.getAvailability(id, abort.signal);
        if (!abort.signal.aborted && snapshot.showId === id) {
          availabilityRef.current = snapshot;
          setAvailability(snapshot);
          setSelectedSeatIds((ids) => ids.filter((seatId) => snapshot.seats.some((seat) => seat.id === seatId && seat.status === 0)));
          setGaQuantities((quantities) => clampGaQuantities(quantities, snapshot, selectedShow?.ticketTypes ?? []));
        }
      } catch { if (!abort.signal.aborted) setAvailabilityError(true); }
    });
    return () => {
      abort.abort();
      if (availabilityRealtime.current === client) availabilityRealtime.current = null;
      void client.stop();
    };
  }, [selectedShow?.id, selectedShow?.ticketTypes]);

  useEffect(() => {
    let active = true;
    const timer = window.setInterval(() => {
      const client = availabilityRealtime.current;
      if (!active || document.visibilityState !== 'visible' || !client || periodicSnapshotInFlight.current) return;

      periodicSnapshotInFlight.current = true;
      void client.resync()
        .catch(() => { if (active) setRealtimeError(true); })
        .finally(() => { periodicSnapshotInFlight.current = false; });
    }, 45_000);

    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, []);

  const loadAvailability = () => {
    if (!selectedShow) return;
    setAvailabilityError(false);
    const id = selectedShow.id;
    const client = availabilityRealtime.current;
    if (client) {
      client.start(id).then(() => setRealtimeError(false)).catch(async () => {
        setRealtimeError(true);
        try {
          const snapshot = await inventoryApi.getAvailability(id);
          if (snapshot.showId === id) {
            availabilityRef.current = snapshot;
            setAvailability(snapshot);
            setSelectedSeatIds((ids) => ids.filter((seatId) => snapshot.seats.some((seat) => seat.id === seatId && seat.status === 0)));
            setGaQuantities((quantities) => clampGaQuantities(quantities, snapshot, selectedShow.ticketTypes));
          }
        } catch { setAvailabilityError(true); }
      });
      return;
    }
    inventoryApi.getAvailability(id).then((snapshot) => {
      if (snapshot.showId === id) {
        availabilityRef.current = snapshot;
        setAvailability(snapshot);
        setAvailabilityError(false);
        setSelectedSeatIds((ids) => ids.filter((seatId) => snapshot.seats.some((seat) => seat.id === seatId && seat.status === 0)));
        setGaQuantities((quantities) => clampGaQuantities(quantities, snapshot, selectedShow.ticketTypes));
      }
    }).catch(() => setAvailabilityError(true));
  };
  const ticketsBySection = useMemo(() => {
    const grouped: Record<string, Array<{ id: string; name: string; price: number; status: number; maxPerOrder: number }>> = {};
    for (const ticket of selectedShow?.ticketTypes ?? []) {
      if (!ticket.seatMapSectionId) continue;
      (grouped[ticket.seatMapSectionId] ??= []).push({
        id: ticket.id,
        name: ticket.name,
        price: ticket.price,
        status: ticket.status,
        maxPerOrder: ticket.maxPerOrder,
      });
    }
    return grouped;
  }, [selectedShow]);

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
  // Mọi giá vé của sự kiện cùng một currency, nên lấy từ event là đủ. Hạng vé cũng
  // mang `currency` riêng và được ưu tiên tại chỗ hiển thị để không phụ thuộc event.
  const eventCurrency = resolveCurrency(event?.currency);

  // Chuyển lựa chọn → POST /api/booking/holds. Chặn double click bằng `holding` và tái
  // dùng idempotency key khi payload không đổi (retry an toàn sau timeout).
  const startCheckout = useCallback(async () => {
    if (holding) return;
    if (!selectedShow || !event || !availability || availabilityError) return;
    if (event.status !== 2) return;

    const selection = buildHoldRequest({
      showId: selectedShow.id,
      seatIds: selectedSeatIds,
      gaQuantities,
      availability,
      ticketTypes: selectedShow.ticketTypes,
    });
    // Lựa chọn rỗng / đã không còn hợp lệ → KHÔNG gọi API.
    if (selection.reason) {
      setHoldError(selectionMessage(selection.reason));
      return;
    }
    if (!isAuthenticated) {
      navigate(`/auth?redirect=${encodeURIComponent(`/event/${eventId}`)}`);
      return;
    }

    const key = holdKey.current.forRequest(JSON.stringify(selection.request));
    setHolding(true);
    setHoldError('');
    setRecoverableHoldId('');
    try {
      const hold = await bookingApi.createHold(selection.request, key);
      // Chỉ lưu resource id để khôi phục qua redirect — không có PII buyer.
      checkoutStorage.rememberHold({ holdId: hold.holdId, showId: selectedShow.id, eventId });
      navigate(`/checkout/${hold.holdId}`);
    } catch (err: unknown) {
      if (err instanceof ApiError && err.status === 401) {
        navigate(`/auth?redirect=${encodeURIComponent(`/event/${eventId}`)}`);
        return;
      }
      const existingHold = checkoutStorage.hold();
      const holdId = existingHoldId(err)
        ?? (bookingErrorCode(err) === 'ACTIVE_HOLD_EXISTS' && existingHold?.showId === selectedShow.id
          ? existingHold.holdId
          : undefined);
      if (holdId) {
        setRecoverableHoldId(holdId);
        setHoldError('Bạn đã có một phiên giữ vé cho suất diễn này. Hãy mở phiên đó để tiếp tục thanh toán hoặc hủy trước khi chọn ghế khác.');
        return;
      }
      setHoldError(holdErrorMessage(err));
    } finally {
      setHolding(false);
    }
  }, [availability, availabilityError, event, eventId, gaQuantities, holding, isAuthenticated, navigate, selectedSeatIds, selectedShow]);

  const hasSelection = selectedSeatIds.length > 0 || Object.values(gaQuantities).some((quantity) => quantity > 0);
  const sellableTicketTypes = selectedShow?.ticketTypes.filter((ticket) => ticket.status !== 3) ?? [];
  const inventoryReady = Boolean(availability && sellableTicketTypes.length > 0 && sellableTicketTypes.every((ticket) => {
    if (isGeneralAdmissionTicket(ticket.seatMapSectionId, map)) {
      return availability.buckets.some((bucket) => bucket.ticketTypeId === ticket.id);
    }
    return availability.seats.some((seat) => seat.ticketTypeId === ticket.id);
  }));
  const checkoutDisabled = holding || !hasSelection || !availability || availabilityError || event?.status !== 2;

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
      <main className="mx-auto w-full max-w-page px-4 py-6 sm:py-8">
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
                  {minPrice !== null ? formatCurrency(minPrice, eventCurrency) : 'Đang cập nhật'}
                </span>
              </div>

              {event.status === 3 && <p className="mt-2 text-sm font-semibold text-muted">Sự kiện đã kết thúc</p>}
              {inventoryReady ? (
                <>
                  <button
                    type="button"
                    onClick={() => void startCheckout()}
                    disabled={checkoutDisabled}
                    aria-describedby="checkout-reason"
                    className="mt-4 w-full rounded-lg bg-accent px-6 py-3 text-sm font-bold text-black disabled:opacity-50"
                  >
                    {holding ? 'Đang giữ chỗ...' : 'Mua vé ngay'}
                  </button>
                  <p id="checkout-reason" className="mt-2 text-xs text-muted">
                    {holdError || (!hasSelection
                      ? 'Chọn ghế hoặc số lượng vé GA ở sơ đồ bên dưới để giữ chỗ.'
                      : !isAuthenticated
                        ? 'Bạn sẽ được đưa tới đăng nhập trước khi giữ chỗ.'
                        : 'Giữ chỗ trước khi thanh toán. Vé được giữ trong 15 phút.')}
                  </p>
                </>
              ) : (
                <p role="status" className="mt-4 text-sm text-muted">
                  {availabilityError ? 'Chưa thể xác nhận tồn vé. Hãy tải lại tồn kho trước khi mua.' : availability ? 'Tồn vé đang được chuẩn bị cho suất diễn này.' : 'Đang kiểm tra tồn vé…'}
                </p>
              )}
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
          <p className="text-sm text-muted">Chọn ghế còn trống hoặc số lượng vé GA cho suất diễn đang chọn. Lựa chọn chỉ được giữ trong biểu mẫu này, chưa giữ vé.</p>
          {availabilityError && <div role="alert" className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200"><span>Không tải được tồn vé. Vui lòng thử lại trước khi chọn.</span><button type="button" onClick={loadAvailability} className="font-bold underline">Thử lại</button></div>}
          {realtimeError && <div role="status" className="flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200"><span>Kết nối cập nhật trực tiếp đang gián đoạn. Snapshot gần nhất vẫn hiển thị.</span><button type="button" onClick={loadAvailability} className="font-bold underline">Cập nhật lại</button></div>}
          {availability && <p className="text-xs text-muted">Tồn kho cập nhật lúc {new Date(availability.serverTime).toLocaleTimeString('vi-VN')} · phiên bản {availability.snapshotVersion}</p>}
          {usingLegacyMap && (
            <p role="status" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs text-amber-300">
              Sơ đồ tương thích legacy/chưa gán (không giới hạn theo tuổi sự kiện): đây là bản trực tiếp của địa điểm, không phải ảnh chụp bất biến của suất diễn.
            </p>
          )}
          {map && Array.isArray(map.sections)
            ? availability ? <VenueSeatingMapView map={map} ticketsBySection={ticketsBySection} availability={availability} selectedInventoryUnitIds={selectedSeatIds} onSelectionChange={setSelectedSeatIds} currency={eventCurrency} /> : <p className="rounded-lg border border-border p-4 text-sm text-muted">{availabilityError ? 'Tồn kho hiện chưa sẵn sàng.' : 'Đang tải tồn kho suất diễn…'}</p>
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
            {inventoryReady && (
              <button
                type="button"
                onClick={() => void startCheckout()}
                disabled={checkoutDisabled}
                className="rounded-lg bg-accent px-5 py-2.5 text-sm font-bold text-black disabled:opacity-50"
              >
                {holding ? 'Đang giữ chỗ...' : 'Giữ chỗ và thanh toán'}
              </button>
            )}
          </div>

          {holdError && (
            <div role="alert" className="mt-3 rounded-lg border border-red-500/30 bg-red-500/10 px-3 py-3 text-sm text-red-300">
              <p>{holdError}</p>
              {recoverableHoldId && selectedShow && (
                <button
                  type="button"
                  onClick={() => {
                    checkoutStorage.rememberHold({ holdId: recoverableHoldId, showId: selectedShow.id, eventId });
                    navigate(`/checkout/${recoverableHoldId}`);
                  }}
                  className="mt-2 min-h-11 rounded-lg border border-red-300/40 px-3 font-semibold text-white transition hover:bg-red-400/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                >
                  Mở phiên giữ vé
                </button>
              )}
            </div>
          )}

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
            ) : selectedShow.ticketTypes.map((ticket) => {
              const expanded = expandedTicketIds.includes(ticket.id);
              return (
              <article key={ticket.id} className="rounded-lg bg-[#2d323f] px-4 py-4">
                <div className="flex items-center justify-between gap-3">
                  <div className="min-w-0">
                    <h3 className="text-sm font-bold text-white">{ticket.name}</h3>
                    <p className="mt-1 text-sm font-extrabold text-accent">{formatCurrency(ticket.price, ticket.currency ?? eventCurrency)}</p>
                    {ticket.status === 2 && <span className="mt-2 inline-flex rounded bg-red-500/20 px-1.5 py-0.5 text-[10px] font-bold text-red-400">Hết vé</span>}
                  </div>
                  <button
                    type="button"
                    aria-expanded={expanded}
                    aria-label={`${expanded ? 'Thu gọn' : 'Xem'} thông tin ${ticket.name}`}
                    onClick={() => setExpandedTicketIds((ids) => expanded ? ids.filter((id) => id !== ticket.id) : [...ids, ticket.id])}
                    className="grid h-11 w-11 shrink-0 place-items-center rounded-lg border border-border text-muted transition hover:bg-white/5 hover:text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                  >
                    {expanded ? <ChevronUp className="h-5 w-5" aria-hidden="true" /> : <ChevronDown className="h-5 w-5" aria-hidden="true" />}
                  </button>
                </div>
                {isGeneralAdmissionTicket(ticket.seatMapSectionId, map) && availability && (() => {
                  const bucket = availability.buckets.find((item) => item.ticketTypeId === ticket.id);
                  const quantity = gaQuantities[ticket.id] ?? 0;
                  const max = ticket.status === 1 ? Math.min(ticket.maxPerOrder, bucket?.available ?? 0) : 0;
                  return <div className="mt-3 flex flex-wrap items-center gap-3"><span className="text-sm text-muted">Còn {bucket?.available ?? 0} vé</span><button type="button" aria-label={`Giảm ${ticket.name}`} disabled={quantity === 0} onClick={() => setGaQuantities((q) => ({ ...q, [ticket.id]: quantity - 1 }))} className="h-11 w-11 rounded border border-border disabled:opacity-40">−</button><span aria-live="polite" className="min-w-6 text-center font-bold">{quantity}</span><button type="button" aria-label={`Tăng ${ticket.name}`} disabled={availabilityError || quantity >= max || !bucket} onClick={() => setGaQuantities((q) => ({ ...q, [ticket.id]: quantity + 1 }))} className="h-11 w-11 rounded border border-border disabled:opacity-40">+</button></div>;
                })()}
                {expanded && <div className="mt-3 border-t border-border pt-3">
                  <p className="text-xs text-muted">{['Chưa mở bán', 'Theo lịch mở bán', 'Hết vé', 'Đã đóng'][ticket.status]} · Mỗi đơn: {ticket.minPerOrder}–{ticket.maxPerOrder} vé</p>
                  {ticket.imageMediaId && <SafeImage src={mediaUrl(ticket.imageMediaId)} alt={ticket.name} className="mt-3 h-24 w-24 rounded-lg object-cover" />}
                  {ticket.description && <div className="mt-3 text-sm text-muted"><SafeDescription value={ticket.description} /></div>}
                </div>}
              </article>
              );
            })}
          </div>
        </section>
      </main>
    </div>
  );
}

function applyAvailabilityChange(snapshot: AvailabilitySnapshot, change: AvailabilityChangedMessage): AvailabilitySnapshot {
  const status = ({ available: 0, held: 1, sold: 2, blocked: 3 } as Record<string, number>)[change.newStatus.toLowerCase()];
  if (change.targetType === 'Seat' && status !== undefined) {
    return { ...snapshot, seats: snapshot.seats.map((seat) => seat.id === change.targetId ? { ...seat, status, version: change.version } : seat) };
  }
  if (change.targetType === 'Bucket' && change.availableCount != null) {
    return { ...snapshot, buckets: snapshot.buckets.map((bucket) => bucket.id === change.targetId ? { ...bucket, version: change.version, available: change.availableCount! } : bucket) };
  }
  return snapshot;
}

function clampGaQuantities(quantities: Record<string, number>, snapshot: AvailabilitySnapshot, tickets: PublicEventDto['shows'][number]['ticketTypes']): Record<string, number> {
  return Object.fromEntries(Object.entries(quantities).flatMap(([ticketId, quantity]) => {
    const ticket = tickets.find((item) => item.id === ticketId);
    const bucket = snapshot.buckets.find((item) => item.ticketTypeId === ticketId);
    const next = Math.max(0, Math.min(quantity, ticket?.maxPerOrder ?? 0, bucket?.available ?? 0));
    return next > 0 ? [[ticketId, next]] : [];
  }));
}

function isGeneralAdmissionTicket(sectionId: string | null | undefined, map: VenueMapDto | null): boolean {
  if (!sectionId) return true;
  return map?.sections.some((section) => section.id === sectionId && section.type === 0) ?? false;
}

function selectionMessage(reason: 'empty' | 'stale-seat' | 'no-bucket'): string {
  if (reason === 'stale-seat') return 'Ghế bạn chọn vừa có người khác giữ. Vui lòng chọn lại trên sơ đồ.';
  if (reason === 'no-bucket') return 'Hạng vé GA bạn chọn không còn tồn kho. Vui lòng chọn lại.';
  return 'Vui lòng chọn ít nhất một ghế hoặc một vé GA trước khi mua.';
}

function holdErrorMessage(error: unknown): string {
  switch (bookingErrorCode(error)) {
    case 'INVENTORY_UNAVAILABLE':
      return 'Vé vừa được người khác giữ. Vui lòng chọn lại trên sơ đồ.';
    case 'ACTIVE_HOLD_EXISTS':
      return 'Bạn đã có một phiên giữ vé cho suất diễn này. Hãy mở phiên đó để tiếp tục hoặc hủy trước khi chọn ghế khác.';
    case 'PENDING_ORDER_EXISTS':
      return 'Bạn đã có đơn đang chờ thanh toán cho suất diễn này. Hãy tiếp tục thanh toán hoặc đợi đơn hết hạn rồi chọn vé lại.';
    case 'TICKET_TYPE_NOT_ACTIVE':
      return 'Hạng vé không còn mở bán. Vui lòng chọn hạng vé khác.';
    case 'ORDER_QUANTITY_OUT_OF_RANGE':
      return 'Số lượng vé vượt quá giới hạn cho phép. Vui lòng chọn lại.';
    case 'DUPLICATE_SEAT_IN_REQUEST':
      return 'Lựa chọn chứa ghế trùng lặp. Vui lòng chọn lại.';
    case 'CONCURRENT_MODIFICATION':
      return 'Yêu cầu giữ chỗ trước với cùng mã đang xử lý. Vui lòng thử lại sau vài giây.';
    case 'IDEMPOTENCY_KEY_REUSED':
      return 'Mã yêu cầu đã dùng cho nội dung khác. Vui lòng thử lại.';
    case 'VALIDATION_ERROR':
      return 'Lựa chọn vé không hợp lệ. Vui lòng chọn lại.';
    default:
      return 'Không giữ được chỗ. Vui lòng thử lại.';
  }
}
