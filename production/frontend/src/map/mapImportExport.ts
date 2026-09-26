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
} from './mapModel';
import { MAP_LIMITS, validateMapRequest, type MapValidationOptions } from './mapValidation';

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

function idNormalized(value: string): string {
  return value.trim().toLowerCase();
}

function hasKnownId(known: ReadonlySet<string> | undefined, id: string): boolean {
  return !known || known.has(idNormalized(id));
}

function rejectForeignId(id: unknown, known: ReadonlySet<string> | undefined, label: string): void {
  if (typeof id === 'string' && id.length > 0 && !hasKnownId(known, id)) {
    throw new MapImportError(`${label} "${id}" không thuộc venue/map hiện tại.`);
  }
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
  const knownSectionIds = options.knownSectionIds;
  const knownRowIds = options.knownRowIds;
  const knownSeatIds = options.knownSeatIds;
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
    rejectForeignId(section.id, knownSectionIds, `ID section ${sectionIndex + 1}`);
    (section.rows ?? []).forEach((row, rowIndex) => {
      if (!isRecord(row)) {
        throw new MapImportError(`Hàng ${rowIndex + 1} của section ${sectionIndex + 1} không hợp lệ.`);
      }
      if (row.seats != null && !Array.isArray(row.seats)) {
        throw new MapImportError(`Danh sách ghế của hàng ${rowIndex + 1} không hợp lệ.`);
      }
      rejectForeignId(row.id, knownRowIds, 'ID hàng');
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
        rejectForeignId(seat.id, knownSeatIds, 'ID ghế');
      });
    });
  });

  // The request validator sees the same shape that will be sent on save. The
  // extra seat id is intentionally accepted for export/import only.
  const request = {
    mapImageUrl: file.mapImageUrl,
    mapImageRotation: normalizeRotation(file.mapImageRotation),
    sections: file.sections,
  } as unknown as SaveVenueMapRequest;
  const issues = validateMapRequest(request, {
    knownSectionIds: knownSectionIds ? new Set([...knownSectionIds].map(idNormalized)) : undefined,
    knownRowIds: knownRowIds ? new Set([...knownRowIds].map(idNormalized)) : undefined,
    knownSeatIds: knownSeatIds ? new Set([...knownSeatIds].map(idNormalized)) : undefined,
  });
  if (issues.length > 0) {
    throw new MapImportError(issues.map((issue) => issue.message).join(' '));
  }

  const zones = file.sections.map((section, index) => {
    const incomingId = section.id || undefined;
    const current = options.currentZones?.find((zone) =>
      (incomingId && zone.id && idNormalized(zone.id) === idNormalized(incomingId))
      || normalized(zone.name) === normalized(section.name),
    );
    const rows = (section.rows ?? []).map((row) => {
      const currentRow = current?.rows.find((candidate) =>
        (row.id && candidate.id && idNormalized(candidate.id) === idNormalized(row.id))
        || normalized(candidate.label) === normalized(row.rowLabel),
      );
      const seats = row.seats == null ? undefined : row.seats.map((seat) => {
        const currentSeat = currentRow?.seats?.find((candidate) =>
          (seat.id && candidate.id && idNormalized(candidate.id) === idNormalized(seat.id))
          || candidate.n === seat.seatNumber,
        );
        const positioned = seat.positionX != null && seat.positionY != null
          && Number.isFinite(seat.positionX) && Number.isFinite(seat.positionY);
        return {
          id: seat.id || currentSeat?.id,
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
        seats,
      } satisfies EditorZoneRow;
    });
    return {
      id: incomingId || current?.id,
      clientId: current?.clientId ?? nextClientId(),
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
