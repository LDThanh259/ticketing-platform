import { useEffect, useMemo, useRef, useState } from 'react';
import {
  CalendarDays,
  ChevronDown,
  ChevronRight,
  ChevronUp,
  MapPin,
  Ticket,
  User,
} from 'lucide-react';
import { useNavigate, useParams } from 'react-router-dom';
import { catalogApi, type CatalogEventDto, type TicketTypeDto, type VenueDto } from '../shared/catalogApi';
import { mapApi, type VenueMapDto } from '../shared/mapApi';
import VenueSeatingMapView, { type SectionTicketInfo } from '../map/VenueSeatingMapView';
import { formatCurrency, mediaUrl } from '../catalog/catalogUtils';
import { LoadingState } from '../components/ui/LoadingState';

/**

/** "20:00 - 22:00, 28 Tháng 08, 2026" (Ticketbox detail style) */
function formatShowTime(startIso: string, endIso: string): string {
  const start = new Date(startIso);
  const end = new Date(endIso);
  const pad = (n: number) => n.toString().padStart(2, '0');
  const monthsVi = [
    'Tháng 01', 'Tháng 02', 'Tháng 03', 'Tháng 04', 'Tháng 05', 'Tháng 06',
    'Tháng 07', 'Tháng 08', 'Tháng 09', 'Tháng 10', 'Tháng 11', 'Tháng 12',
  ];
  return `${pad(start.getHours())}:${pad(start.getMinutes())} - ${pad(end.getHours())}:${pad(end.getMinutes())}, ${start.getDate()} ${monthsVi[start.getMonth()]}, ${start.getFullYear()}`;
}

/**
 * EventDetailPage — Ticketbox-style event detail:
 *  - EventBannerTicket: card dạng vé xé (stub notches + dashed divider), poster bên phải
 *  - TicketSelectorList: khung chọn hạng vé theo suất diễn
 *  - Thông tin tổ chức + mô tả mở rộng/thu gọn
 * Dữ liệu lấy từ API thật (GET /api/catalog/events/{id} + GET /api/catalog/venues/{id}).
 * Route: /event/:id — eventId comes from the URL so reload keeps the page.
 */
export default function EventDetailPage() {
  const { id } = useParams<{ id: string }>();
  const eventId = id ?? '';
  const navigate = useNavigate();
  const [event, setEvent] = useState<CatalogEventDto | null>(null);
  const [venue, setVenue] = useState<VenueDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [descExpanded, setDescExpanded] = useState(false);
  const [selectedShowId, setSelectedShowId] = useState<string | null>(null);
  /** Sơ đồ chỗ ngồi của venue (best-effort — ẩn khi venue chưa có sơ đồ) */
  const [venueMap, setVenueMap] = useState<VenueMapDto | null>(null);
  const [selectedSectionId, setSelectedSectionId] = useState<string | null>(null);
  const ticketSectionRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const abort = new AbortController();
    setLoading(true);
    setError(null);

    catalogApi
      .getPublicEvent(eventId, abort.signal)
      .then(async (ev) => {
        setEvent(ev);
        // Mặc định chọn suất diễn đầu tiên (nếu có)
        if (ev.shows.length > 0) {
          setSelectedShowId(ev.shows[0].id);
        }
        if (ev.venueId) {
          catalogApi.getVenue(ev.venueId, abort.signal).then(setVenue).catch(() => {
            // best-effort
          });
          // Sơ đồ chỗ ngồi — 404 = venue chưa có sơ đồ → giữ null (không báo lỗi)
          mapApi
            .getVenueMap(ev.venueId.toString(), abort.signal)
            .then((map) => {
              if (!abort.signal.aborted) setVenueMap(map);
            })
            .catch(() => {
              // best-effort
            });
        }
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setError(err instanceof Error ? err.message : 'Không thể tải thông tin sự kiện.');
      })
      .finally(() => setLoading(false));

    return () => abort.abort();
  }, [eventId]);

  // Nhóm ticket types theo seatMapSectionId để hiển thị giá trên sơ đồ
  const ticketsBySection = useMemo(() => {
    const grouped: Record<string, SectionTicketInfo[]> = {};
    for (const show of event?.shows ?? []) {
      for (const ticket of show.ticketTypes ?? [] as TicketTypeDto[]) {
        if (!ticket.seatMapSectionId) continue;
        (grouped[ticket.seatMapSectionId] ??= []).push({
          name: ticket.name,
          price: Number(ticket.price) || 0,
          status: ticket.status,
        });
      }
    }
    return grouped;
  }, [event]);

  const scrollToTickets = () => {
    ticketSectionRef.current?.scrollIntoView({ behavior: 'smooth' });
  };

  const selectedShow = useMemo(
    () => event?.shows.find((s) => s.id === selectedShowId) ?? event?.shows[0],
    [event, selectedShowId],
  );

  const showTickets = selectedShow?.ticketTypes ?? [];

  // Giá thấp nhất toàn sự kiện (cho "Giá từ")
  const minPrice = useMemo(() => {
    const prices = event?.shows.flatMap((s) => s.ticketTypes.map((t) => t.price)) ?? [];
    return prices.length > 0 ? Math.min(...prices) : null;
  }, [event]);

  const venueLocation = venue
    ? [venue.name, venue.addressDetail, venue.ward, venue.district, venue.province]
      .filter(Boolean)
      .join(', ')
    : event?.venueId
      ? 'Địa điểm sẽ cập nhật'
      : 'Sự kiện online';

  const posterUrl = mediaUrl(event?.bannerMediaId);
  const timeRange = event ? formatShowTime(event.startAt, event.endAt) : '';
  const descriptionText =
    event?.description?.replace(/<[^>]*>/g, ' ').replace(/\s+/g, ' ').trim() ?? '';

  // Loading
  if (loading) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <LoadingState label="Đang tải sự kiện..." />
      </div>
    );
  }

  // Error
  if (error || !event) {
    return (
      <div className="mx-auto max-w-page px-4 py-16 text-center">
        <p className="text-lg font-bold text-ink">Không thể tải thông tin sự kiện</p>
        <p className="mt-2 text-sm text-muted">{error ?? 'Không tìm thấy sự kiện.'}</p>
        <button
          type="button"
          onClick={() => navigate('/catalog')}
          className="mt-6 rounded-full bg-accent px-6 py-2.5 text-sm font-bold text-black transition hover:bg-accent-600"
        >
          Quay lại danh sách
        </button>
      </div>
    );
  }

  return (
    <div className="min-h-full bg-base">
      {/* Back bar */}
      <div className="border-b border-border bg-surface/60">
        <div className="mx-auto flex max-w-5xl items-center gap-3 px-4 py-3">
          <button
            type="button"
            onClick={() => navigate(-1)}
            className="flex items-center gap-1 text-sm font-semibold text-muted transition hover:text-accent"
          >
            ← Quay lại
          </button>
        </div>
      </div>

      <main className="mx-auto max-w-5xl px-4 py-6 sm:py-8">
        {/* ============================================================
            GIAO DIỆN 1: EventBannerTicket — thẻ dạng vé xé
        ============================================================ */}
        <section className="overflow-hidden rounded-2xl border border-border bg-surface shadow-card">
          <div className="flex flex-col md:flex-row">
            {/* ── Cột trái: Chi tiết ── */}
            <div className="flex flex-1 flex-col bg-[#38383d] p-6 sm:p-8">
              <span className="mb-3 w-fit rounded-full bg-accent-soft px-3 py-1 text-[11px] font-black uppercase tracking-wide text-accent">
                {event.category ?? 'Sự kiện'}
              </span>

              <h1 className="text-2xl font-black leading-tight text-ink sm:text-3xl">
                {event.title}
              </h1>

              <div className="mt-5 space-y-3 text-sm">
                {/* Thời gian */}
                <p className="flex items-start gap-2.5">
                  <CalendarDays className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                  <span className="font-semibold text-accent">{timeRange}</span>
                </p>
                {/* Địa điểm */}
                <p className="flex items-start gap-2.5">
                  <MapPin className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                  <span>
                    <span className="font-semibold text-accent">
                      {venue?.name ?? (event.mode === 1 ? 'Sự kiện online' : 'Địa điểm sẽ cập nhật')}
                    </span>
                    {venue && (
                      <span className="block text-sm text-muted">{venueLocation}</span>
                    )}
                  </span>
                </p>
              </div>

              {/* Divider */}
              <div className="my-5 border-t border-border" />

              {/* Giá từ */}
              <div className="flex items-baseline gap-2">
                <span className="text-sm text-muted">Giá từ</span>
                <span className="text-xl font-extrabold text-accent">
                  {minPrice !== null ? `${formatCurrency(minPrice)}` : 'Đang cập nhật'}
                  {minPrice !== null && <ChevronRight className="ml-1 inline h-4 w-4" />}
                </span>
              </div>

              {/* Mua vé ngay */}
              <button
                type="button"
                onClick={scrollToTickets}
                className="mt-4 w-full rounded-lg bg-accent px-6 py-3 text-sm font-bold text-black transition hover:bg-accent-600 hover:shadow-glow active:scale-[0.99]"
              >
                Mua vé ngay
              </button>
            </div>

            {/* ── Cột phải: ranh giới xé vé + poster ── */}
            <div className="relative md:w-[320px]">
              {/* Notch #1 — Đỉnh đường dọc (Desktop) / Mép trái đường ngang (Mobile) */}
              <div
                aria-hidden
                className="absolute z-20 h-6 w-6 rounded-full bg-base
                  top-0 left-0 -translate-x-1/2 -translate-y-1/2"
              />

              {/* Notch #2 — Đáy đường dọc (Desktop) / Mép phải đường ngang (Mobile) */}
              <div
                aria-hidden
                className="absolute z-20 h-6 w-6 rounded-full bg-base
                  top-0 right-0 translate-x-1/2 -translate-y-1/2
                  md:top-auto md:right-auto md:bottom-0 md:left-0
                  md:-translate-x-1/2 md:translate-y-1/2"
              />

              {/* ── Dải lỗ đục xé vé dạng viên thuốc (Pill Perforations) ── */}
              {/* Phiên bản Mobile: Chạy ngang ở trên cùng */}
              <div
                aria-hidden
                className="absolute top-0 left-0 z-10 h-3 w-full -translate-y-1/2 overflow-hidden md:hidden"
                style={{
                  backgroundImage: `url("data:image/svg+xml,%3Csvg width='14' height='6' viewBox='0 0 14 6' fill='none' xmlns='http://www.w3.org/2000/svg'%3E%3Crect width='10' height='6' rx='3' fill='%230f172a'/%3E%3C/svg%3E")`,
                  backgroundRepeat: 'repeat-x',
                  backgroundPosition: 'center',
                }}
              />

              {/* Phiên bản Desktop: Chạy dọc ở mép trái */}
              <div
                aria-hidden
                className="absolute top-0 left-0 z-10 hidden h-full w-3 -translate-x-1/2 overflow-hidden md:block"
                style={{
                  backgroundImage: `url("data:image/svg+xml,%3Csvg width='6' height='14' viewBox='0 0 6 14' fill='none' xmlns='http://www.w3.org/2000/svg'%3E%3Crect width='6' height='10' rx='3' fill='%230f172a'/%3E%3C/svg%3E")`,
                  backgroundRepeat: 'repeat-y',
                  backgroundPosition: 'center',
                }}
              />

              {/* Poster — Bỏ đường border-dashed cũ */}
              <div className="h-full min-h-[220px] overflow-hidden rounded-b-2xl bg-base md:rounded-bl-none md:rounded-r-2xl">
                {posterUrl ? (
                  <img
                    src={posterUrl}
                    alt={event.title}
                    className="h-full w-full object-cover"
                    onError={(e) => {
                      (e.currentTarget as HTMLImageElement).style.display = 'none';
                    }}
                  />
                ) : (
                  <div className="flex h-full w-full items-center justify-center text-6xl text-dim">
                    🎟️
                  </div>
                )}
              </div>
            </div>
          </div>
        </section>

        {/* ============================================================
            Thông tin tổ chức (organizer)
        ============================================================ */}
        <section className="mt-6 rounded-2xl border border-border bg-surface p-5 sm:p-6">
          <h2 className="flex items-center gap-2 text-sm font-bold uppercase tracking-wider text-ink">
            <User className="h-4 w-4 text-accent" />
            Người tổ chức sự kiện
          </h2>
          <div className="mt-4 flex items-start gap-4">
            {/* Logo ban tổ chức */}
            {event.organizerLogoMediaId ? (
              <img
                src={mediaUrl(event.organizerLogoMediaId)}
                alt={event.organizerName ?? 'Logo ban tổ chức'}
                className="h-14 w-14 shrink-0 rounded-xl border border-border object-cover"
                onError={(e) => {
                  (e.currentTarget as HTMLImageElement).style.display = 'none';
                }}
              />
            ) : (
              <span className="grid h-14 w-14 shrink-0 place-items-center rounded-xl bg-accent-soft text-lg font-black text-accent">
                {(event.organizerName ?? 'B').slice(0, 1).toUpperCase()}
              </span>
            )}
            <div className="min-w-0">
              <p className="text-sm font-bold text-ink">
                {event.organizerName ?? 'Ban tổ chức sự kiện'}
              </p>
              {event.organizerInfo ? (
                <p className="mt-1 whitespace-pre-line text-sm leading-relaxed text-muted">
                  {event.organizerInfo}
                </p>
              ) : (
                <p className="mt-1 text-xs text-muted">
                  ID: {event.organizerId.slice(0, 8)}
                </p>
              )}
            </div>
          </div>
        </section>

        {/* ============================================================
            Mô tả sự kiện — mở rộng / thu gọn
        ============================================================ */}
        {event.description && (
          <section className="mt-6 rounded-2xl border border-border bg-surface p-5 sm:p-6">
            <h2 className="mb-3 text-sm font-bold uppercase tracking-wider text-ink">
              Thông tin sự kiện
            </h2>
            <div
              className={`prose prose-invert max-w-none text-sm leading-relaxed text-muted prose-headings:text-ink prose-a:text-accent ${descExpanded ? '' : 'line-clamp-4'
                }`}
              dangerouslySetInnerHTML={{ __html: event.description }}
            />
            {descriptionText.length > 160 && (
              <button
                type="button"
                onClick={() => setDescExpanded((v) => !v)}
                className="mt-3 inline-flex items-center gap-1 text-sm font-bold text-accent transition hover:text-accent-600"
              >
                {descExpanded ? (
                  <>
                    Thu gọn
                    <ChevronUp className="h-4 w-4" />
                  </>
                ) : (
                  <>
                    Mở rộng
                    <ChevronDown className="h-4 w-4" />
                  </>
                )}
              </button>
            )}
          </section>
        )}

        {/* ============================================================
            Sơ đồ chỗ ngồi — hiển thị khi venue đã có sơ đồ do BTC công bố
        ============================================================ */}
        {venueMap && venueMap.sections.length > 0 && (
          <section className="mt-6">
            <VenueSeatingMapView
              map={venueMap}
              ticketsBySection={ticketsBySection}
              selectedSectionId={selectedSectionId}
              onSelectSection={setSelectedSectionId}
              height={420}
            />
          </section>
        )}

        {/* ============================================================
            GIAO DIỆN 2: TicketSelectorList — khung chọn hạng vé
        ============================================================ */}
        <div ref={ticketSectionRef} className="mt-8 scroll-mt-4">
          {/* Header: dropdown suất diễn + nút mua */}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="relative">
              <select
                value={selectedShow?.id ?? ''}
                onChange={(e) => setSelectedShowId(e.target.value)}
                className="appearance-none rounded-lg border border-border bg-surface py-2.5 pl-4 pr-10 text-sm font-semibold text-ink outline-none transition focus:border-accent [color-scheme:dark]"
                disabled={event.shows.length === 0}
              >
                {event.shows.length === 0 ? (
                  <option value="">Chưa có suất diễn</option>
                ) : (
                  event.shows.map((s) => (
                    <option key={s.id} value={s.id}>
                      {formatShowTime(s.startAt, s.endAt)}
                    </option>
                  ))
                )}
              </select>
              <ChevronDown className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
            </div>

            <button
              type="button"
              onClick={scrollToTickets}
              className="rounded-lg bg-accent px-5 py-2.5 text-sm font-bold text-black transition hover:bg-accent-600"
            >
              Mua vé ngay
            </button>
          </div>

          {/* Section header: "Thông tin vé" + đường kẻ */}
          <div className="mt-6 flex items-center gap-3">
            <h2 className="shrink-0 text-base font-bold text-ink">Thông tin vé</h2>
            <div className="h-px flex-1 bg-border" />
          </div>

          {/* Danh sách hạng vé */}
          <div className="mt-4 space-y-3">
            {showTickets.length === 0 ? (
              <div className="rounded-xl border border-dashed border-border bg-surface px-6 py-10 text-center">
                <Ticket className="mx-auto h-8 w-8 text-muted" />
                <p className="mt-2 text-sm font-semibold text-muted">
                  Chưa có hạng vé cho suất diễn này
                </p>
              </div>
            ) : (
              showTickets.map((ticket) => {
                const sectionMatched =
                  selectedSectionId !== null &&
                  ticket.seatMapSectionId === selectedSectionId;
                const dimmed =
                  selectedSectionId !== null && !sectionMatched;
                return (
                  <button
                    key={ticket.id}
                    type="button"
                    onClick={() => setSelectedSectionId(ticket.seatMapSectionId ?? null)}
                    className={`group flex w-full items-center justify-between rounded-lg px-4 py-4 text-left transition hover:bg-[#333947] ${
                      sectionMatched
                        ? 'border border-accent/60 bg-[#333947]'
                        : dimmed
                          ? 'bg-[#2d323f] opacity-40'
                          : 'bg-[#2d323f]'
                    }`}
                  >
                    <span className="text-sm font-bold uppercase tracking-wide text-white">
                      {ticket.name}
                      {ticket.status === 2 && (
                        <span className="ml-2 rounded bg-red-500/20 px-1.5 py-0.5 text-[10px] font-bold text-red-400">
                          Hết vé
                        </span>
                      )}
                      {sectionMatched && (
                        <span className="ml-2 rounded bg-emerald-500/20 px-1.5 py-0.5 text-[10px] font-bold text-emerald-400">
                          Khu vực đã chọn
                        </span>
                      )}
                    </span>
                    <span className="text-sm font-bold text-accent">
                      {formatCurrency(ticket.price)}
                    </span>
                  </button>
                );
              })
            )}
          </div>
        </div>
      </main>
    </div>
  );
}