import type { SaveVenueMapRequest } from '../shared/mapApi';
import {
  MAP_EXPORT_FORMAT,
  MAP_EXPORT_SCHEMA_VERSION,
  PRESET_COLORS,
  nextClientId,
  type EditorSeat,
  type EditorZone,
  type EditorZoneRow,
  type MapExportFile,
  type MapExportRow,
} from './mapModel';
import { MAP_LIMITS, mapIdKey, validateMapRequest, type MapValidationOptions } from './mapValidation';

export { MAP_LIMITS, MAP_EXPORT_FORMAT, MAP_EXPORT_SCHEMA_VERSION };

export interface MapImportOptions extends MapValidationOptions {
  venueId?: string;
  /** Explicitly opt in to importing a venue-less template; normal map imports fail closed. */
  allowVenueTemplate?: boolean;
  knownSectionIds?: ReadonlySet<string>;
  knownRowIds?: ReadonlySet<string>;
  knownSeatIds?: ReadonlySet<string>;
  currentZones?: EditorZone[];
  /** Current live revision; imports from another revision fail closed. */
  currentVersion?: string | number;
}

export interface ParsedMapImport {
  file: MapExportFile;
  zones: EditorZone[];
  mapImageUrl?: string;
  mapImageRotation: number;
}

export class MapImportError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'MapImportError';
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return !!value && typeof value === 'object' && !Array.isArray(value);
}

function normalized(value: string): string {
  return value.trim().toLocaleLowerCase('vi-VN');
}

// Reserve explicit IDs across the whole file before matching any old names or
// numbers. A renamed item can otherwise lend its ID to another item appearing first.
function importIds(knownIds?: ReadonlySet<string>) {
  const known = knownIds && new Set([...knownIds].map(mapIdKey));
  const reserved = new Set<string>();
  function reserve(id: unknown) {
    if (typeof id === 'string' && id) reserved.add(mapIdKey(id));
  }
  function claim(id: string | undefined) {
    if (!id) return undefined;
    const key = mapIdKey(id);
    if (!key || reserved.has(key) || (known && !known.has(key))) return undefined;
    reserved.add(key);
    return id;
  }
  function match<T extends { id?: string }>(
    items: T[] | undefined, id: string | undefined, name: string, getName: (item: T) => string,
  ) {
    if (id) return items?.find((item) => item.id && mapIdKey(item.id) === mapIdKey(id));
    const candidate = items?.find((item) => normalized(getName(item)) === normalized(name));
    return candidate?.id && !claim(candidate.id) ? undefined : candidate;
  }
  return { known, reserve, claim, match };
}

function normalizeRotation(value: unknown): number {
  if (value == null) return 0;
  if (typeof value !== 'number' || ![0, 90, 180, 270].includes(value)) {
    throw new MapImportError('mapImageRotation chỉ được là 0, 90, 180 hoặc 270.');
  }
  return value;
}

/** Parse and validate an export before it can mutate editor state. No network or
 * publish operation happens here. */
export function parseMapImport(text: string, options: MapImportOptions = {}): ParsedMapImport {
  if (new TextEncoder().encode(text).byteLength > MAP_LIMITS.importBytes) {
    throw new MapImportError(`File quá lớn (tối đa ${Math.floor(MAP_LIMITS.importBytes / 1024 / 1024)} MB).`);
  }

  let value: unknown;
  try {
    value = JSON.parse(text) as unknown;
  } catch {
    throw new MapImportError('File không phải JSON hợp lệ.');
  }
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    throw new MapImportError('Cấu trúc file map không hợp lệ.');
  }
  const file = value as MapExportFile;
  if (file.schemaVersion !== MAP_EXPORT_SCHEMA_VERSION) {
    throw new MapImportError(`schemaVersion không được hỗ trợ (chỉ nhận phiên bản ${MAP_EXPORT_SCHEMA_VERSION}).`);
  }
  if (file.format !== MAP_EXPORT_FORMAT) {
    throw new MapImportError('Định dạng file map không hỗ trợ hoặc thiếu format.');
  }
  if (options.venueId !== undefined && (typeof options.venueId !== 'string' || !options.venueId.trim())) {
    throw new MapImportError('Venue đích không hợp lệ.');
  }
  if (file.venueId === undefined) {
    if (options.venueId !== undefined || !options.allowVenueTemplate) {
      throw new MapImportError('File map thiếu venueId; chỉ template mới được phép bỏ qua venueId.');
    }
  } else if (typeof file.venueId !== 'string' || !file.venueId.trim()) {
    throw new MapImportError('venueId trong file map không hợp lệ.');
  } else if (options.venueId !== undefined && file.venueId !== options.venueId) {
    throw new MapImportError('File map thuộc venue khác; không thể nhập vào venue hiện tại.');
  }
  if (file.mapImageUrl !== undefined && typeof file.mapImageUrl !== 'string') {
    throw new MapImportError('mapImageUrl trong file map không hợp lệ.');
  }
  if (typeof file.exportedAt !== 'string' || !file.exportedAt.trim()) {
    throw new MapImportError('exportedAt trong file map không hợp lệ hoặc bị thiếu.');
  }
  if (options.currentVersion != null && file.sourceVersion == null) {
    throw new MapImportError('File map thiếu sourceVersion; không thể xác nhận cùng revision với venue hiện tại.');
  }
  if (file.sourceVersion != null
    && options.currentVersion != null
    && String(file.sourceVersion) !== String(options.currentVersion)) {
    throw new MapImportError(
      `File map được xuất từ revision ${String(file.sourceVersion)}, trong khi venue hiện tại ở revision ${String(options.currentVersion)}. Hãy tải bản mới trước khi nhập.`,
    );
  }
  if (!Array.isArray(file.sections)) {
    throw new MapImportError('File map thiếu mảng sections hợp lệ.');
  }

  // Validate IDs before conversion so an import cannot smuggle a section/row/seat
  // from another venue into the replace-all payload.
  const sectionIds = importIds(options.knownSectionIds);
  const rowIds = importIds(options.knownRowIds);
  const seatIds = importIds(options.knownSeatIds);
  const resizedRows = new Map<MapExportRow, number>();
  file.sections.forEach((section, sectionIndex) => {
    if (!isRecord(section)) {
      throw new MapImportError(`Section ${sectionIndex + 1} không có cấu trúc hợp lệ.`);
    }
    if (section.rows != null && !Array.isArray(section.rows)) {
      throw new MapImportError(`Danh sách hàng của section ${sectionIndex + 1} không hợp lệ.`);
    }
    if (section.color !== undefined && typeof section.color !== 'string') {
      throw new MapImportError(`Màu của section ${sectionIndex + 1} không hợp lệ.`);
    }
    sectionIds.reserve(section.id);
    (section.rows ?? []).forEach((row, rowIndex) => {
      if (!isRecord(row)) {
        throw new MapImportError(`Hàng ${rowIndex + 1} của section ${sectionIndex + 1} không hợp lệ.`);
      }
      if (row.seats != null && !Array.isArray(row.seats)) {
        throw new MapImportError(`Danh sách ghế của hàng ${rowIndex + 1} không hợp lệ.`);
      }
      rowIds.reserve(row.id);
      if (Array.isArray(row.seatIds)) {
        row.seatIds.forEach(seatIds.reserve);
        // Early schema-1 exports kept the original IDs after shrinking a grid.
        // Validate the entire original grid, including the unused IDs and limits.
        if (file.schemaVersion === 1 && row.seats == null && Number.isInteger(row.seatCount)
          && row.seatCount >= 0 && row.seatCount < row.seatIds.length) {
          resizedRows.set(row, row.seatCount);
          row.seatCount = row.seatIds.length;
        }
      }
      (row.seats ?? []).forEach((seat, seatIndex) => {
        if (!isRecord(seat)) {
          throw new MapImportError(`Ghế ${seatIndex + 1} của hàng ${rowIndex + 1} không hợp lệ.`);
        }
        const hasPosition = seat.positionX != null && seat.positionY != null
          && Number.isFinite(seat.positionX) && Number.isFinite(seat.positionY);
        if (!hasPosition && seat.isActive !== false) {
          throw new MapImportError(
            `Ghế ${seatIndex + 1} của hàng ${rowIndex + 1} chưa có tọa độ; không thể nhập layout không xác định vị trí.`,
          );
        }
        if (seat.isActive !== undefined && typeof seat.isActive !== 'boolean') {
          throw new MapImportError(`isActive của ghế ${seatIndex + 1} không hợp lệ.`);
        }
        seatIds.reserve(seat.id);
      });
    });
  });

  const request: SaveVenueMapRequest = {
    mapImageUrl: file.mapImageUrl,
    mapImageRotation: normalizeRotation(file.mapImageRotation),
    sections: file.sections,
  };
  const issues = validateMapRequest(request, {
    knownSectionIds: sectionIds.known,
    knownRowIds: rowIds.known,
    knownSeatIds: seatIds.known,
  });
  if (issues.length > 0) {
    throw new MapImportError(issues.map((issue) => issue.message).join(' '));
  }
  for (const [row, count] of resizedRows) {
    row.seatCount = count;
    row.seatIds = row.seatIds?.slice(0, count);
  }

  const usedClientIds = new Set<string>();
  const zones = file.sections.map((section, index) => {
    const incomingId = section.id || undefined;
    const current = sectionIds.match(options.currentZones, incomingId, section.name, (zone) => zone.name);
    // Drafts saved by older imports can already contain duplicate client IDs.
    const clientId = current && !usedClientIds.has(current.clientId) ? current.clientId : nextClientId();
    usedClientIds.add(clientId);
    const rows = (section.rows ?? []).map((row) => {
      const currentRow = rowIds.match(current?.rows, row.id, row.rowLabel, (candidate) => candidate.label);
      let generatedIds = row.seatIds;
      if (row.seats == null && generatedIds == null && currentRow?.seatIds) {
        // Older files omit grid IDs. Restore a contiguous prefix only: skipping
        // an unavailable ID would shift every following seat to the wrong number.
        generatedIds = [];
        for (const id of currentRow.seatIds.slice(0, row.seatCount)) {
          const claimed = seatIds.claim(id);
          if (!claimed) break;
          generatedIds.push(claimed);
        }
      }
      const seats = row.seats == null ? undefined : row.seats.map((seat) => {
        const seatId = seat.id || seatIds.claim(
          currentRow?.seats?.find((candidate) => candidate.n === seat.seatNumber)?.id,
        );
        const positioned = seat.positionX != null && seat.positionY != null
          && Number.isFinite(seat.positionX) && Number.isFinite(seat.positionY);
        return {
          id: seatId,
          n: seat.seatNumber,
          x: positioned ? Number(seat.positionX) : 0,
          y: positioned ? Number(seat.positionY) : 0,
          positioned,
          active: seat.isActive !== false,
        } satisfies EditorSeat;
      });
      return {
        id: row.id || currentRow?.id,
        label: row.rowLabel,
        seatCount: row.seatCount,
        seatIds: generatedIds,
        seats,
      } satisfies EditorZoneRow;
    });
    return {
      id: incomingId || current?.id,
      clientId,
      name: section.name,
      type: section.type,
      points: section.points ? [...section.points] : [],
      color: section.color ?? current?.color ?? PRESET_COLORS[index % PRESET_COLORS.length],
      gaCapacity: section.gaCapacity ?? 0,
      rows: section.type === 1 ? rows : [],
    } satisfies EditorZone;
  });

  return {
    file,
    zones,
    mapImageUrl: file.mapImageUrl,
    mapImageRotation: normalizeRotation(file.mapImageRotation),
  };
}
