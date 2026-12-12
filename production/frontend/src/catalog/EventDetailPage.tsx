import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CalendarDays, ChevronDown, ChevronUp, MapPin, Ticket, User } from 'lucide-react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { catalogApi, type PublicEventDto, type VenueDto } from '../shared/catalogApi';
import { ApiError } from '../shared/apiTypes';
import { type VenueMapDto } from '../shared/mapApi';
import VenueSeatingMapView from '../map/VenueSeatingMapView';
import { formatCurrency, formatEventTimeRange, mediaUrl } from './catalogUtils';
import { orderPublicEventShows } from './eventPresentation';
import { resolveCurrency } from '../shared/money';
import { LoadingState } from '../components/ui/LoadingState';
import { ErrorState } from '../shared/ErrorState';
import { SafeDescription } from './SafeDescription';
import { SafeImage } from './SafeImage';
import { getCategoryName } from '../shared/eventCategories';
import { inventoryApi, type AvailabilitySeat, type AvailabilitySnapshot } from '../shared/inventoryApi';
import { createAvailabilityRealtime, type AvailabilityChangedMessage, type AvailabilityRealtime } from '../shared/realtime/availabilityRealtime';
import { useAuth } from '../shared/auth';
import { bookingApi, bookingErrorCode, existingHoldId, existingPendingOrder } from '../shared/bookingApi';
import { IdempotencyKey, buildHoldRequest } from '../checkout/checkoutFlow';
import { checkoutStorage } from '../checkout/checkoutStorage';

export default function EventDetailPage() {
  const { id = '' } = useParams<{ id: string }>();
  return <EventDetail key={id} eventId={id} />;
}

interface BookingSelection {
  showId?: string;
  selectedSectionId?: string;
  seatIds: string[];
  gaQuantities: Record<string, number>;
}

function readBookingSelection(state: unknown): BookingSelection | undefined {
  if (!state || typeof state !== 'object') return undefined;
  const value = state as Record<string, unknown>;
  const seatIds = Array.isArray(value.seatIds) ? value.seatIds.filter((id): id is string => typeof id === 'string') : [];
  const rawQuantities = value.gaQuantities && typeof value.gaQuantities === 'object'
    ? value.gaQuantities as Record<string, unknown>
    : {};
  const gaQuantities = Object.fromEntries(Object.entries(rawQuantities).flatMap(([id, quantity]) =>
    typeof quantity === 'number' && Number.isInteger(quantity) && quantity > 0 ? [[id, quantity]] : [],
  ));
  return {
    showId: typeof value.showId === 'string' ? value.showId : undefined,
    selectedSectionId: typeof value.selectedSectionId === 'string' ? value.selectedSectionId : undefined,
    seatIds,
    gaQuantities,
  };
}

export function EventBookingPage() {
  const { id = '' } = useParams<{ id: string }>();
  const { state } = useLocation();
  const initialSelection = useMemo(() => readBookingSelection(state), [state]);
  return <EventDetail key={`booking-${id}`} eventId={id} bookingMode initialSelection={initialSelection} />;
}

function EventDetail({
  eventId,
  bookingMode = false,
  initialSelection,
}: {
  eventId: string;
  bookingMode?: boolean;
  initialSelection?: BookingSelection;
}) {
  const [event, setEvent] = useState<PublicEventDto | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [map, setMap] = useState<VenueMapDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<'not-found' | 'failed' | null>(null);
  const [attempt, setAttempt] = useState(0);
  const [showId, setShowId] = useState(initialSelection?.showId ?? '');
  const [availability, setAvailability] = useState<AvailabilitySnapshot | null>(null);
  const [availabilityError, setAvailabilityError] = useState(false);
  const [realtimeError, setRealtimeError] = useState(false);
  const [selectedSeatIds, setSelectedSeatIds] = useState<string[]>([]);
  const [gaQuantities, setGaQuantities] = useState<Record<string, number>>({});
  const [selectedSectionId, setSelectedSectionId] = useState<string | null>(initialSelection?.selectedSectionId ?? null);
  const [expandedTicketIds, setExpandedTicketIds] = useState<string[]>([]);
  const [holding, setHolding] = useState(false);
  const [holdError, setHoldError] = useState('');
  const [recoverableHoldId, setRecoverableHoldId] = useState('');
  const [recoverableOrder, setRecoverableOrder] = useState<{ orderId: string; holdId: string } | null>(null);
  const availabilityRealtime = useRef<AvailabilityRealtime | null>(null);
  const availabilityRef = useRef<AvailabilitySnapshot | null>(null);
  const periodicSnapshotInFlight = useRef(false);
  const holdKey = useRef(new IdempotencyKey());
  const restoreSelection = useRef(initialSelection ?? null);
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
      // Backend đã sắp xếp (đang diễn ra > sắp diễn ra > đã qua, vé theo giá); chuẩn hoá
      // lại cùng quy tắc tại client với mốc thời gian hiện tại để trang không phụ thuộc
      // thứ tự payload và chọn suất mặc định đúng suất đang/sắp diễn ra.
      const orderedEvent = orderPublicEventShows(value);
      setEvent(orderedEvent);
      const requestedShowId = initialSelection?.showId;
      setShowId(requestedShowId && orderedEvent.shows.some((show) => show.id === requestedShowId)
        ? requestedShowId
        : orderedEvent.shows[0]?.id ?? '');
      if (value.venueSnapshot) {
        setVenue(value.venueSnapshot);
      } else if (value.venueId) {
        catalogApi.getVenue(value.venueId, abort.signal).then((result) => {
          if (!abort.signal.aborted) setVenue(result);
        }).catch(() => { /* Optional public venue read. */ });
        // Map resolution (booking mode only) starts with the selected show's
        // immutable snapshot below; only the explicit legacy/unassigned endpoint
        // may return a mutable venue map.
      }
    }).catch((err: unknown) => {
      if (!abort.signal.aborted) setError(err instanceof ApiError && err.status === 404 ? 'not-found' : 'failed');
    }).finally(() => {
      if (!abort.signal.aborted) setLoading(false);
    });
    return () => abort.abort();
  }, [eventId, attempt, initialSelection?.showId]);

  const selectedShow = event?.shows.find((show) => show.id === showId) ?? event?.shows[0];
  useEffect(() => {
    if (!bookingMode) {
      setAvailability(null);
      setAvailabilityError(false);
      setRealtimeError(false);
      setSelectedSeatIds([]);
      setGaQuantities({});
      setSelectedSectionId(null);
      setHoldError('');
      setRecoverableHoldId('');
      setRecoverableOrder(null);
      availabilityRef.current = null;
      return;
    }

    const id = selectedShow?.id;
    setAvailability(null);
    setAvailabilityError(false);
    setRealtimeError(false);
    const restore = restoreSelection.current?.showId === id ? restoreSelection.current : null;
    if (restore) restoreSelection.current = null;
    setSelectedSeatIds(restore?.seatIds ?? []);
    setGaQuantities(restore?.gaQuantities ?? {});
    setSelectedSectionId(restore?.selectedSectionId ?? null);
    setHoldError('');
    setRecoverableHoldId('');
    setRecoverableOrder(null);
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
  }, [bookingMode, selectedShow?.id, selectedShow?.ticketTypes]);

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
    // Sơ đồ đã chuyển sang màn booking (/event/:id/booking): màn chi tiết sự kiện
    // không hiển thị map nên không tải map nữa (tránh gọi thừa /map và /legacy-map).
    if (!bookingMode || !selectedShowId || event?.mode === 1) {
      setMap(null);
      return;
    }
    const abort = new AbortController();
    setMap(null);
    catalogApi.getPublicShowMap(selectedShowId, abort.signal)
      .then(async (snapshot) => {
        if (abort.signal.aborted) return;
        if (snapshot) {
          setMap(snapshot);
          return;
        }
        // Suất diễn chưa gắn map (legacy): dùng bản trực tiếp của địa điểm.
        const legacyMap = await catalogApi.getPublicLegacyShowMap(selectedShowId, abort.signal);
        if (!abort.signal.aborted) setMap(legacyMap);
      })
      .catch(() => {
        if (!abort.signal.aborted) setMap(null);
      });
    return () => abort.abort();
  }, [bookingMode, event?.mode, selectedShow?.id]);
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
    const bookingPath = `/event/${encodeURIComponent(eventId)}/booking`;
    if (!isAuthenticated) {
      navigate(`/auth?redirect=${encodeURIComponent(bookingPath)}`);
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
        navigate(`/auth?redirect=${encodeURIComponent(bookingPath)}`);
        return;
      }
      const pendingOrder = existingPendingOrder(err);
      if (pendingOrder) {
        setRecoverableOrder(pendingOrder);
        setHoldError(holdErrorMessage(err));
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

  const openBooking = useCallback(() => {
    navigate(`/event/${encodeURIComponent(eventId)}/booking`, {
      state: { showId: selectedShow?.id, selectedSectionId, seatIds: selectedSeatIds, gaQuantities },
    });
  }, [eventId, gaQuantities, navigate, selectedSeatIds, selectedSectionId, selectedShow?.id]);

  const hasSelection = selectedSeatIds.length > 0 || Object.values(gaQuantities).some((quantity) => quantity > 0);
  const sellableTicketTypes = selectedShow?.ticketTypes.filter((ticket) => ticket.status !== 3) ?? [];
  const inventoryReady = Boolean(availability && sellableTicketTypes.length > 0 && sellableTicketTypes.every((ticket) => {
    if (isGeneralAdmissionTicket(ticket.seatMapSectionId, map)) {
      return availability.buckets.some((bucket) => bucket.ticketTypeId === ticket.id);
    }
    return availability.seats.some((seat) => seat.ticketTypeId === ticket.id);
  }));
  const checkoutDisabled = holding || !hasSelection || !availability || availabilityError || event?.status !== 2;
  const selectedTicketLines = (selectedShow?.ticketTypes ?? []).map((ticket) => {
    const quantity = isGeneralAdmissionTicket(ticket.seatMapSectionId, map)
      ? gaQuantities[ticket.id] ?? 0
      : selectedSeatIds.filter((id) => availability?.seats.some((seat) => seat.id === id && seat.ticketTypeId === ticket.id)).length;
    return { ticket, quantity };
  }).filter((line) => line.quantity > 0);
  const selectedSeatCodes = selectedSeatIds.flatMap((id) => {
    const seat = availability?.seats.find((item) => item.id === id);
    return seat ? [`${seat.rowLabel}${seat.seatNumber}`] : [];
  });
  const selectedGeneralAdmissionLabels = selectedTicketLines
    .filter(({ ticket }) => isGeneralAdmissionTicket(ticket.seatMapSectionId, map))
    .map(({ ticket, quantity }) => `${ticket.name} ×${quantity}`);
  const selectedSummary = [...selectedSeatCodes, ...selectedGeneralAdmissionLabels].join(' · ');
  const selectedTicketCount = selectedSeatIds.length + Object.values(gaQuantities).reduce((sum, quantity) => sum + quantity, 0);
  const selectedTotal = selectedTicketLines.reduce((total, line) => total + line.ticket.price * line.quantity, 0);
  const keyboardSeatOptions = useMemo(() => {
    if (!availability || !selectedSectionId) return [];
    const ticketIds = new Set((ticketsBySection[selectedSectionId] ?? []).map((ticket) => ticket.id));
    return availability.seats
      .filter((seat) => ticketIds.has(seat.ticketTypeId))
      .sort((left, right) => left.rowLabel.localeCompare(right.rowLabel, 'vi', { numeric: true })
        || left.seatNumber.localeCompare(right.seatNumber, 'vi', { numeric: true }));
  }, [availability, selectedSectionId, ticketsBySection]);

  if (loading) return <main className="page"><LoadingState label="Đang tải sự kiện..." /></main>;
  if (error === 'not-found') return (
    <main className="mx-auto max-w-page px-4 py-16 text-center">
      <h1 className="text-2xl font-bold">404 — Không tìm thấy sự kiện</h1>
      <p>Sự kiện không tồn tại hoặc chưa được công khai.</p>
    </main>
  );
  if (error || !event) return <main className="page"><ErrorState onRetry={() => setAttempt((n) => n + 1)} /></main>;

  const location = event.mode === 1
    ? 'Sự kiện online'
    : [venue?.addressDetail, venue?.ward, venue?.district, venue?.province]
        .map((part) => part?.trim())
        .filter(Boolean)
        .join(', ') || 'Địa điểm đang cập nhật';
  const venueName = venue?.name ?? (event.mode === 1 ? 'Sự kiện online' : 'Địa điểm đang cập nhật');

  if (bookingMode) {
    const selectedSection = map?.sections.find((section) => section.id === selectedSectionId);
    const mapTitle = selectedSection?.type === 1 ? 'Chọn ghế' : selectedSection ? 'Chọn vé' : 'Chọn khu vực';
    const mapInstruction = selectedSection?.type === 1
      ? `Chọn ghế còn trống trong khu ${selectedSection.name}`
      : selectedSection ? `Chọn số lượng vé cho khu ${selectedSection.name}` : 'Bấm vào khu vực trên sơ đồ để xem vé';

    return (
      <main className="min-h-[calc(100vh-4rem)] bg-black text-white">
        <div className="grid min-h-[calc(100vh-4rem)] grid-cols-1 lg:grid-cols-[minmax(0,1fr)_26rem]">
          <section className="flex min-h-[38rem] min-w-0 flex-col px-3 pb-4 pt-3 sm:px-6 lg:px-8">
            <div className="relative mb-3 min-h-20 sm:min-h-11">
              <Link
                to={`/event/${encodeURIComponent(eventId)}`}
                className="inline-flex min-h-11 items-center gap-2 rounded-lg px-2 text-sm font-semibold text-accent transition hover:bg-white/5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
              >
                <span aria-hidden="true">←</span> Trở về
              </Link>
              <div className="pointer-events-none absolute inset-x-0 top-12 text-center sm:inset-x-20 sm:top-0">
                <h1 className="text-lg font-bold text-accent sm:text-xl">{mapTitle}</h1>
                <p className="text-xs text-white/75 sm:text-sm">{mapInstruction}</p>
              </div>
            </div>
            <div className="mb-3 flex flex-wrap justify-center gap-x-5 gap-y-2 text-[11px] text-white/80 sm:text-xs" aria-label="Chú giải trạng thái ghế">
              <span className="inline-flex items-center gap-2"><span aria-hidden="true" className="h-3 w-3 rounded-full border border-black bg-white" /> Còn trống</span>
              <span className="inline-flex items-center gap-2"><span aria-hidden="true" className="h-3 w-3 rounded-full bg-emerald-500" /> Đang chọn</span>
              <span className="inline-flex items-center gap-2"><span aria-hidden="true" className="h-3 w-3 rounded-full bg-rose-500" /> Không chọn được</span>
            </div>

            <div className="min-h-[28rem] flex-1 overflow-hidden rounded-xl bg-black">
              {map && availability ? (
                <VenueSeatingMapView
                  map={map}
                  ticketsBySection={ticketsBySection}
                  availability={availability}
                  selectedInventoryUnitIds={selectedSeatIds}
                  onSelectionChange={setSelectedSeatIds}
                  selectedSectionId={selectedSectionId}
                  onSelectSection={setSelectedSectionId}
                  currency={eventCurrency}
                  height={600}
                  variant="booking"
                />
              ) : (
                <div className="grid h-full min-h-[28rem] place-items-center px-6 text-center text-sm text-white/65">
                  {!map
                    ? 'Sơ đồ chưa có hoặc hiện không tải được.'
                    : availabilityError
                      ? 'Không tải được tồn vé. Hãy thử tải lại để tiếp tục.'
                      : 'Đang tải tồn kho suất diễn…'}
                </div>
              )}
            </div>
            {selectedSection?.type === 1 && availability && (
              <AccessibleSeatPicker
                sectionId={selectedSection.id}
                sectionName={selectedSection.name}
                seats={keyboardSeatOptions}
                selectedSeatIds={selectedSeatIds}
                ticketTypes={selectedShow?.ticketTypes ?? []}
                canSelectSeat={(seat) => {
                  const ticket = selectedShow?.ticketTypes.find((item) => item.id === seat.ticketTypeId);
                  const count = selectedSeatIds.filter((id) => availability.seats.some((item) => item.id === id && item.ticketTypeId === seat.ticketTypeId)).length;
                  return seat.status === 0 && ticket?.status === 1 && count < (ticket?.maxPerOrder ?? 0);
                }}
                onToggle={(seat) => {
                  const isSelected = selectedSeatIds.includes(seat.id);
                  if (isSelected) {
                    setSelectedSeatIds((ids) => ids.filter((id) => id !== seat.id));
                    return;
                  }
                  const ticket = selectedShow?.ticketTypes.find((item) => item.id === seat.ticketTypeId);
                  const count = selectedSeatIds.filter((id) => availability.seats.some((item) => item.id === id && item.ticketTypeId === seat.ticketTypeId)).length;
                  if (seat.status !== 0 || ticket?.status !== 1 || count >= (ticket?.maxPerOrder ?? 0)) return;
                  setSelectedSectionId(selectedSection.id);
                  setSelectedSeatIds((ids) => [...ids, seat.id]);
                }}
              />
            )}
            {availabilityError && (
              <div role="alert" className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-400/30 bg-amber-400/10 px-3 py-2 text-sm text-amber-100">
                <span>Không thể xác nhận tình trạng ghế hiện tại.</span>
                <button type="button" onClick={loadAvailability} className="min-h-11 rounded px-2 font-semibold underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">Tải lại</button>
              </div>
            )}
            {realtimeError && !availabilityError && (
              <p role="status" className="mt-3 rounded-lg border border-amber-400/30 bg-amber-400/10 px-3 py-2 text-xs text-amber-100">
                Cập nhật trực tiếp đang gián đoạn. Tình trạng vé gần nhất vẫn được hiển thị.
              </p>
            )}
          </section>

          <aside className="flex min-h-[34rem] flex-col border-t border-white/10 bg-[#292a2e] lg:min-h-0 lg:border-l lg:border-t-0">
            <div className="border-b border-white/10 bg-[#222326] px-5 py-4">
              <h2 className="line-clamp-2 text-base font-bold !text-white">{event.title}</h2>
              <label className="mt-3 block text-xs font-semibold text-white/65" htmlFor="booking-show">Suất diễn</label>
              <div className="relative mt-1.5">
                <select
                  id="booking-show"
                  aria-label="Suất diễn"
                  value={selectedShow?.id ?? ''}
                  onChange={(e) => setShowId(e.target.value)}
                  disabled={!event.shows.length}
                  className="min-h-11 w-full appearance-none rounded-lg border border-white/15 bg-[#36373b] px-3 pr-10 text-sm font-semibold text-white outline-none focus-visible:ring-2 focus-visible:ring-accent [color-scheme:dark]"
                >
                  {!event.shows.length && <option value="">Chưa có suất diễn</option>}
                  {event.shows.map((show) => <option key={show.id} value={show.id}>{formatEventTimeRange(show.startAt, show.endAt)}</option>)}
                </select>
                <ChevronDown aria-hidden="true" className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-white/60" />
              </div>
              <p className="mt-3 flex items-start gap-2 text-xs text-white/75">
                <MapPin aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                <span>{venueName}<span className="block text-white/50">{location}</span></span>
              </p>
            </div>

            <div className="flex-1 space-y-4 overflow-y-auto px-4 py-4 sm:px-5">
              <div className="flex items-center justify-between gap-3">
                <h2 className="text-sm font-bold">Giá vé</h2>
                {/* Không hiện "Cập nhật HH:MM:SS": đồng hồ snapshot gây nhiễu và không
                    mang thông tin cho khách. Số lượng còn lại từng hạng vé vẫn cập nhật. */}
              </div>

              {!selectedShow?.ticketTypes.length ? (
                <p className="rounded-lg border border-white/10 p-4 text-sm text-white/60">Chưa có hạng vé cho suất diễn này.</p>
              ) : selectedShow.ticketTypes.map((ticket) => {
                const section = map?.sections.find((item) => item.id === ticket.seatMapSectionId);
                const isGa = isGeneralAdmissionTicket(ticket.seatMapSectionId, map);
                const bucket = availability?.buckets.find((item) => item.ticketTypeId === ticket.id);
                const quantity = gaQuantities[ticket.id] ?? 0;
                const max = ticket.status === 1 ? Math.min(ticket.maxPerOrder, bucket?.available ?? 0) : 0;
                const seatCount = selectedTicketLines.find((line) => line.ticket.id === ticket.id)?.quantity ?? 0;
                const selected = section?.id === selectedSectionId;
                return (
                  <article key={ticket.id} className={`rounded-lg border p-3 transition ${selected ? 'border-accent/70 bg-accent/5' : 'border-white/10 bg-[#343539]'}`}>
                    <button
                      type="button"
                      onClick={() => ticket.seatMapSectionId && setSelectedSectionId(ticket.seatMapSectionId)}
                      aria-pressed={selected}
                      className="flex min-h-11 w-full items-center justify-between gap-3 rounded text-left focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                    >
                      <span className="flex min-w-0 items-center gap-2.5">
                        <span aria-hidden="true" className="h-5 w-8 shrink-0 rounded" style={{ backgroundColor: section?.color ?? '#737373' }} />
                        <span className="truncate text-sm font-semibold">{ticket.name}</span>
                      </span>
                      <span className="shrink-0 text-sm font-bold text-accent">{formatCurrency(ticket.price, ticket.currency ?? eventCurrency)}</span>
                    </button>
                    <div className="mt-1 flex items-center justify-between gap-2 pl-10 text-xs text-white/55">
                      <span>{ticket.status === 2 ? 'Hết vé' : isGa ? `Còn ${bucket?.available ?? 0} vé` : section?.name ?? 'Chọn ghế trên sơ đồ'}</span>
                      {!isGa && seatCount > 0 && <span>{seatCount} ghế đã chọn</span>}
                    </div>
                    {isGa && availability && (
                      <div className="mt-3 flex items-center justify-between pl-10">
                        <span className="text-xs text-white/65">Số lượng</span>
                        <div className="flex items-center gap-3">
                          <button type="button" aria-label={`Giảm ${ticket.name}`} disabled={quantity === 0} onClick={() => setGaQuantities((current) => ({ ...current, [ticket.id]: quantity - 1 }))} className="min-h-11 min-w-11 rounded-lg border border-white/15 text-lg disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">−</button>
                          <span aria-live="polite" className="min-w-5 text-center font-bold tabular-nums">{quantity}</span>
                          <button type="button" aria-label={`Tăng ${ticket.name}`} disabled={availabilityError || quantity >= max || !bucket} onClick={() => setGaQuantities((current) => ({ ...current, [ticket.id]: quantity + 1 }))} className="min-h-11 min-w-11 rounded-lg border border-white/15 text-lg disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">+</button>
                        </div>
                      </div>
                    )}
                  </article>
                );
              })}

              {holdError && (
                <div role="alert" className="rounded-lg border border-red-400/30 bg-red-400/10 px-3 py-3 text-sm text-red-100">
                  <p>{holdError}</p>
                  {recoverableHoldId && selectedShow && (
                    <button
                      type="button"
                      onClick={() => {
                        checkoutStorage.rememberHold({ holdId: recoverableHoldId, showId: selectedShow.id, eventId });
                        navigate(`/checkout/${recoverableHoldId}`);
                      }}
                      className="mt-2 min-h-11 rounded-lg border border-red-200/40 px-3 font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                    >Mở phiên giữ vé</button>
                  )}
                  {recoverableOrder && selectedShow && (
                    <button
                      type="button"
                      onClick={() => {
                        checkoutStorage.rememberHold({ holdId: recoverableOrder.holdId, showId: selectedShow.id, eventId });
                        checkoutStorage.rememberOrder(recoverableOrder);
                        navigate(`/checkout/${recoverableOrder.holdId}`);
                      }}
                      className="mt-2 min-h-11 rounded-lg border border-red-200/40 px-3 font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                    >Tiếp tục thanh toán</button>
                  )}
                </div>
              )}
            </div>

            <div className="sticky bottom-0 border-t border-white/10 bg-[#292a2e] p-4 sm:p-5">
              <div className="mb-3 grid grid-cols-[minmax(0,1fr)_auto] items-start gap-3">
                <div className="min-w-0">
                  <p className="text-sm font-semibold text-white">
                    {selectedTicketCount > 0 ? `${selectedTicketCount} vé đã chọn` : 'Chưa chọn vé'}
                  </p>
                  {selectedSummary && <p aria-label="Mã ghế và vé đã chọn" className="mt-1 max-h-14 overflow-y-auto break-words pr-1 text-xs leading-5 text-white/60">
                    {selectedSummary}
                  </p>}
                </div>
                <span className="text-lg font-extrabold text-accent">{formatCurrency(selectedTotal, eventCurrency)}</span>
              </div>
              <button
                type="button"
                onClick={() => void startCheckout()}
                disabled={checkoutDisabled}
                className="min-h-12 w-full rounded-lg bg-accent px-4 text-sm font-bold text-black transition hover:brightness-110 disabled:cursor-not-allowed disabled:bg-[#d8d8dc] disabled:text-[#75757b] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-white"
              >
                {holding ? 'Đang giữ chỗ…' : hasSelection ? 'Giữ vé và tiếp tục thanh toán' : 'Vui lòng chọn vé'}
              </button>
              <p className="mt-2 text-center text-[11px] text-white/50">Vé chỉ được giữ sau khi xác nhận lựa chọn.</p>
            </div>
          </aside>
        </div>
      </main>
    );
  }

  return (
    <div className="min-h-full bg-base">
      <main className="mx-auto w-full max-w-page px-4 py-6 sm:py-8">
        <section className="overflow-hidden rounded-2xl border border-border bg-surface shadow-card">
          <div className="flex flex-col md:flex-row">
            <div className="flex flex-1 flex-col bg-[#38383d] p-6 sm:p-8 md:flex-[0_0_37%]">
              <div className="mb-3 flex flex-wrap items-center gap-2">
                <span className="w-fit rounded-full bg-accent-soft px-3 py-1 text-[11px] font-black uppercase tracking-wide text-accent">
                  {event.categories?.[0]?.name ?? event.categoryName
                    ?? (event.categorySlugs?.[0] ? getCategoryName(event.categorySlugs[0]) : 'Sự kiện')}
                </span>
                {event.status === 3 && (
                  <span className="w-fit rounded-full bg-orange-500/15 px-3 py-1 text-[11px] font-black uppercase tracking-wide text-orange-300">
                    Đã kết thúc
                  </span>
                )}
              </div>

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

              {event.status === 2 && event.shows.some((show) => show.ticketTypes.length > 0) ? (
                <>
                  <button
                    type="button"
                    onClick={openBooking}
                    aria-describedby="checkout-reason"
                    className="mt-4 w-full rounded-lg bg-accent px-6 py-3 text-sm font-bold text-black disabled:opacity-50"
                  >
                    Chọn vé
                  </button>
                  <p id="checkout-reason" className="mt-2 text-xs text-muted">
                    Chuyển tới sơ đồ để chọn khu vực, ghế ngồi hoặc số lượng vé GA.
                  </p>
                </>
              ) : (
                <p role="status" className="mt-4 text-sm text-muted">
                  {event.status === 3 ? 'Không thể đặt vé cho sự kiện này.' : 'Sự kiện chưa có hạng vé mở bán.'}
                </p>
              )}
            </div>

            <div className="relative md:flex-[0_0_63%]">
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
            <ExpandableDescription value={event.description} />
          </section>
        )}

        {/* Tạm thời ẩn sơ đồ địa điểm trên trang chi tiết sự kiện cho tất cả sự kiện theo yêu cầu.
            Khách chọn suất diễn và bấm "Chọn vé" để chuyển sang sơ đồ mua vé (/event/:id/booking). */}
        {/*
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
            ? availability ? <VenueSeatingMapView map={map} ticketsBySection={ticketsBySection} availability={availability} selectedInventoryUnitIds={selectedSeatIds} onSelectionChange={setSelectedSeatIds} selectedSectionId={selectedSectionId} onSelectSection={setSelectedSectionId} currency={eventCurrency} /> : <p className="rounded-lg border border-border p-4 text-sm text-muted">{availabilityError ? 'Tồn kho hiện chưa sẵn sàng.' : 'Đang tải tồn kho suất diễn…'}</p>
            : <p className="text-sm text-muted">Sơ đồ chưa có hoặc hiện không tải được.</p>}
        </section>
        */}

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
          {(!bookingMode && event.status === 2 && (selectedShow?.ticketTypes.length ?? 0) > 0 || bookingMode && inventoryReady) && (
              <button
                type="button"
                onClick={openBooking}
                disabled={event.status !== 2}
                className="min-h-11 rounded-lg bg-accent px-5 py-2.5 text-sm font-bold text-black disabled:opacity-50"
              >
                Chọn vé
              </button>
            )}
          </div>

          {availabilityError && (
            <div role="alert" className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
              <span>Không tải được tồn vé. Vui lòng thử lại trước khi chọn.</span>
              <button type="button" onClick={loadAvailability} className="font-bold underline">Thử lại</button>
            </div>
          )}
          {realtimeError && (
            <div role="status" className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
              <span>Kết nối cập nhật trực tiếp đang gián đoạn. Snapshot gần nhất vẫn hiển thị.</span>
              <button type="button" onClick={loadAvailability} className="font-bold underline">Cập nhật lại</button>
            </div>
          )}
          {availability && (
            <p className="mt-2 text-xs text-muted">
              Tồn kho cập nhật lúc {new Date(availability.serverTime).toLocaleTimeString('vi-VN')} · phiên bản {availability.snapshotVersion}
            </p>
          )}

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
              {recoverableOrder && selectedShow && (
                <button
                  type="button"
                  onClick={() => {
                    checkoutStorage.rememberHold({ holdId: recoverableOrder.holdId, showId: selectedShow.id, eventId });
                    checkoutStorage.rememberOrder(recoverableOrder);
                    navigate(`/checkout/${recoverableOrder.holdId}`);
                  }}
                  className="mt-2 min-h-11 rounded-lg border border-red-300/40 px-3 font-semibold text-white transition hover:bg-red-400/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
                >Tiếp tục thanh toán</button>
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
                {bookingMode && isGeneralAdmissionTicket(ticket.seatMapSectionId, map) && availability && (() => {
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

function AccessibleSeatPicker({
  sectionId,
  sectionName,
  seats,
  selectedSeatIds,
  ticketTypes,
  canSelectSeat,
  onToggle,
}: {
  sectionId: string;
  sectionName: string;
  seats: AvailabilitySeat[];
  selectedSeatIds: string[];
  ticketTypes: PublicEventDto['shows'][number]['ticketTypes'];
  canSelectSeat: (seat: AvailabilitySeat) => boolean;
  onToggle: (seat: AvailabilitySeat) => void;
}) {
  const [page, setPage] = useState(0);
  const pageSize = 40;
  const pageCount = Math.max(1, Math.ceil(seats.length / pageSize));
  const currentPage = Math.min(page, pageCount - 1);
  const pageSeats = seats.slice(currentPage * pageSize, (currentPage + 1) * pageSize);

  useEffect(() => setPage(0), [sectionId]);

  return (
    <details className="mt-3 rounded-xl border border-white/10 bg-[#1b1c1f]">
      <summary className="min-h-12 cursor-pointer px-4 py-3 text-sm font-semibold text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
        Chọn ghế bằng danh sách ({seats.length}) · {sectionName}
      </summary>
      <div className="border-t border-white/10 p-3">
        {seats.length === 0 ? (
          <p className="px-1 py-2 text-xs text-white/60">Chưa có ghế trong tồn kho của khu vực này.</p>
        ) : (
          <>
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-2 xl:grid-cols-3" role="group" aria-label={`Ghế khu ${sectionName}`}>
              {pageSeats.map((seat) => {
                const selected = selectedSeatIds.includes(seat.id);
                const ticket = ticketTypes.find((item) => item.id === seat.ticketTypeId);
                const status = seat.status === 0 ? 'Còn trống' : seat.status === 1 ? 'Đang giữ' : seat.status === 2 ? 'Đã bán' : 'Không khả dụng';
                const canSelect = canSelectSeat(seat);
                const disabled = !selected && !canSelect;
                const availabilityLabel = seat.status === 0 && !canSelect ? 'Đã đủ giới hạn vé' : status;
                return (
                  <button
                    key={seat.id}
                    type="button"
                    aria-pressed={selected}
                    aria-label={`${seat.rowLabel}, ghế ${seat.seatNumber} · ${availabilityLabel}${ticket ? ` · ${ticket.name}` : ''}`}
                    disabled={disabled}
                    onClick={() => onToggle(seat)}
                    className={`min-h-11 rounded-lg border px-2 text-xs font-semibold transition focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent ${
                      selected ? 'border-emerald-300 bg-emerald-500 text-black' : seat.status === 0 ? 'border-white/30 bg-white text-black hover:border-emerald-400' : 'border-rose-400/30 bg-rose-500/15 text-rose-100'
                    } disabled:cursor-not-allowed disabled:opacity-60`}
                  >
                    {seat.rowLabel}{seat.seatNumber} · {availabilityLabel}
                  </button>
                );
              })}
            </div>
            {pageCount > 1 && (
              <div className="mt-3 flex items-center justify-between gap-3 text-xs text-white/65">
                <button type="button" disabled={currentPage === 0} onClick={() => setPage((value) => Math.max(0, value - 1))} className="min-h-11 rounded-lg border border-white/15 px-3 disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">Trang trước</button>
                <span aria-live="polite">Trang {currentPage + 1}/{pageCount}</span>
                <button type="button" disabled={currentPage >= pageCount - 1} onClick={() => setPage((value) => Math.min(pageCount - 1, value + 1))} className="min-h-11 rounded-lg border border-white/15 px-3 disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">Trang sau</button>
              </div>
            )}
          </>
        )}
      </div>
    </details>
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

/** Mô tả dài mặc định thu gọn ~5 dòng; nút chỉ hiện khi nội dung thật sự vượt mức này. */
const DESCRIPTION_COLLAPSED_LINES = 5;

function ExpandableDescription({ value }: { value: string }) {
  const contentRef = useRef<HTMLDivElement | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [overflows, setOverflows] = useState(false);

  useEffect(() => {
    setExpanded(false);
    const el = contentRef.current;
    if (!el) return;
    const measure = () => {
      const lineHeight = Number.parseFloat(window.getComputedStyle(el).lineHeight) || 0;
      setOverflows(lineHeight > 0 && el.scrollHeight > lineHeight * DESCRIPTION_COLLAPSED_LINES + 1);
    };
    measure();
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(measure);
    observer?.observe(el);
    return () => observer?.disconnect();
  }, [value]);

  return (
    <div>
      <div
        ref={contentRef}
        className={!expanded && overflows ? 'overflow-hidden' : undefined}
        style={!expanded && overflows ? { maxHeight: `calc(1.625em * ${DESCRIPTION_COLLAPSED_LINES})` } : undefined}
      >
        <SafeDescription value={value} />
      </div>
      {overflows && (
        <button
          type="button"
          aria-expanded={expanded}
          onClick={() => setExpanded((current) => !current)}
          className="mt-3 inline-flex min-h-11 items-center gap-1.5 rounded-lg px-2 text-sm font-semibold text-accent transition hover:bg-white/5 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent"
        >
          {expanded ? 'Thu gọn' : 'Xem thêm'}
          {expanded ? <ChevronUp aria-hidden="true" className="h-4 w-4" /> : <ChevronDown aria-hidden="true" className="h-4 w-4" />}
        </button>
      )}
    </div>
  );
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
