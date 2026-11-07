import type {
  MapSectionDto,
  MapSeatDto,
  MapSectionTypeNumber,
  SaveVenueMapRequest,
  SeatRequestDto,
  VenueMapDto,
} from '../shared/mapApi';

export const MAP_EXPORT_FORMAT = 'ticketing.map-editor' as const;
export const MAP_EXPORT_SCHEMA_VERSION = 1 as const;

// ============================================================
// Editor-side zone model
// ============================================================

/** Một ghế trong layout chi tiết của hàng (chế độ chỉnh tay). */
export interface EditorSeat {
  /** ID server được giữ để round-trip/export; không gửi ID lạ khi save
   * (MapDefinition match ổn định theo SeatNumber). */
  id?: string;
  /** Số ghế — duy nhất trong hàng */
  n: string;
  x: number;
  y: number;
  /** false = ghế bị tắt (không bán, không tính capacity) */
  active: boolean;
  /** false = DTO không có tọa độ; không được tự gán 0,0 khi preview/lưu. */
  positioned?: boolean;
}

export interface EditorZoneRow {
  /** id của Row trên backend (nếu đã lưu lần nào đó) — giữ stable identity */
  id?: string;
  /** Stable IDs for seats in a generated grid row. */
  seatIds?: string[];
  label: string;
  seatCount: number;
  /**
   * Layout ghế chi tiết. Có mặt → zone dùng layout này thay vì lưới
   * hàng×seatCount (cho phép tắt ghế / thêm ghế ngoài lưới).
   */
  seats?: EditorSeat[];
}

export interface EditorZone {
  /**
   * id backend khi zone đã được lưu. Zone mới vẽ chưa có id — dùng clientId nội bộ.
   * Khi save, backend match theo id hoặc tên để giữ STABLE section id.
   */
  id?: string;
  clientId: string;
  name: string;
  /** 0 = Ga, 1 = Seated */
  type: MapSectionTypeNumber;
  /** Polygon phẳng [x1,y1,x2,y2,...] */
  points: number[];
  color: string;
  gaCapacity: number;
  rows: EditorZoneRow[];
}

export const PRESET_COLORS = ['#3b82f6', '#10b981', '#f59e0b', '#ef4444', '#8b5cf6', '#ec4899'];

let clientIdSeq = 0;
export function nextClientId(): string {
  clientIdSeq += 1;
  return `zone-client-${Date.now()}-${clientIdSeq}`;
}

// ============================================================
// Geometry helpers
// ============================================================

export interface BBox {
  minX: number;
  minY: number;
  maxX: number;
  maxY: number;
}

export function polygonBBox(points: number[]): BBox {
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (let i = 0; i < points.length; i += 2) {
    minX = Math.min(minX, points[i]);
    maxX = Math.max(maxX, points[i]);
    minY = Math.min(minY, points[i + 1]);
    maxY = Math.max(maxY, points[i + 1]);
  }
  if (!Number.isFinite(minX)) return { minX: 0, minY: 0, maxX: 0, maxY: 0 };
  return { minX, minY, maxX, maxY };
}

/**
 * Sinh vị trí ghế dạng lưới bên trong bounding box của polygon:
 * mỗi hàng là một đường ngang, ghế chia đều theo chiều rộng.
 * Đây chỉ là tọa độ hiển thị (PositionX/Y trong SeatDefinition).
 */
export function generateSeatPositions(
  points: number[],
  rows: { label: string; seatCount: number }[],
): { rowLabel: string; seats: { x: number; y: number }[] }[] {
  const bbox = polygonBBox(points);
  const width = bbox.maxX - bbox.minX;
  const height = bbox.maxY - bbox.minY;
  const activeRows = rows.filter((r) => r.seatCount > 0);
  const rowCount = activeRows.length;

  return activeRows.map((row, rowIndex) => {
    const y = rowCount === 1 ? bbox.minY + height / 2 : bbox.minY + (height * (rowIndex + 0.5)) / rowCount;
    const insetX = width * 0.08;
    const usableWidth = width - insetX * 2;
    const seats = Array.from({ length: row.seatCount }, (_, seatIndex) => ({
      x: row.seatCount === 1 ? bbox.minX + width / 2 : bbox.minX + insetX + (usableWidth * seatIndex) / (row.seatCount - 1),
      y,
    }));
    return { rowLabel: row.label, seats };
  });
}

/**
 * Lưới ghế hiển thị của một zone seated: dùng layout tay nếu hàng có `seats`,
 * hàng thiếu thì sinh lưới chuẩn từ bbox. Trả về theo đúng thứ tự rows.
 */
export function displaySeatRows(zone: EditorZone): { label: string; seats: EditorSeat[]; generated: boolean }[] {
  if (zone.type !== 1 || zone.points.length < 6) return [];
  const grid = new Map(
    generateSeatPositions(zone.points, zone.rows).map((r) => [r.rowLabel, r.seats] as const),
  );
  return zone.rows.map((row) => {
    if (row.seats) {
      return { label: row.label, seats: row.seats, generated: false };
    }
    const pts = grid.get(row.label)
      ?? generateSeatPositions(zone.points, [{ label: row.label, seatCount: row.seatCount }])[0]?.seats
      ?? [];
    return {
      label: row.label,
      seats: pts.map((p, i) => ({ id: row.seatIds?.[i], n: String(i + 1), x: p.x, y: p.y, active: true, positioned: true })),
      generated: true,
    };
  });
}

/** Tổng số ghế ACTIVE của zone seated — layout tay chỉ đếm ghế đang bật. */
export function zoneSeatCapacity(zone: Pick<EditorZone, 'rows' | 'type'>): number {
  if (zone.type !== 1) return 0;
  return zone.rows.reduce((sum, row) => {
    if (row.seats) return sum + row.seats.filter((s) => s.active).length;
    return sum + (Number.isFinite(row.seatCount) ? row.seatCount : 0);
  }, 0);
}

/**
 * "Materialize" layout ghế của zone: sinh seats cho các hàng chưa có
 * (từ lưới chuẩn) — gọi trước khi chỉnh tay từng ghế để dữ liệu đầy đủ.
 * Trả về mảng rows MỚI (immutable), chưa thay đổi state.
 */
export function materializeSeatLayout(zone: EditorZone): EditorZoneRow[] {
  const displayed = displaySeatRows(zone);
  return zone.rows.map((row, index) =>
    row.seats ? row : { ...row, seats: displayed[index]?.seats ?? [] },
  );
}

/** Số ghế tiếp theo khi thêm ghế ngoài lưới: max số nguyên hiện có + 1. */
export function nextSeatNumber(row: EditorZoneRow): string {
  const nums = (row.seats ?? [])
    .map((s) => Number.parseInt(s.n, 10))
    .filter((v) => Number.isFinite(v));
  const parities = new Set(nums.map((n) => Math.abs(n % 2)));
  const increment = nums.length > 1 && parities.size === 1 ? 2 : 1;
  return String(nums.length > 0 ? Math.max(...nums) + increment : (row.seats?.length ?? 0) + 1);
}

/** Capacity hiển thị theo loại zone: Ga → gaCapacity, Seated → tổng ghế. */
export function zoneCapacity(section: {
  type: MapSectionTypeNumber;
  gaCapacity?: number | null;
  seatCount?: number | null;
}): number {
  return section.type === 0 ? (section.gaCapacity ?? 0) : (section.seatCount ?? 0);
}

// ============================================================
// Backend DTO ↔ editor state
// ============================================================

const ROW_ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ';

/** Nhãn hàng mặc định tự sinh: A..Z, AA, AB... */
export function defaultRowLabel(index: number): string {
  const base = ROW_ALPHABET.length;
  let label = '';
  let n = index;
  do {
    label = ROW_ALPHABET[n % base] + label;
    n = Math.floor(n / base) - 1;
  } while (n >= 0);
  return label;
}

export function sectionToEditorZone(section: MapSectionDto): EditorZone {
  return {
    id: section.id || undefined,
    clientId: nextClientId(),
    name: section.name,
    type: section.type,
    points: section.points ? [...section.points] : [],
    color: section.color ?? PRESET_COLORS[0],
    gaCapacity: section.gaCapacity ?? 0,
    rows:
      section.type === 1
        ? section.rows.map((r) => ({
            id: r.id,
            label: r.rowLabel,
            seatCount: r.seatCount,
            // Khôi phục layout tay (ghế tắt/thêm ngoài lưới) nếu backend trả về
            // Backend uses null positions for generated grid rows. Do not turn
            // that into a detailed layout: the grid is regenerated on preview
            // and on the next save, so reload remains byte-for-byte equivalent.
            seats: r.isGenerated === true || isGeneratedRow(r.seats) ? undefined : r.seats?.map(
              (s: MapSeatDto): EditorSeat => ({
                id: s.id,
                n: s.seatNumber,
                x: s.positionX ?? 0,
                y: s.positionY ?? 0,
                positioned: s.positionX != null && s.positionY != null,
                active: s.isActive,
              }),
            ),
            seatIds: r.isGenerated === true || isGeneratedRow(r.seats)
              ? r.seats?.map((seat) => seat.id)
              : undefined,
          }))
        : [],
  };
}

function isGeneratedRow(seats: MapSeatDto[] | undefined): boolean {
  if (seats == null || seats.length === 0) return true;
  return seats.every((seat, index) =>
    seat.isActive
    && seat.positionX == null
    && seat.positionY == null
    && seat.seatNumber === String(index + 1),
  );
}

/** Xoay danh sách ghế một bước 90° CW trong khung cao H — dùng khi xoay ảnh nền. */
export function rotateSeatsOnce(seats: EditorSeat[], frameHeight: number): EditorSeat[] {
  return seats.map((s) => (
    s.positioned === false
      ? { ...s }
      : { ...s, x: frameHeight - s.y, y: s.x, positioned: true }
  ));
}

export function editorZoneToRequest(zone: EditorZone): SaveVenueMapRequest['sections'][number] {
  const base: SaveVenueMapRequest['sections'][number] = {
    id: zone.id || undefined,
    name: zone.name.trim(),
    type: zone.type,
    points: zone.points.length >= 6 ? [...zone.points] : undefined,
    color: zone.color,
  };

  if (zone.type === 0) {
    return { ...base, gaCapacity: Math.max(0, Math.floor(zone.gaCapacity || 0)), rows: [] };
  }

  return {
    ...base,
    gaCapacity: undefined,
    rows: zone.rows.map((row, index) => {
      const active = row.seats?.filter((s) => s.active).length
        ?? Math.max(0, Math.floor(row.seatCount || 0));
      const shared = {
        id: row.id,
        rowLabel: row.label.trim() || defaultRowLabel(index),
        displayOrder: index,
        seatCount: active,
      };
      if (row.seats) {
        // Layout tay → gửi ĐẦY ĐỦ danh sách (kể cả ghế tắt) để server giữ nguyên ý đồ
        return {
          ...shared,
          seats: row.seats.map((s) => ({
            id: s.id,
            seatNumber: s.n,
            // Keep the exact client coordinate. Rounding here made preview,
            // save and JSON round-trip disagree for legitimate decimal seats.
            positionX: s.positioned === false ? null : s.x,
            positionY: s.positioned === false ? null : s.y,
            isActive: s.active,
          })),
        };
      }
      return { ...shared, seatIds: row.seatIds };
    }),
  };
}

/** Build the DTO used by preview from the same request conversion as save.
 * Detailed seats, inactive flags, and positions are never collapsed to row counts. */
export function editorZonesToVenueMap(
  venueId: string,
  mapImageUrl: string | undefined,
  mapImageRotation: number,
  zones: EditorZone[],
): VenueMapDto {
  return {
    venueId,
    mapImageUrl,
    mapImageRotation,
    sections: zones.map((zone) => {
      const request = editorZoneToRequest(zone);
      return {
        id: request.id ?? zone.clientId,
        name: request.name,
        type: request.type,
        points: request.points,
        color: request.color,
        gaCapacity: request.gaCapacity,
        seatCount: request.type === 0 ? 0 : zoneSeatCapacity(zone),
        rows: (request.rows ?? []).map((row, rowIndex) => ({
          id: row.id ?? zone.rows[rowIndex]?.id ?? `preview-row-${rowIndex}`,
          rowLabel: row.rowLabel,
          displayOrder: row.displayOrder,
          seatCount: row.seatCount,
          seats: row.seats?.map((seat, seatIndex) => ({
            id: zone.rows[rowIndex]?.seats?.[seatIndex]?.id ?? `preview-seat-${rowIndex}-${seatIndex}`,
            seatNumber: seat.seatNumber,
            positionX: seat.positionX ?? null,
            positionY: seat.positionY ?? null,
            isActive: seat.isActive !== false,
          })),
        })),
      };
    }),
  };
}

// ============================================================
// Xoay ảnh nền (0/90/180/270)
// ============================================================

/**
 * Xoay mảng điểm phẳng [x,y,...] một bước 90° theo chiều kim đồng hồ
 * trong khung có chiều cao H: (x, y) → (H − y, x).
 *
 * Khi organizer xoay ảnh nền, ta xoay CẢ polygon để vị trí tương đối
 * giữa khu vực và ảnh không đổi; hệ tọa độ canvas mới có kích thước
 * hoán đổi (W' = H, H' = W khi lẻ 90°/270°).
 */
export function rotatePointsOnce(points: number[], frameHeight: number): number[] {
  const out = new Array<number>(points.length);
  for (let i = 0; i < points.length; i += 2) {
    out[i] = frameHeight - points[i + 1];
    out[i + 1] = points[i];
  }
  return out;
}

/** Kích thước canvas SAU xoay: lẻ 90°/270° thì hoán đổi W/H. */
export function rotatedSize(
  width: number,
  height: number,
  rotationDegrees: number,
): { width: number; height: number } {
  const rot = ((Math.round(rotationDegrees / 90) * 90) % 360 + 360) % 360;
  return rot === 90 || rot === 270 ? { width: height, height: width } : { width, height };
}

// ============================================================
// Export/import JSON (giống PoC MapEditor)
// ============================================================

export interface MapExportSeat extends SeatRequestDto {
  /** Export-only identity; MapDefinition still matches the save payload by SeatNumber. */
  id?: string;
}

export interface MapExportRow {
  id?: string;
  rowLabel: string;
  displayOrder: number;
  seatCount: number;
  seats?: MapExportSeat[];
}

export interface MapExportSection {
  id?: string;
  name: string;
  type: MapSectionTypeNumber;
  points?: number[];
  color?: string;
  gaCapacity?: number;
  rows?: MapExportRow[];
}

export interface MapExportFile {
  /** Deliberately explicit so old files are not silently treated as the current schema. */
  format: typeof MAP_EXPORT_FORMAT;
  schemaVersion: typeof MAP_EXPORT_SCHEMA_VERSION;
  venueId?: string;
  /** Live venue revision captured when the file was exported. */
  sourceVersion?: string | number;
  exportedAt: string;
  mapImageUrl?: string;
  mapImageRotation?: number;
  sections: MapExportSection[];
}

export function buildExportPayload(
  mapImageUrl: string | undefined,
  mapImageRotation: number,
  zones: EditorZone[],
  venueId?: string,
  exportedAt = new Date().toISOString(),
  sourceVersion?: string | number,
): MapExportFile {
  return {
    format: MAP_EXPORT_FORMAT,
    schemaVersion: MAP_EXPORT_SCHEMA_VERSION,
    venueId,
    sourceVersion,
    exportedAt,
    mapImageUrl,
    mapImageRotation,
    sections: zones.map((zone) => {
      const request = editorZoneToRequest(zone);
      return {
        ...request,
        id: zone.id || undefined,
        rows: request.rows?.map((row, rowIndex) => ({
          ...row,
          id: zone.rows[rowIndex]?.id || undefined,
          seats: row.seats?.map((seat, seatIndex) => ({
            ...seat,
            id: zone.rows[rowIndex]?.seats?.[seatIndex]?.id || undefined,
          })),
        })),
      };
    }),
  };
}
