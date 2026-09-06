import type { MapSectionDto, MapSeatDto, SaveVenueMapRequest } from '../shared/mapApi';

// ============================================================
// Editor-side zone model
// ============================================================

/** Một ghế trong layout chi tiết của hàng (chế độ chỉnh tay). */
export interface EditorSeat {
  /** Số ghế — duy nhất trong hàng */
  n: string;
  x: number;
  y: number;
  /** false = ghế bị tắt (không bán, không tính capacity) */
  active: boolean;
}

export interface EditorZoneRow {
  /** id của Row trên backend (nếu đã lưu lần nào đó) — giữ stable identity */
  id?: string;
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

type MapSectionTypeNumber = 0 | 1;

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
 * Sau đó LỌC point-in-polygon (ray casting) để loại các ghế nằm NGOÀI
 * polygon thực tế (polygon chéo/không đều) — không để lưới tràn ra ngoài.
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
    })).filter((s) => isPointInPolygon(s.x, s.y, points));
    return { rowLabel: row.label, seats };
  });
}

/**
 * Point-in-polygon (ray casting) — chuẩn, hoạt động với polygon lồi/lõm bất kỳ.
 * Trả true nếu điểm (x, y) nằm TRONG hoặc TRÊN biên polygon [x1,y1,x2,y2,...].
 */
export function isPointInPolygon(x: number, y: number, points: number[]): boolean {
  if (points.length < 6) return false;
  let inside = false;
  for (let i = 0, j = points.length - 2; i < points.length; j = i, i += 2) {
    const xi = points[i];
    const yi = points[i + 1];
    const xj = points[j];
    const yj = points[j + 1];
    const intersect =
      yi > y !== yj > y &&
      x < ((xj - xi) * (y - yi)) / (yj - yi) + xi;
    if (intersect) inside = !inside;
  }
  return inside;
}

/** Số ghế thực tế có thể đặt trong polygon (lưới sau lọc) — để cảnh báo khi bị lọc mất. */
export function countSeatsInsidePolygon(
  points: number[],
  rows: { label: string; seatCount: number }[],
): { label: string; expected: number; actual: number }[] {
  return generateSeatPositions(points, rows).map((r) => ({
    label: r.rowLabel,
    expected: rows.find((x) => x.label === r.rowLabel)?.seatCount ?? 0,
    actual: r.seats.length,
  }));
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
  return zone.rows.map((row, rowIndex) => {
    if (row.seats && row.seats.length >= 0) {
      return { label: row.label, seats: row.seats, generated: false };
    }
    const pts = grid.get(row.label)
      ?? generateSeatPositions(zone.points, [{ label: row.label, seatCount: row.seatCount }])[0]?.seats
      ?? [];
    void rowIndex;
    return {
      label: row.label,
      seats: pts.map((p, i) => ({ n: String(i + 1), x: p.x, y: p.y, active: true })),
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
  return String(nums.length > 0 ? Math.max(...nums) + 1 : (row.seats?.length ?? 0) + 1);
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
    id: section.id,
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
            seats: (r.seats ?? []).map(
              (s: MapSeatDto): EditorSeat => ({
                n: s.seatNumber,
                x: s.positionX ?? 0,
                y: s.positionY ?? 0,
                active: s.isActive,
              }),
            ),
          }))
        : [],
  };
}

/** Làm tròn toạ độ tới 2 số thập phân để payload gọn và khớp decimal(18,4). */
function roundPoints(points: number[]): number[] {
  return points.map((v) => Math.round(v * 100) / 100);
}

/** Xoay danh sách ghế một bước 90° CW trong khung cao H — dùng khi xoay ảnh nền. */
export function rotateSeatsOnce(seats: EditorSeat[], frameHeight: number): EditorSeat[] {
  return seats.map((s) => ({ ...s, x: frameHeight - s.y, y: s.x }));
}

export function editorZoneToRequest(zone: EditorZone): SaveVenueMapRequest['sections'][number] {
  const base: SaveVenueMapRequest['sections'][number] = {
    id: zone.id,
    name: zone.name.trim(),
    type: zone.type,
    points: zone.points.length >= 6 ? roundPoints(zone.points) : undefined,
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
            seatNumber: s.n,
            positionX: Math.round(s.x * 100) / 100,
            positionY: Math.round(s.y * 100) / 100,
            isActive: s.active,
          })),
        };
      }
      return shared;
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

export interface MapExportFile {
  schemaVersion: 1;
  exportedAt: string;
  mapImageUrl?: string;
  mapImageRotation?: number;
  sections: SaveVenueMapRequest['sections'];
}

export function buildExportPayload(
  mapImageUrl: string | undefined,
  mapImageRotation: number,
  zones: EditorZone[],
): MapExportFile {
  return {
    schemaVersion: 1,
    exportedAt: new Date().toISOString(),
    mapImageUrl,
    mapImageRotation,
    sections: zones.map(editorZoneToRequest),
  };
}
