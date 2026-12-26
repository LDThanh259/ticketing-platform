import type {
  MapSectionDto,
  MapRowDto,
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
  if (zone.type !== 1) return [];
  if (zone.points.length < 6) {
    // Imported sections may have real seat positions but no boundary to generate a grid from.
    return zone.rows.map((row) => ({ label: row.label, seats: row.seats ?? [], generated: false }));
  }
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
  if (zone.points.length < 6) return [...zone.rows];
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
        rowLabel: (row.label ?? '').trim() || defaultRowLabel(index),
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
      return { ...shared, seatIds: row.seatIds?.slice(0, active) };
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

export function isGuid(id?: string | null): boolean {
  return Boolean(id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id));
}

export function ensureGuid(id?: string | null): string {
  return isGuid(id) ? (id as string) : crypto.randomUUID();
}

/**
 * Builds a valid VenueMapDto snapshot conforming to MapSnapshotValidator:
 * - All section, row, and seat IDs are strictly valid GUIDs.
 * - For seated zones, preserve seat positions and leave unplaced seats unpositioned.
 * - For GA zones, rows are strictly empty array, gaCapacity is >= 0, seatCount is 0.
 * Also returns updatedZones with the assigned GUIDs so local editor state stays in sync.
 */
export function editorZonesToSnapshot(
  venueId: string,
  mapImageUrl: string | undefined,
  mapImageRotation: number,
  zones: EditorZone[],
): { snapshot: VenueMapDto; updatedZones: EditorZone[] } {
  const updatedZones: EditorZone[] = [];
  const sections: MapSectionDto[] = [];

  for (const zone of zones) {
    const sectionId = ensureGuid(zone.id);
    // The snapshot API accepts an omitted boundary, but rejects an empty polygon.
    const points = zone.points.length ? [...zone.points] : undefined;

    if (zone.type === 0) {
      // General Admission
      const gaCap = Math.max(0, Math.floor(zone.gaCapacity || 0));
      sections.push({
        id: sectionId,
        name: zone.name,
        type: 0,
        points,
        color: zone.color,
        gaCapacity: gaCap,
        seatCount: 0,
        rows: [],
      });
      updatedZones.push({
        ...zone,
        id: sectionId,
        gaCapacity: gaCap,
        rows: [],
      });
    } else {
      // Seated section
      const renderedRows = displaySeatRows(zone);
      const updatedRows: EditorZone['rows'] = [];
      const sectionRows: MapRowDto[] = [];

      for (let rIdx = 0; rIdx < zone.rows.length; rIdx++) {
        const row = zone.rows[rIdx];
        const rowId = ensureGuid(row.id);
        const rLabel = (row.label || '').trim() || defaultRowLabel(rIdx);
        const renderedRow = renderedRows[rIdx];
        const sourceSeats = row.seats ?? renderedRow?.seats ?? [];
        if (row.seatCount > 0 && !sourceSeats.length) {
          throw new Error(`Không thể lưu cấu hình suất diễn vì hàng ${rLabel} trong khu ${zone.name} chưa có vị trí ghế.`);
        }

        const finalSeats: EditorSeat[] = sourceSeats.map((seat, sIdx) => ({
          id: ensureGuid(seat.id),
          n: seat.n || String(sIdx + 1),
          x: Number.isFinite(seat.x) ? seat.x : 0,
          y: Number.isFinite(seat.y) ? seat.y : 0,
          active: seat.active !== false,
          positioned: seat.positioned !== false && Number.isFinite(seat.x) && Number.isFinite(seat.y),
        }));

        const activeCount = finalSeats.filter((s) => s.active).length;

        updatedRows.push({
          id: rowId,
          label: rLabel,
          seatCount: activeCount,
          seats: finalSeats,
        });

        sectionRows.push({
          id: rowId,
          rowLabel: rLabel,
          displayOrder: rIdx,
          seatCount: activeCount,
          seats: finalSeats.map((s) => ({
            id: s.id!,
            seatNumber: s.n,
            positionX: s.positioned ? s.x : null,
            positionY: s.positioned ? s.y : null,
            isActive: s.active,
          })),
        });
      }

      const totalActiveSeats = sectionRows.reduce((sum, r) => sum + r.seatCount, 0);

      sections.push({
        id: sectionId,
        name: zone.name,
        type: 1,
        points,
        color: zone.color,
        seatCount: totalActiveSeats,
        rows: sectionRows,
      });

      updatedZones.push({
        ...zone,
        id: sectionId,
        rows: updatedRows,
      });
    }
  }

  return {
    snapshot: {
      venueId,
      mapImageUrl,
      mapImageRotation,
      sections,
    },
    updatedZones,
  };
}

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
  /** Existing generated seats, in number order. Newly added seats may not have IDs yet. */
  seatIds?: string[];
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

interface CachedGeometry {
  coords: Float64Array;
  minPitch: number;
  radiusByScale: Map<string, number>;
}

/**
 * Cache for computed geometries.
 * Key: bucketKey string (rows.length, totalPositioned, bbox, hash).
 * Value: array of CachedGeometry in that bucket (handles any hash collision with full geometry verification).
 */
const geometryCache = new Map<string, CachedGeometry[]>();

/**
 * WeakMap cache when the exact rows object reference is reused across renders.
 */
const weakRowsCache = new WeakMap<
  Array<{ seats?: Array<{ x?: number | null; y?: number | null; positioned?: boolean }> }>,
  Map<string, number>
>();

const MAX_GEOMETRY_ENTRIES = 250;
let totalCachedGeometries = 0;

function addCachedGeometry(bucketKey: string, cached: CachedGeometry) {
  if (totalCachedGeometries >= MAX_GEOMETRY_ENTRIES) {
    const firstBucketKey = geometryCache.keys().next().value;
    if (firstBucketKey !== undefined) {
      const removed = geometryCache.get(firstBucketKey);
      if (removed) totalCachedGeometries -= removed.length;
      geometryCache.delete(firstBucketKey);
    }
  }
  let bucket = geometryCache.get(bucketKey);
  if (!bucket) {
    bucket = [];
    geometryCache.set(bucketKey, bucket);
  }
  bucket.push(cached);
  totalCachedGeometries++;
}

function areCoordsEqual(a: Float64Array, b: Float64Array): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (a[i] !== b[i]) return false;
  }
  return true;
}

export function clearSeatRadiusCache(): void {
  geometryCache.clear();
  totalCachedGeometries = 0;
}

/**
 * Giới hạn bán kính ghế theo khoảng cách giữa các ghế và khoảng cách hàng,
 * tránh chồng lấn trên các sơ đồ dày (nhiều ghế trong khoảng hẹp) ở mọi góc xoay.
 * Sử dụng phân vùng không gian (bounding-box pruning) và bộ nhớ đệm xác minh geometry đầy đủ.
 */
export function computeSeatRadius(
  rows: Array<{ seats?: Array<{ x?: number | null; y?: number | null; positioned?: boolean }> }>,
  fitScale: number,
  defaultRadius = 7,
): number {
  const preferredRadius = defaultRadius / Math.max(0.01, fitScale);
  const scaleKey = `${fitScale}:${defaultRadius}`;

  const weakEntry = weakRowsCache.get(rows);
  const weakCached = weakEntry?.get(scaleKey);
  if (weakCached !== undefined) return weakCached;

  interface PositionedSeat {
    x: number;
    y: number;
  }

  interface RowBox {
    minX: number;
    maxX: number;
    minY: number;
    maxY: number;
    seats: PositionedSeat[];
  }

  // Đếm tổng số ghế đã định vị để cấp phát mảng tọa độ Float64Array một lần duy nhất
  let count = 0;
  for (const row of rows) {
    if (row.seats) {
      for (let i = 0; i < row.seats.length; i++) {
        const s = row.seats[i];
        if (s.positioned !== false && typeof s.x === 'number' && typeof s.y === 'number') {
          count++;
        }
      }
    }
  }

  if (count < 2) {
    return Math.max(1.5, preferredRadius);
  }

  const currentCoords = new Float64Array(count * 2);
  let coordIndex = 0;
  let globalMinX = Number.POSITIVE_INFINITY;
  let globalMaxX = Number.NEGATIVE_INFINITY;
  let globalMinY = Number.POSITIVE_INFINITY;
  let globalMaxY = Number.NEGATIVE_INFINITY;
  let hash1 = 0;
  let hash2 = 0;
  const rowBoxes: RowBox[] = [];

  for (const row of rows) {
    const positioned = (row.seats ?? []).filter(
      (s): s is PositionedSeat =>
        s.positioned !== false && typeof s.x === 'number' && typeof s.y === 'number',
    );
    if (positioned.length === 0) continue;

    let rowMinX = Number.POSITIVE_INFINITY;
    let rowMaxX = Number.NEGATIVE_INFINITY;
    let rowMinY = Number.POSITIVE_INFINITY;
    let rowMaxY = Number.NEGATIVE_INFINITY;

    for (const s of positioned) {
      if (s.x < rowMinX) rowMinX = s.x;
      if (s.x > rowMaxX) rowMaxX = s.x;
      if (s.y < rowMinY) rowMinY = s.y;
      if (s.y > rowMaxY) rowMaxY = s.y;

      currentCoords[coordIndex++] = s.x;
      currentCoords[coordIndex++] = s.y;

      const xi = Math.round(s.x * 100);
      const yi = Math.round(s.y * 100);
      hash1 = ((hash1 << 5) - hash1 + (xi * 31 + yi)) | 0;
      hash2 = (Math.imul(hash2 ^ xi, 16777619) ^ yi) | 0;
    }

    if (rowMinX < globalMinX) globalMinX = rowMinX;
    if (rowMaxX > globalMaxX) globalMaxX = rowMaxX;
    if (rowMinY < globalMinY) globalMinY = rowMinY;
    if (rowMaxY > globalMaxY) globalMaxY = rowMaxY;

    rowBoxes.push({
      minX: rowMinX,
      maxX: rowMaxX,
      minY: rowMinY,
      maxY: rowMaxY,
      seats: positioned,
    });
  }

  // Khóa bucket theo số hàng, số ghế, bounding box và 2 giá trị hash
  const bucketKey = `${rows.length}:${count}:${globalMinX.toFixed(2)},${globalMinY.toFixed(2)},${globalMaxX.toFixed(2)},${globalMaxY.toFixed(2)}:${hash1}_${hash2}`;
  const bucket = geometryCache.get(bucketKey);
  let matchedGeometry: CachedGeometry | undefined;

  // Xác minh geometry đầy đủ: chỉ tái sử dụng cache khi toàn bộ tọa độ ghế khớp 100%
  if (bucket) {
    for (let i = 0; i < bucket.length; i++) {
      if (areCoordsEqual(bucket[i].coords, currentCoords)) {
        matchedGeometry = bucket[i];
        break;
      }
    }
  }

  if (matchedGeometry) {
    const cachedRadius = matchedGeometry.radiusByScale.get(scaleKey);
    if (cachedRadius !== undefined) {
      let entry = weakRowsCache.get(rows);
      if (!entry) {
        entry = new Map();
        weakRowsCache.set(rows, entry);
      }
      entry.set(scaleKey, cachedRadius);
      return cachedRadius;
    }

    const finalRadius = Number.isFinite(matchedGeometry.minPitch) && matchedGeometry.minPitch > 0
      ? Math.max(1.5, Math.min(preferredRadius, matchedGeometry.minPitch * 0.42))
      : Math.max(1.5, preferredRadius);

    matchedGeometry.radiusByScale.set(scaleKey, finalRadius);
    let entry = weakRowsCache.get(rows);
    if (!entry) {
      entry = new Map();
      weakRowsCache.set(rows, entry);
    }
    entry.set(scaleKey, finalRadius);
    return finalRadius;
  }

  let minPitch = Number.POSITIVE_INFINITY;

  // 1. Khoảng cách giữa các ghế liền kề trong cùng hàng (bất biến với mọi góc xoay)
  for (const box of rowBoxes) {
    if (box.seats.length < 2) continue;

    const dirX = box.maxX - box.minX;
    const dirY = box.maxY - box.minY;
    const sorted = Math.hypot(dirX, dirY) > 0.1
      ? [...box.seats].sort((a, b) => (a.x * dirX + a.y * dirY) - (b.x * dirX + b.y * dirY))
      : box.seats;
    box.seats = sorted;

    for (let i = 1; i < sorted.length; i++) {
      const dist = Math.hypot(sorted[i].x - sorted[i - 1].x, sorted[i].y - sorted[i - 1].y);
      if (dist > 0.1 && dist < minPitch) {
        minPitch = dist;
      }
    }
  }

  // 2. Khoảng cách giữa các ghế thuộc các hàng khác nhau (thu hẹp tìm kiếm theo không gian)
  if (rowBoxes.length >= 2) {
    const spanX = globalMaxX - globalMinX;
    const spanY = globalMaxY - globalMinY;
    const sortByX = spanX >= spanY;

    if (sortByX) {
      rowBoxes.sort((a, b) => a.minX - b.minX);
    } else {
      rowBoxes.sort((a, b) => a.minY - b.minY);
    }

    for (let i = 0; i < rowBoxes.length; i++) {
      const bI = rowBoxes[i];
      for (let j = i + 1; j < rowBoxes.length; j++) {
        const bJ = rowBoxes[j];

        // Nếu khoảng cách bounding box theo trục chính vượt quá minPitch đã biết,
        // vì rowBoxes đã sắp xếp theo trục này nên tất cả các hàng sau j cũng >= minPitch -> break sớm.
        if (Number.isFinite(minPitch)) {
          if (sortByX) {
            if (bJ.minX - bI.maxX >= minPitch) break;
          } else {
            if (bJ.minY - bI.maxY >= minPitch) break;
          }
        }

        const dx = Math.max(0, Math.max(bI.minX - bJ.maxX, bJ.minX - bI.maxX));
        if (dx >= minPitch) continue;
        const dy = Math.max(0, Math.max(bI.minY - bJ.maxY, bJ.minY - bI.maxY));
        if (dy >= minPitch) continue;

        for (const sI of bI.seats) {
          for (const sJ of bJ.seats) {
            if (Math.abs(sI.x - sJ.x) >= minPitch || Math.abs(sI.y - sJ.y) >= minPitch) continue;
            const d = Math.hypot(sI.x - sJ.x, sI.y - sJ.y);
            if (d > 0.1 && d < minPitch) {
              minPitch = d;
            }
          }
        }
      }
    }
  }

  const finalRadius = Number.isFinite(minPitch) && minPitch > 0
    ? Math.max(1.5, Math.min(preferredRadius, minPitch * 0.42))
    : Math.max(1.5, preferredRadius);

  const newGeometry: CachedGeometry = {
    coords: currentCoords,
    minPitch,
    radiusByScale: new Map([[scaleKey, finalRadius]]),
  };
  addCachedGeometry(bucketKey, newGeometry);

  let entry = weakRowsCache.get(rows);
  if (!entry) {
    entry = new Map();
    weakRowsCache.set(rows, entry);
  }
  entry.set(scaleKey, finalRadius);

  return finalRadius;
}
