import { Fragment, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Circle, Image as KonvaImage, Layer, Line, Stage, Text as KonvaText } from 'react-konva';
import type Konva from 'konva';
import { MapPin, ZoomIn, ZoomOut, Maximize } from 'lucide-react';
import { resolveMapImageUrl, type VenueMapDto, type MapSectionDto, type MapSeatDto } from '../shared/mapApi';
import { mediaIdFromDownloadUrl, useScopedMediaResource } from '../shared/ScopedMediaImage';
import { formatCurrency } from '../catalog/catalogUtils';
import { type SupportedCurrency } from '../shared/money';
import { computeSeatRadius, generateSeatPositions, rotatedSize } from './mapModel';
import type { AvailabilitySnapshot } from '../shared/inventoryApi';
import { hasPositionedSeats, hasSectionPolygon, publicMapBounds } from './publicMapGeometry';

// ============================================================
// Types
// ============================================================

/** Thông tin giá vé hiển thị cho 1 section (từ ticket types tham chiếu section). */
export interface SectionTicketInfo {
  id: string;
  name: string;
  price: number;
  /** TicketTypeStatus: 0=Scheduled 1=OnSale 2=SoldOut 3=Closed */
  status?: number;
  maxPerOrder: number;
}

export interface VenueSeatingMapViewProps {
  map: VenueMapDto;
  /** ticket types theo seatMapSectionId — dùng để hiển thị giá trên tooltip/legend */
  ticketsBySection?: Record<string, SectionTicketInfo[]>;
  height?: number;
  selectedSectionId?: string | null;
  onSelectSection?: (sectionId: string | null) => void;
  availability?: AvailabilitySnapshot;
  selectedInventoryUnitIds?: string[];
  onSelectionChange?: (inventoryUnitIds: string[]) => void;
  seatAssignment?: { sectionId: string; selectedSeatIds: string[]; unavailableSeatIds?: string[] };
  onSeatAssignmentChange?: (seatDefinitionIds: string[]) => void;
  /** Tiền tệ của sự kiện để gắn nhãn giá trên sơ đồ; thiếu = VND. */
  currency?: SupportedCurrency;
  /** Booking mode uses the Ticketbox seat status colors and shows seat numbers when zoomed in. */
  variant?: 'default' | 'booking';
}

interface TooltipState {
  section: MapSectionDto;
  x: number;
  y: number;
  seat?: string;
  seatStatus?: string;
}

const ZOOM_MIN = 0.15;
const ZOOM_MAX = 6;

// ============================================================
// Component
// ============================================================

function generatedSeats(section: MapSectionDto, row: MapSectionDto['rows'][number]): MapSeatDto[] {
  const fallback = () => hasSectionPolygon(section) ? generateSeatPositions(
    section.points ?? [],
    section.rows.map((candidate) => ({ label: candidate.rowLabel, seatCount: candidate.seatCount })),
  ).find((candidate) => candidate.rowLabel === row.rowLabel)?.seats ?? [] : [];

  const looksGenerated = row.isGenerated === true || !row.seats || row.seats.length === 0
    || row.seats.every((seat, index) => seat.isActive
      && seat.positionX == null && seat.positionY == null && seat.seatNumber === String(index + 1));

  if (!looksGenerated && row.seats) {
    const fb = fallback();
    return row.seats.map((seat, index) => ({
      ...seat,
      positionX: seat.positionX ?? fb[index]?.x,
      positionY: seat.positionY ?? fb[index]?.y,
    }));
  }

  const generated = fallback();
  return generated.map((seat, index) => ({
    id: `generated-${section.id}-${row.id}-${index}`,
    seatNumber: String(index + 1),
    positionX: seat.x,
    positionY: seat.y,
    isActive: true,
  }));
}

/**
 * Viewer sơ đồ chỗ ngồi (customer-facing): vẽ ảnh nền + các polygon section
 * bằng Konva (ADR-007). Chỉ đọc — zoom/pan bằng wheel + drag, hover hiện
 * tooltip tên/sức chứa/giá, click chọn section (callback cho parent).
 * Legend chips bên dưới đóng vai trò accessible alternative cho canvas.
 */
export default function VenueSeatingMapView({
  map,
  ticketsBySection = {},
  height = 420,
  selectedSectionId = null,
  onSelectSection,
  availability,
  selectedInventoryUnitIds = [],
  onSelectionChange,
  seatAssignment,
  onSeatAssignmentChange,
  currency,
  variant = 'default',
}: VenueSeatingMapViewProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const [containerWidth, setContainerWidth] = useState(800);
  const [bgImage, setBgImage] = useState<HTMLImageElement | null>(null);
  const [imageError, setImageError] = useState<string | null>(null);
  const [scale, setScale] = useState(1);
  const [fitScale, setFitScale] = useState(1);
  const [stagePos, setStagePos] = useState<{ x: number; y: number }>({ x: 0, y: 0 });
  const [tooltip, setTooltip] = useState<TooltipState | null>(null);
  const stageRef = useRef<Konva.Stage>(null);
  const mediaId = mediaIdFromDownloadUrl(map.mapImageUrl);
  const scopedMedia = useScopedMediaResource(mediaId);
  const resolvedImageUrl = mediaId
    ? scopedMedia.url ?? (scopedMedia.status === 'idle' ? resolveMapImageUrl(map.mapImageUrl) : undefined)
    : resolveMapImageUrl(map.mapImageUrl);

  // ── Đo container để fit-to-width ──
  useLayoutEffect(() => {
    const el = containerRef.current;
    if (!el) return;
    setContainerWidth(el.clientWidth || 800);
    const observer = new ResizeObserver((entries) => {
      for (const entry of entries) {
        if (entry.contentRect.width > 0) setContainerWidth(entry.contentRect.width);
      }
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);

  // ── Load ảnh nền ──
  useEffect(() => {
    if (!resolvedImageUrl) {
      setBgImage(null);
      setImageError(mediaId && scopedMedia.status === 'error' ? scopedMedia.error ?? null : null);
      return;
    }
    let cancelled = false;
    setImageError(null);
    const img = new window.Image();
    // Không đặt crossOrigin: ảnh chỉ được vẽ lên canvas (không đọc pixel),
    // để tránh fail khi media endpoint không trả CORS header.
    img.onload = () => {
      if (!cancelled) setBgImage(img);
    };
    img.onerror = () => {
      if (!cancelled) {
        setBgImage(null);
        setImageError('Ảnh nền không tải được hoặc asset đã hết hạn (404).');
      }
    };
    img.src = resolvedImageUrl;
    return () => {
      cancelled = true;
    };
  }, [mediaId, resolvedImageUrl, scopedMedia.status, scopedMedia.error]);

  const bgRotation = ((Math.round((map.mapImageRotation ?? 0) / 90) * 90) % 360 + 360) % 360;
  const bookingMode = variant === 'booking';
  const rowLabelsVisible = bookingMode;
  const seatLabelsVisible = bookingMode && scale >= 0.6;
  const bookingLabelGutter = bookingMode ? 96 : 0;
  const minScale = Math.min(ZOOM_MIN, fitScale * 0.5);
  const maxScale = bookingMode ? Math.min(ZOOM_MAX, Math.max(1, fitScale * 4)) : ZOOM_MAX;

  const canvasSize = useMemo(() => {
    // Kích thước HIỆU QUẢ của khung vẽ sau xoay — tọa độ sections đã nằm
    // trong hệ này (editor xoay sẵn polygon khi lưu).
    const background = bgImage ? rotatedSize(bgImage.width, bgImage.height, bgRotation) : undefined;
    return publicMapBounds(map.sections, background);
  }, [bgImage, map.sections, bgRotation]);

  // ── Fit map vào container khi load xong / resize ──
  const fitToContainer = useCallback(() => {
    if (!containerRef.current) return;
    const cw = containerRef.current.clientWidth || 800;
    const ch = height;
    const contentWidth = Math.max(1, cw - bookingLabelGutter);
    const s = Math.min(Math.max(1, contentWidth - 24) / canvasSize.width, Math.max(1, ch - 24) / canvasSize.height, 1);
    const fittedScale = Math.max(0.000001, s);
    setScale(fittedScale);
    setFitScale(fittedScale);
    setStagePos({
      x: (contentWidth - canvasSize.width * fittedScale) / 2 - canvasSize.x * fittedScale,
      y: (ch - canvasSize.height * fittedScale) / 2 - canvasSize.y * fittedScale,
    });
  }, [bookingLabelGutter, canvasSize.x, canvasSize.y, canvasSize.width, canvasSize.height, height]);

  useEffect(() => {
    fitToContainer();
  }, [fitToContainer, containerWidth]);

  // ── Wheel zoom (giữ điểm dưới con trỏ đứng yên — giống PoC) ──
  const handleWheel = (e: Konva.KonvaEventObject<WheelEvent>) => {
    e.evt.preventDefault();
    const stage = stageRef.current;
    if (!stage) return;

    const oldScale = scale;
    const pointer = stage.getPointerPosition();
    if (!pointer) return;

    const mousePointTo = {
      x: (pointer.x - stagePos.x) / oldScale,
      y: (pointer.y - stagePos.y) / oldScale,
    };

    const direction = e.evt.deltaY > 0 ? -1 : 1;
    const newScale = direction > 0 ? oldScale * 1.1 : oldScale / 1.1;
    const clamped = Math.max(minScale, Math.min(maxScale, newScale));

    setScale(clamped);
    setStagePos({
      x: pointer.x - mousePointTo.x * clamped,
      y: pointer.y - mousePointTo.y * clamped,
    });
  };

  const sectionsWithGeometry = useMemo(
    () => map.sections.filter((section) => hasSectionPolygon(section) || hasPositionedSeats(section)),
    [map.sections],
  );
  const seatMapLabels = useMemo(() => {
    if (!bookingMode || (!rowLabelsVisible && !seatLabelsVisible)) return [];
    return sectionsWithGeometry.map((section) => {
      const sectionRows = section.rows.map((row) => ({
        seats: generatedSeats(section, row)
          .filter((seat) => seat.positionX != null && seat.positionY != null)
          .map((seat) => ({ x: seat.positionX!, y: seat.positionY!, positioned: seat.isActive })),
      }));
      const seatRadius = computeSeatRadius(sectionRows, fitScale);
      const seats = section.rows.flatMap((row) => generatedSeats(section, row)
        .filter((seat) => seat.isActive && seat.positionX != null && seat.positionY != null)
        .map((seat) => ({
          rowLabel: row.rowLabel,
          seatNumber: seat.seatNumber,
          x: seat.positionX!,
          y: seat.positionY!,
        })));
      const rowMarkerMap = new Map<string, { yTotal: number; count: number }>();
      for (const seat of seats) {
        const marker = rowMarkerMap.get(seat.rowLabel);
        if (marker) {
          marker.yTotal += seat.y;
          marker.count += 1;
        } else {
          rowMarkerMap.set(seat.rowLabel, { yTotal: seat.y, count: 1 });
        }
      }
      const rowMarkers = [...rowMarkerMap.entries()].map(([rowLabel, marker]) => ({
        rowLabel,
        y: marker.yTotal / marker.count,
      }));
      const bounds = publicMapBounds([section]);
      const rightEdge = bounds.x + bounds.width - 24;
      return { sectionId: section.id, seats, rowMarkers, rightEdge, seatRadius };
    });
  }, [bookingMode, fitScale, rowLabelsVisible, seatLabelsVisible, sectionsWithGeometry]);

  const inventoryIndex = useMemo(() => {
    const byDefinition = new Map((availability?.seats ?? []).map((seat) => [seat.seatDefinitionId, seat]));
    const byId = new Map((availability?.seats ?? []).map((seat) => [seat.id, seat]));
    const bySectionPosition = new Map<string, NonNullable<typeof availability>['seats'][number]>();
    const sectionByTicket = new Map(Object.entries(ticketsBySection).flatMap(([sectionId, tickets]) =>
      tickets.map((ticket) => [ticket.id, sectionId] as const)));
    for (const seat of availability?.seats ?? []) {
      const section = sectionByTicket.get(seat.ticketTypeId);
      if (section) bySectionPosition.set(JSON.stringify([section, seat.rowLabel, seat.seatNumber]), seat);
    }
    const selectedByTicket = new Map<string, number>();
    for (const id of selectedInventoryUnitIds) {
      const seat = byId.get(id);
      if (seat) selectedByTicket.set(seat.ticketTypeId, (selectedByTicket.get(seat.ticketTypeId) ?? 0) + 1);
    }
    return { byDefinition, bySectionPosition, selectedByTicket };
  }, [availability, ticketsBySection, selectedInventoryUnitIds]);

  return (
    <div className={bookingMode ? 'relative h-full bg-black' : 'rounded-2xl border border-border bg-surface'}>
      {/* Toolbar */}
      <div className={bookingMode
        ? 'absolute left-3 top-3 z-20 flex flex-col gap-2 rounded-full border border-emerald-500/40 bg-black/75 p-1.5 text-white shadow-lg'
        : 'flex flex-wrap items-center justify-between gap-2 border-b border-border px-4 py-2.5'}>
        {!bookingMode && <h3 className="flex items-center gap-2 text-sm font-bold uppercase tracking-wider text-ink">
          <MapPin className="h-4 w-4 text-accent" />
          Sơ đồ chỗ ngồi
        </h3>}
        <div className={bookingMode ? 'flex flex-col items-center gap-1.5 text-[11px] text-emerald-400' : 'flex items-center gap-1.5 text-[11px] text-muted'}>
          <span className="hidden sm:inline">{Math.round(scale * 100)}%</span>
          <button
            type="button"
            aria-label="Thu nhỏ"
            onClick={() => setScale((s) => Math.max(minScale, s / 1.2))}
            className="grid h-7 w-7 place-items-center rounded-md border border-border text-muted transition hover:text-accent"
          >
            <ZoomOut className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            aria-label="Phóng to"
            onClick={() => setScale((s) => Math.min(maxScale, s * 1.2))}
            className="grid h-7 w-7 place-items-center rounded-md border border-border text-muted transition hover:text-accent"
          >
            <ZoomIn className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            aria-label="Vừa khung hình"
            onClick={fitToContainer}
            className="grid h-7 w-7 place-items-center rounded-md border border-border text-muted transition hover:text-accent"
          >
            <Maximize className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Canvas */}
      <div
        ref={containerRef}
        className={`relative w-full overflow-hidden ${bookingMode ? 'rounded-xl bg-black' : 'rounded-b-2xl bg-[#14181f]'}`}
        style={{ height }}
      >
        <Stage
          ref={stageRef}
          width={containerWidth}
          height={height}
          scaleX={scale}
          scaleY={scale}
          x={stagePos.x}
          y={stagePos.y}
          draggable
          onDragEnd={(e) => setStagePos({ x: e.target.x(), y: e.target.y() })}
          onWheel={handleWheel}
          onMouseLeave={() => setTooltip(null)}
          onClick={(e) => {
            // Click vùng trống → bỏ chọn
            if (e.target === e.target.getStage()) onSelectSection?.(null);
          }}
        >
          <Layer listening={false}>
            {bgImage && (
              (() => {
                // Vẽ ảnh với góc xoay quanh tâm sao cho bounding box xoay
                // khớp đúng khung [0..W']×[0..H'] mà sections đang dùng.
                const rawW = bgImage.width;
                const rawH = bgImage.height;
                const eff = rotatedSize(rawW, rawH, bgRotation);
                return (
                  <KonvaImage
                    image={bgImage}
                    width={rawW}
                    height={rawH}
                    rotation={bgRotation}
                    offsetX={rawW / 2}
                    offsetY={rawH / 2}
                    x={eff.width / 2}
                    y={eff.height / 2}
                    opacity={0.92}
                  />
                );
              })()
            )}
          </Layer>
          <Layer>
            {sectionsWithGeometry.map((section) => {
              const isSelected = section.id === selectedSectionId;
              const soldOut =
                (ticketsBySection[section.id]?.every((t) => t.status === 2) ?? false) &&
                (ticketsBySection[section.id]?.length ?? 0) > 0;
              const baseFill = hexToRgba(section.color ?? '#3b82f6', isSelected ? 0.62 : 0.38);
              const positions = hasSectionPolygon(section)
                ? generateSeatPositions(section.points!, section.rows.map((row) => ({ label: row.rowLabel, seatCount: row.seatCount }))) : [];
              const sectionRows = section.rows.map((row) => {
                const fallback = positions.find((position) => position.rowLabel === row.rowLabel)?.seats ?? [];
                const rowSeats: MapSeatDto[] = (row.seats && row.seats.length > 0)
                  ? row.seats
                  : Array.from({ length: row.seatCount }, (_, index) => ({ id: '', seatNumber: String(index + 1), isActive: true }));
                const seatsInRow = rowSeats
                  .filter((seat) => seat.isActive)
                  .map((seat, index) => {
                    const unit = inventoryIndex.byDefinition.get(seat.id)
                      ?? inventoryIndex.bySectionPosition.get(JSON.stringify([section.id, row.rowLabel, seat.seatNumber]));
                    const x = seat.positionX ?? fallback[index]?.x;
                    const y = seat.positionY ?? fallback[index]?.y;
                    return x != null && y != null ? { id: seat.id, unit, x, y, rowLabel: row.rowLabel, seatNumber: seat.seatNumber, key: `${section.id}:${row.rowLabel}:${seat.seatNumber}` } : null;
                  })
                  .filter((seat): seat is NonNullable<typeof seat> => seat !== null);
                return {
                  seats: seatsInRow.map((s) => ({ x: s.x, y: s.y, positioned: true })),
                  rowSeats: seatsInRow,
                };
              });
              const seatRadius = computeSeatRadius(sectionRows, fitScale);
              const seatStrokeWidth = bookingMode ? Math.min(1 / fitScale, Math.max(0.5, seatRadius * 0.2)) : 1 / scale;
              const seats = sectionRows.flatMap((r) => r.rowSeats);
              return (
                <Fragment key={section.id}>
                {hasSectionPolygon(section) && <Line
                  key={section.id}
                  points={section.points}
                  closed
                  fill={soldOut && !isSelected ? 'rgba(100,116,139,0.35)' : baseFill}
                  stroke={isSelected ? '#ffffff' : section.color ?? '#3b82f6'}
                  strokeWidth={isSelected ? 3.5 : 2}
                  shadowColor={isSelected ? section.color ?? '#3b82f6' : undefined}
                  shadowBlur={isSelected ? 14 : 0}
                  onClick={(e) => {
                    e.cancelBubble = true;
                    onSelectSection?.(section.id);
                  }}
                  onTap={(e) => {
                    e.cancelBubble = true;
                    onSelectSection?.(section.id);
                  }}
                  onMouseEnter={(e) => {
                    const stage = e.target.getStage();
                    if (stage) stage.container().style.cursor = 'pointer';
                    const pos = stage?.getPointerPosition();
                    if (pos) setTooltip({ section, x: pos.x, y: pos.y });
                  }}
                  onMouseMove={(e) => {
                    const stage = e.target.getStage();
                    const pos = stage?.getPointerPosition();
                    if (pos) setTooltip((prev) => (prev ? { ...prev, x: pos.x, y: pos.y } : prev));
                  }}
                  onMouseLeave={(e) => {
                    const stage = e.target.getStage();
                    if (stage) stage.container().style.cursor = 'grab';
                    setTooltip(null);
                  }}
                />}
                {seats.map(({ id, unit, x, y, rowLabel, seatNumber, key }) => {
                  const seatTicket = unit
                    ? ticketsBySection[section.id]?.find((candidate) => candidate.id === unit.ticketTypeId)
                    : undefined;
                  const assigning = seatAssignment?.sectionId === section.id && !!onSeatAssignmentChange;
                  const unavailableForAssignment = !!id && (seatAssignment?.unavailableSeatIds ?? []).includes(id);
                  const selectedForAssignment = assigning && !!id && seatAssignment?.selectedSeatIds.includes(id);
                  const selected = assigning
                    ? !!selectedForAssignment
                    : !!unit && unit.status === 0 && seatTicket?.status === 1 && selectedInventoryUnitIds.includes(unit.id);
                  const countForTicket = seatTicket ? inventoryIndex.selectedByTicket.get(seatTicket.id) ?? 0 : 0;
                  const canSelect = !!unit && !!seatTicket && unit.status === 0 && seatTicket.status === 1 && (selected || countForTicket < seatTicket.maxPerOrder);
                  const canAssign = assigning && !!id && !unavailableForAssignment;
                  const reason = assigning
                    ? !id ? 'Ghế chưa có ID; hãy lưu sơ đồ rồi tải lại trước khi gán' : unavailableForAssignment ? 'Ghế đã được gán cho hạng vé khác trong suất này' : 'Có thể gán ghế cho hạng vé đang chọn'
                    : !unit || !seatTicket ? 'Không có inventory cho hạng vé của ghế này ở suất diễn' : unit.status === 1 ? 'Đang được giữ' : unit.status === 2 ? 'Đã bán' : unit.status === 3 ? 'Bị chặn' : unit.status !== 0 ? 'Không khả dụng' : seatTicket.status !== 1 ? 'Hạng vé chưa mở bán hoặc đã đóng' : 'Đã đủ giới hạn vé mỗi đơn';
                  const available = availability
                    ? !!unit && unit.status === 0 && seatTicket?.status === 1
                    : true;
                  const seatColor = selected
                    ? assigning ? '#38bdf8' : bookingMode ? '#22c55e' : '#fbbf24'
                    : assigning ? unavailableForAssignment ? '#475569' : '#e2e8f0' : available ? bookingMode ? '#f8fafc' : '#22c55e' : bookingMode ? '#ff3b4d' : '#64748b';
                  return <Fragment key={key}>
                    <Circle x={x} y={y} radius={bookingMode ? seatRadius : Math.max(3, Math.min(5, seatRadius))} fill={seatColor} stroke={selected ? '#fff' : '#0f172a'} strokeWidth={seatStrokeWidth} onClick={(event) => {
                    event.cancelBubble = true;
                    if (assigning) {
                      if (canAssign && id) onSeatAssignmentChange?.(selected
                        ? seatAssignment!.selectedSeatIds.filter((seatId) => seatId !== id)
                        : [...seatAssignment!.selectedSeatIds, id]);
                      return;
                    }
                    if (!canSelect || !unit) return;
                    onSelectSection?.(section.id);
                    onSelectionChange?.(selected ? selectedInventoryUnitIds.filter((id) => id !== unit.id) : [...selectedInventoryUnitIds, unit.id]);
                  }} onTap={(event) => {
                    event.cancelBubble = true;
                    if (assigning && canAssign && id) {
                      onSeatAssignmentChange?.(selected
                        ? seatAssignment!.selectedSeatIds.filter((seatId) => seatId !== id)
                        : [...seatAssignment!.selectedSeatIds, id]);
                    } else if (canSelect && unit) {
                      onSelectSection?.(section.id);
                      onSelectionChange?.(selected ? selectedInventoryUnitIds.filter((id) => id !== unit.id) : [...selectedInventoryUnitIds, unit.id]);
                    }
                    else { const pos = event.target.getStage()?.getPointerPosition(); if (pos) setTooltip({ section, x: pos.x, y: pos.y, seat: `${rowLabel}${seatNumber}`, seatStatus: reason }); }
                  }} onMouseEnter={(event) => {
                    const stage = event.target.getStage();
                    if (stage) stage.container().style.cursor = assigning ? canAssign ? 'pointer' : 'not-allowed' : canSelect ? 'pointer' : 'not-allowed';
                    const pos = stage?.getPointerPosition();
                    if (pos) setTooltip({ section, x: pos.x, y: pos.y, seat: `${rowLabel}${seatNumber}`, seatStatus: selected ? (assigning ? 'Đã chọn cho hạng vé này' : 'Đã chọn') : assigning ? reason : unit && unit.status === 0 && seatTicket ? `Còn trống · ${seatTicket.name}` : reason });
                  }} />
                  </Fragment>;
                })}
                </Fragment>
              );
            })}
          </Layer>
          {/* Detailed seats are part of the same DTO used for save. Disabled
              seats stay visible in a muted color instead of being collapsed
              into row counts. */}
          {!bookingMode && <Layer listening={false}>
            {sectionsWithGeometry.flatMap((section) => section.rows.flatMap((row) =>
              generatedSeats(section, row)
                .filter((seat) => seat.positionX != null && seat.positionY != null)
                .map((seat) => (
                  <Circle
                    key={`${section.id}:${row.id}:${seat.id}`}
                    x={seat.positionX ?? 0}
                    y={seat.positionY ?? 0}
                    radius={3.1}
                    fill={seat.isActive ? (section.color ?? '#e2e8f0') : '#64748b'}
                    opacity={seat.isActive ? 0.95 : 0.55}
                  />
                )),
            ))}
          </Layer>}
          {(rowLabelsVisible || seatLabelsVisible) && <Layer listening={false}>
            {seatLabelsVisible && seatMapLabels.flatMap(({ sectionId, seats, seatRadius }) => {
              if (scale * seatRadius < 4.5) return [];
              const fontSize = Math.min(7 / fitScale, seatRadius * 1.05);
              const strokeWidth = Math.min(0.6 / fitScale, fontSize * 0.12);
              return seats.map(({ rowLabel, seatNumber, x, y }) => {
                const labelWidth = Math.max(seatRadius * 2, seatNumber.length * fontSize * 0.75 + 4);
                const labelHeight = Math.max(seatRadius * 1.6, fontSize * 1.3);
                return <KonvaText
                  key={`${sectionId}:seat:${rowLabel}:${seatNumber}`}
                  x={x - labelWidth / 2}
                  y={y - labelHeight / 2}
                  width={labelWidth}
                  height={labelHeight}
                  text={seatNumber}
                  fontSize={fontSize}
                  fontStyle="bold"
                  align="center"
                  verticalAlign="middle"
                  fill="#ffffff"
                  stroke="#111827"
                  strokeWidth={strokeWidth}
                  lineJoin="round"
                  listening={false}
                />;
              });
            })}
            {rowLabelsVisible && seatMapLabels.flatMap(({ sectionId, rowMarkers, rightEdge }) => {
              if (rowMarkers.length === 0) return [];
              const sortedY = rowMarkers.map((marker) => marker.y).sort((a, b) => a - b);
              if (sortedY.some((y, index) => index > 0 && (y - sortedY[index - 1]) * scale < 14)) return [];
              const labelWidth = Math.max(24, ...rowMarkers.map(({ rowLabel }) => rowLabel.length * 7 + 4)) / fitScale;
              const columnX = rightEdge + 10 / fitScale;
              return rowMarkers.map(({ rowLabel, y }) => <KonvaText
                key={`${sectionId}:row:${rowLabel}`}
                x={columnX}
                y={y - 7 / fitScale}
                width={labelWidth}
                height={14 / fitScale}
                text={rowLabel}
                fontSize={10 / fitScale}
                fontStyle="bold"
                align="left"
                verticalAlign="middle"
                fill="#ffffff"
                shadowColor="#000000"
                shadowBlur={2 / fitScale}
                shadowOpacity={0.9}
                listening={false}
              />);
            })}
          </Layer>}
        </Stage>

        {/* Tooltip */}
        {imageError && (
          <p role="alert" className="pointer-events-none absolute left-3 right-3 top-3 rounded-lg border border-red-500/40 bg-black/85 px-3 py-2 text-center text-xs text-red-200">
            {imageError}
          </p>
        )}

        {tooltip && (
          <TooltipCard
            tooltip={tooltip}
            tickets={ticketsBySection[tooltip.section.id]}
            containerWidth={containerWidth}
            containerHeight={height}
            currency={currency}
          />
        )}

        {map.sections.length === 0 && (
          <p className="absolute inset-0 grid place-items-center px-6 text-center text-xs text-muted">
            Sơ đồ sự kiện chưa được ban tổ chức công bố.
          </p>
        )}
      </div>

      {/* Legend — accessible alternative của canvas */}
      {map.sections.length > 0 && (
        <div className="flex flex-wrap gap-2 border-t border-border px-4 py-3">
          {map.sections.map((section) => {
            const tickets = ticketsBySection[section.id] ?? [];
            const minPrice = tickets.length > 0 ? Math.min(...tickets.map((t) => t.price)) : null;
            const soldOut = tickets.length > 0 && tickets.every((t) => t.status === 2);
            return (
              <button
                key={section.id}
                type="button"
                aria-pressed={selectedSectionId === section.id}
                onClick={() => onSelectSection?.(selectedSectionId === section.id ? null : section.id)}
                className={`flex items-center gap-2 rounded-full border px-3 py-1.5 text-[11px] font-semibold transition ${
                  selectedSectionId === section.id
                    ? 'border-accent bg-accent/10 text-accent'
                    : 'border-border bg-base text-muted hover:border-accent/40 hover:text-ink'
                }`}
              >
                <span
                  aria-hidden
                  className="inline-block h-2.5 w-2.5 shrink-0 rounded-full"
                  style={{ backgroundColor: section.color ?? '#3b82f6' }}
                />
                {section.name}
                <span className="font-normal opacity-75">
                  {minPrice !== null ? `· ${formatCurrency(minPrice, currency)}` : ''}
                  {soldOut ? ' · Hết vé' : ''}
                </span>
              </button>
            );
          })}
        </div>
      )}
      {availability && <p className={`border-t px-4 py-2 text-xs ${bookingMode ? 'border-white/10 text-white/60' : 'border-border text-muted'}`}>
        {bookingMode ? 'Ghế trắng còn trống; đỏ không thể chọn; xanh lá đã chọn.' : 'Ghế còn trống màu xanh; đang giữ/đã bán/bị chặn màu xám; ghế đã chọn màu vàng.'}
        {' '}{selectedInventoryUnitIds.length} ghế đã chọn.
      </p>}
    </div>
  );
}

function TooltipCard({
  tooltip,
  tickets,
  containerWidth,
  containerHeight,
  currency,
}: {
  tooltip: TooltipState;
  tickets?: SectionTicketInfo[];
  containerWidth: number;
  containerHeight: number;
  currency?: SupportedCurrency;
}) {
  const capacity = tooltip.section.type === 0 ? tooltip.section.gaCapacity : tooltip.section.seatCount;
  const minPrice = tickets && tickets.length > 0 ? Math.min(...tickets.map((t) => t.price)) : null;
  const soldOut = tickets && tickets.length > 0 && tickets.every((t) => t.status === 2);

  return (
    <div
      role="status"
      className="pointer-events-none absolute z-10 max-w-[220px] overflow-hidden rounded-lg border border-border bg-black/90 px-3 py-2 shadow-xl"
      style={{
        left: Math.max(8, Math.min(tooltip.x + 12, Math.max(8, containerWidth - 228))),
        top: Math.max(8, Math.min(tooltip.y - 60, Math.max(8, containerHeight - 100))),
        maxWidth: 'calc(100% - 16px)',
        maxHeight: 'calc(100% - 16px)',
      }}
    >
      <p className="text-xs font-bold text-white">{tooltip.section.name}</p>
      <p className="mt-0.5 text-[11px] text-gray-300">
        {tooltip.seat && <><span>{tooltip.seat}: {tooltip.seatStatus}</span><br /></>}
        {tooltip.section.type === 0 ? 'Khu vực tự do' : 'Ghế cố định'}
        {capacity != null ? ` · ${capacity.toLocaleString('vi-VN')} chỗ` : ''}
      </p>
      {minPrice !== null && (
        <p className={`mt-0.5 text-[11px] font-bold ${soldOut ? 'text-red-400' : 'text-emerald-400'}`}>
          {soldOut ? 'Hết vé' : `Từ ${formatCurrency(minPrice, currency)}`}
        </p>
      )}
    </div>
  );
}

function hexToRgba(hex: string, alpha = 0.4): string {
  let value = hex.replace('#', '');
  if (value.length === 3) {
    value = value.split('').map((c) => c + c).join('');
  }
  const r = parseInt(value.substring(0, 2), 16);
  const g = parseInt(value.substring(2, 4), 16);
  const b = parseInt(value.substring(4, 6), 16);
  if ([r, g, b].some(Number.isNaN)) return `rgba(59,130,246,${alpha})`;
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}
