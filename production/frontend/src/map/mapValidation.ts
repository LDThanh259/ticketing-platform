import type { SaveVenueMapRequest } from '../shared/mapApi';
import { editorZoneToRequest, type EditorZone } from './mapModel';

/** Limits mirror Ticketing.MapDefinition, with a client-only polygon ceiling
 * to keep quadratic self-intersection checks bounded. */
export const MAP_LIMITS = {
  sections: 100,
  rowsPerSection: 200,
  rowsTotal: 2_000,
  seatsPerRow: 200,
  seatsTotal: 50_000,
  gaCapacity: 100_000,
  coordinate: 100_000,
  importBytes: 5 * 1024 * 1024,
  // Self-intersection checks are quadratic; cap client-side work before parsing.
  // ponytail: raise this only if the MapDefinition contract supports larger polygons.
  polygonVertices: 2_000,
} as const;

export type MapValidationCode =
  | 'required'
  | 'duplicate'
  | 'invalid'
  | 'limit'
  | 'foreign-id'
  | 'stable-id'
  | 'capacity';

export interface MapValidationIssue {
  code: MapValidationCode;
  path: string;
  message: string;
  edgeIndices?: [number, number];
}

export interface MapValidationOptions {
  knownSectionIds?: ReadonlySet<string>;
  knownRowIds?: ReadonlySet<string>;
  knownSeatIds?: ReadonlySet<string>;
  /** Existing section name -> stable id. It catches an edit that accidentally
   * drops the id while keeping the name. */
  stableSectionNames?: ReadonlyMap<string, string>;
}

function add(
  issues: MapValidationIssue[],
  code: MapValidationCode,
  path: string,
  message: string,
  edgeIndices?: [number, number],
): void {
  issues.push(edgeIndices ? { code, path, message, edgeIndices } : { code, path, message });
}

function text(value: unknown): value is string {
  return typeof value === 'string';
}

function key(value: string): string {
  return value.trim().toLocaleLowerCase('vi-VN');
}

export function mapIdKey(value: string): string {
  return value.trim().toLowerCase();
}

function finiteInRange(value: unknown, limit: number): value is number {
  return typeof value === 'number' && Number.isFinite(value) && Math.abs(value) <= limit;
}

function orientation(a: [number, number], b: [number, number], c: [number, number]): number {
  return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
}

function onSegment(a: [number, number], b: [number, number], p: [number, number]): boolean {
  return (
    Math.min(a[0], b[0]) <= p[0] + Number.EPSILON
    && p[0] - Number.EPSILON <= Math.max(a[0], b[0])
    && Math.min(a[1], b[1]) <= p[1] + Number.EPSILON
    && p[1] - Number.EPSILON <= Math.max(a[1], b[1])
  );
}

function segmentsIntersect(
  a: [number, number],
  b: [number, number],
  c: [number, number],
  d: [number, number],
): boolean {
  const o1 = orientation(a, b, c);
  const o2 = orientation(a, b, d);
  const o3 = orientation(c, d, a);
  const o4 = orientation(c, d, b);
  if (((o1 > 0 && o2 < 0) || (o1 < 0 && o2 > 0)) && ((o3 > 0 && o4 < 0) || (o3 < 0 && o4 > 0))) {
    return true;
  }
  if (o1 === 0 && onSegment(a, b, c)) return true;
  if (o2 === 0 && onSegment(a, b, d)) return true;
  if (o3 === 0 && onSegment(c, d, a)) return true;
  if (o4 === 0 && onSegment(c, d, b)) return true;
  return false;
}

/** Validate a flat polygon. An empty polygon is allowed by the backend for
 * metadata-only sections, but a non-empty one must be a simple non-zero-area
 * polygon with finite coordinates. */
export function validatePolygon(points: unknown, path: string, issues: MapValidationIssue[]): void {
  if (points == null) return;
  if (!Array.isArray(points)) {
    add(issues, 'invalid', path, 'Polygon phải là mảng tọa độ phẳng.');
    return;
  }
  if (points.length === 0) return;
  if (points.length < 6 || points.length % 2 !== 0) {
    add(issues, 'invalid', path, 'Polygon cần ít nhất 3 đỉnh và số tọa độ phải chẵn.');
    return;
  }
  if (points.length / 2 > MAP_LIMITS.polygonVertices) {
    add(issues, 'limit', path, `Polygon tối đa ${MAP_LIMITS.polygonVertices} đỉnh.`);
    return;
  }
  const vertices: Array<[number, number]> = [];
  for (let i = 0; i < points.length; i += 2) {
    const x = points[i];
    const y = points[i + 1];
    if (!finiteInRange(x, MAP_LIMITS.coordinate) || !finiteInRange(y, MAP_LIMITS.coordinate)) {
      add(issues, 'invalid', `${path}[${i}]`, 'Tọa độ polygon phải finite và không vượt ±100000.');
      return;
    }
    vertices.push([x, y]);
  }
  const seenVertices = new Set<string>();
  for (const [x, y] of vertices) {
    const vertexKey = `${x},${y}`;
    if (seenVertices.has(vertexKey)) {
      add(issues, 'invalid', path, 'Polygon có đỉnh trùng lặp.');
      return;
    }
    seenVertices.add(vertexKey);
  }
  let area = 0;
  for (let i = 0; i < vertices.length; i += 1) {
    const [x, y] = vertices[i];
    const [nextX, nextY] = vertices[(i + 1) % vertices.length];
    area += x * nextY - nextX * y;
  }
  if (Math.abs(area / 2) < 1e-6) {
    add(issues, 'invalid', path, 'Polygon có diện tích bằng 0.');
    return;
  }
  for (let i = 0; i < vertices.length; i += 1) {
    const next = (i + 1) % vertices.length;
    for (let j = i + 1; j < vertices.length; j += 1) {
      const otherNext = (j + 1) % vertices.length;
      const adjacent = next === j || (i === 0 && otherNext === 0);
      if (adjacent) continue;
      if (segmentsIntersect(vertices[i], vertices[next], vertices[j], vertices[otherNext])) {
        add(
          issues,
          'invalid',
          path,
          `Polygon tự cắt hoặc có cạnh chạm nhau: cạnh ${i + 1}–${next + 1} giao với cạnh ${j + 1}–${otherNext + 1}.`,
          [i, j],
        );
        return;
      }
    }
  }
}

function validatePosition(
  value: unknown,
  path: string,
  issues: MapValidationIssue[],
): void {
  if (value == null) return;
  if (!finiteInRange(value, MAP_LIMITS.coordinate)) {
    add(issues, 'invalid', path, 'Tọa độ ghế phải finite và không vượt ±100000.');
  }
}

function validateId(
  value: unknown,
  path: string,
  seen: Set<string>,
  known: ReadonlySet<string> | undefined,
  issues: MapValidationIssue[],
): void {
  if (value == null || value === '') return;
  if (!text(value)) {
    add(issues, 'invalid', path, 'ID phải là chuỗi.');
    return;
  }
  const normalized = mapIdKey(value);
  if (seen.has(normalized)) {
    add(issues, 'duplicate', path, 'ID bị trùng.');
    return;
  }
  seen.add(normalized);
  if (known && !known.has(normalized)) {
    add(issues, 'foreign-id', path, 'ID không thuộc venue/map hiện tại.');
  }
}

/** Validate the exact replace-all payload sent to MapDefinition. */
export function validateMapRequest(
  request: SaveVenueMapRequest,
  options: MapValidationOptions = {},
): MapValidationIssue[] {
  const issues: MapValidationIssue[] = [];
  if (!request || !Array.isArray(request.sections)) {
    add(issues, 'required', 'sections', 'Sơ đồ phải có mảng sections.');
    return issues;
  }
  if (request.sections.length === 0) {
    add(issues, 'required', 'sections', 'Sơ đồ phải có ít nhất một khu vực.');
  }
  if (request.sections.length > MAP_LIMITS.sections) {
    add(issues, 'limit', 'sections', `Tối đa ${MAP_LIMITS.sections} khu vực.`);
  }

  const sectionIds = new Set<string>();
  const rowIds = new Set<string>();
  const seatIds = new Set<string>();
  const sectionNames = new Set<string>();
  let totalRows = 0;
  let totalSeats = 0;

  request.sections.forEach((section, sectionIndex) => {
    const path = `sections[${sectionIndex}]`;
    const name = typeof section.name === 'string' ? section.name.trim() : '';
    if (!name) add(issues, 'required', `${path}.name`, 'Tên khu vực là bắt buộc.');
    if (name.length > 200) add(issues, 'limit', `${path}.name`, 'Tên khu vực tối đa 200 ký tự.');
    if (name && sectionNames.has(key(name))) {
      add(issues, 'duplicate', `${path}.name`, `Tên khu vực bị trùng: "${name}".`);
    }
    if (name) sectionNames.add(key(name));

    validateId(section.id, `${path}.id`, sectionIds, options.knownSectionIds, issues);
    if (section.type !== 0 && section.type !== 1) {
      add(issues, 'invalid', `${path}.type`, 'Loại khu vực phải là GA (0) hoặc Seated (1).');
    }
    if (section.color !== undefined && typeof section.color !== 'string') {
      add(issues, 'invalid', `${path}.color`, 'Màu section phải là chuỗi.');
    }
    validatePolygon(section.points, `${path}.points`, issues);

    const rows = Array.isArray(section.rows) ? section.rows : [];
    totalRows += rows.length;
    if (totalRows > MAP_LIMITS.rowsTotal) {
      add(issues, 'limit', 'sections', `Tổng tối đa ${MAP_LIMITS.rowsTotal} hàng.`);
    }
    for (const row of rows) {
      const effectiveSeats = Array.isArray(row?.seats)
        ? row.seats.length
        : Number.isInteger(row?.seatCount) ? Math.max(0, row.seatCount) : 0;
      totalSeats += effectiveSeats;
    }
    if (totalSeats > MAP_LIMITS.seatsTotal) {
      add(issues, 'limit', 'sections', `Tổng tối đa ${MAP_LIMITS.seatsTotal} ghế.`);
    }

    if (section.type === 0) {
      if (!Number.isInteger(section.gaCapacity) || section.gaCapacity == null
        || section.gaCapacity < 0 || section.gaCapacity > MAP_LIMITS.gaCapacity) {
        add(issues, 'capacity', `${path}.gaCapacity`, 'GA capacity phải là số nguyên 0..100000.');
      }
      if (rows.length > 0) {
        add(issues, 'invalid', `${path}.rows`, 'Khu vực GA không được có hàng/ghế.');
      }
      return;
    }

    if (rows.length > MAP_LIMITS.rowsPerSection) {
      add(issues, 'limit', `${path}.rows`, `Tối đa ${MAP_LIMITS.rowsPerSection} hàng mỗi khu vực.`);
    }
    const rowNames = new Set<string>();
    rows.forEach((row, rowIndex) => {
      const rowPath = `${path}.rows[${rowIndex}]`;
      const label = typeof row.rowLabel === 'string' ? row.rowLabel.trim() : '';
      if (!label) add(issues, 'required', `${rowPath}.rowLabel`, 'Nhãn hàng là bắt buộc.');
      if (label.length > 50) add(issues, 'limit', `${rowPath}.rowLabel`, 'Nhãn hàng tối đa 50 ký tự.');
      if (label && rowNames.has(key(label))) {
        add(issues, 'duplicate', `${rowPath}.rowLabel`, `Nhãn hàng bị trùng: "${label}".`);
      }
      if (label) rowNames.add(key(label));
      validateId(row.id, `${rowPath}.id`, rowIds, options.knownRowIds, issues);
      if (!Number.isInteger(row.seatCount) || row.seatCount < 0 || row.seatCount > MAP_LIMITS.seatsPerRow) {
        add(issues, 'limit', `${rowPath}.seatCount`, 'Số ghế phải là số nguyên 0..200.');
      }

      if (row.seatIds !== undefined) {
        const path = `${rowPath}.seatIds`;
        if (!Array.isArray(row.seatIds) || row.seats != null) {
          add(issues, 'invalid', path, 'seatIds phải là mảng và chỉ dùng cho hàng ghế tự sinh.');
        } else if (row.seatIds.length > row.seatCount || row.seatIds.length > MAP_LIMITS.seatsPerRow) {
          add(issues, 'limit', path, 'Số ID ghế vượt quá số ghế trong hàng.');
        } else {
          row.seatIds.forEach((id, index) => {
            const idPath = `${path}[${index}]`;
            if (!text(id) || !id.trim()) {
              add(issues, 'invalid', idPath, 'ID ghế phải là chuỗi không rỗng.');
            } else {
              validateId(id, idPath, seatIds, options.knownSeatIds, issues);
            }
          });
        }
      }
      if (row.seats == null) return;
      if (!Array.isArray(row.seats)) {
        add(issues, 'invalid', `${rowPath}.seats`, 'Danh sách ghế phải là mảng.');
        return;
      }
      if (row.seats.length > MAP_LIMITS.seatsPerRow) {
        add(issues, 'limit', `${rowPath}.seats`, `Tối đa ${MAP_LIMITS.seatsPerRow} ghế mỗi hàng.`);
      }
      const seatNumbers = new Set<string>();
      let activeCount = 0;
      row.seats.forEach((seat, seatIndex) => {
        const seatPath = `${rowPath}.seats[${seatIndex}]`;
        const number = typeof seat.seatNumber === 'string' ? seat.seatNumber.trim() : '';
        if (!number || number.length > 50) {
          add(issues, 'invalid', `${seatPath}.seatNumber`, 'Số ghế phải có 1..50 ký tự.');
        }
        if (number && seatNumbers.has(key(number))) {
          add(issues, 'duplicate', `${seatPath}.seatNumber`, `Số ghế bị trùng: "${number}".`);
        }
        if (number) seatNumbers.add(key(number));
        if (seat.isActive !== undefined && typeof seat.isActive !== 'boolean') {
          add(issues, 'invalid', `${seatPath}.isActive`, 'isActive phải là boolean.');
        } else if (seat.isActive !== false) {
          activeCount += 1;
        }
        validateId((seat as SeatWithId).id, `${seatPath}.id`, seatIds, options.knownSeatIds, issues);
        if ((seat.positionX == null) !== (seat.positionY == null)) {
          add(issues, 'invalid', seatPath, 'Ghế phải có cả positionX và positionY, hoặc để trống cả hai.');
        }
        validatePosition(seat.positionX, `${seatPath}.positionX`, issues);
        validatePosition(seat.positionY, `${seatPath}.positionY`, issues);
      });
      if (row.seatCount !== activeCount) {
        add(issues, 'capacity', `${rowPath}.seatCount`, 'seatCount phải bằng số ghế active trong layout chi tiết.');
      }
    });
  });

  return issues;
}

interface SeatWithId {
  id?: string;
}

function knownSet(values: ReadonlySet<string> | undefined): ReadonlySet<string> | undefined {
  if (!values) return undefined;
  return new Set([...values].map(mapIdKey));
}

/** Validate editor state and protect stable ids before converting it to a
 * request. This is intentionally separate from the API call so a failed
 * import/relink never destroys the user's draft. */
export function validateEditorZones(
  zones: EditorZone[],
  options: MapValidationOptions = {},
): MapValidationIssue[] {
  const issues: MapValidationIssue[] = [];
  const clientIds = new Set<string>();
  const knownSectionIds = knownSet(options.knownSectionIds);
  const knownRowIds = knownSet(options.knownRowIds);
  const knownSeatIds = knownSet(options.knownSeatIds);
  const sectionIds = new Set<string>();
  const rowIds = new Set<string>();
  const seatIds = new Set<string>();
  const names = new Set<string>();
  const stableNames = new Map(
    [...(options.stableSectionNames ?? [])].map(([name, id]) => [key(name), id]),
  );
  zones.forEach((zone, index) => {
    if (clientIds.has(zone.clientId)) {
      add(issues, 'duplicate', `zones[${index}].clientId`, 'Client ID khu vực bị trùng.');
    }
    clientIds.add(zone.clientId);
    if (zone.id) {
      const id = mapIdKey(zone.id);
      if (sectionIds.has(id)) add(issues, 'duplicate', `zones[${index}].id`, 'ID khu vực bị trùng.');
      sectionIds.add(id);
      if (knownSectionIds && !knownSectionIds.has(id)) {
        add(issues, 'foreign-id', `zones[${index}].id`, 'ID khu vực không thuộc venue/map hiện tại.');
      }
    }
    const nameKey = key(zone.name);
    if (names.has(nameKey)) add(issues, 'duplicate', `zones[${index}].name`, 'Tên khu vực bị trùng.');
    names.add(nameKey);
    if (!nameKey || zone.name.length > 200) {
      add(issues, 'required', `zones[${index}].name`, 'Tên khu vực phải có 1..200 ký tự.');
    }
    if (typeof zone.color !== 'string') {
      add(issues, 'invalid', `zones[${index}].color`, 'Màu khu vực phải là chuỗi.');
    }
    validatePolygon(zone.points, `zones[${index}].points`, issues);
    if (zone.type === 0) {
      if (!Number.isInteger(zone.gaCapacity) || zone.gaCapacity < 0 || zone.gaCapacity > MAP_LIMITS.gaCapacity) {
        add(issues, 'capacity', `zones[${index}].gaCapacity`, 'GA capacity phải là số nguyên 0..100000.');
      }
      if (zone.rows.length > 0) {
        add(issues, 'invalid', `zones[${index}].rows`, 'Khu vực GA không được có hàng/ghế.');
      }
    } else if (zone.type === 1) {
      if (zone.rows.length > MAP_LIMITS.rowsPerSection) {
        add(issues, 'limit', `zones[${index}].rows`, `Tối đa ${MAP_LIMITS.rowsPerSection} hàng mỗi khu vực.`);
      }
      const rowNames = new Set<string>();
      zone.rows.forEach((row, rowIndex) => {
        const rowPath = `zones[${index}].rows[${rowIndex}]`;
        const rowName = key(row.label);
        if (!rowName || row.label.length > 50) add(issues, 'required', `${rowPath}.label`, 'Nhãn hàng phải có 1..50 ký tự.');
        if (rowNames.has(rowName)) add(issues, 'duplicate', `${rowPath}.label`, 'Nhãn hàng bị trùng.');
        rowNames.add(rowName);
        if (!Number.isInteger(row.seatCount) || row.seatCount < 0 || row.seatCount > MAP_LIMITS.seatsPerRow) {
          add(issues, 'limit', `${rowPath}.seatCount`, 'Số ghế phải là số nguyên 0..200.');
        }
        if (row.seats) {
          if (row.seats.length > MAP_LIMITS.seatsPerRow) add(issues, 'limit', `${rowPath}.seats`, `Tối đa ${MAP_LIMITS.seatsPerRow} ghế mỗi hàng.`);
          row.seats.forEach((seat, seatIndex) => {
            if (typeof seat.active !== 'boolean') add(issues, 'invalid', `${rowPath}.seats[${seatIndex}].active`, 'active phải là boolean.');
          });
          const active = row.seats.filter((seat) => typeof seat.active === 'boolean' && seat.active).length;
          if (active !== row.seatCount) add(issues, 'capacity', `${rowPath}.seatCount`, 'seatCount phải bằng số ghế active trong layout chi tiết.');
          row.seats.forEach((seat, seatIndex) => {
            if (!seat.n.trim() || seat.n.length > 50) add(issues, 'invalid', `${rowPath}.seats[${seatIndex}].n`, 'Số ghế phải có 1..50 ký tự.');
          });
        }
      });
    } else {
      add(issues, 'invalid', `zones[${index}].type`, 'Loại khu vực phải là GA (0) hoặc Seated (1).');
    }
    zone.rows.forEach((row, rowIndex) => {
      if (row.id) {
        const id = mapIdKey(row.id);
        if (rowIds.has(id)) add(issues, 'duplicate', `zones[${index}].rows[${rowIndex}].id`, 'ID hàng bị trùng.');
        rowIds.add(id);
        if (knownRowIds && !knownRowIds.has(id)) {
          add(issues, 'foreign-id', `zones[${index}].rows[${rowIndex}].id`, 'ID hàng không thuộc venue/map hiện tại.');
        }
      }
      const seatNumbers = new Set<string>();
      (row.seats ?? []).forEach((seat, seatIndex) => {
        if (seat.id) {
          const id = mapIdKey(seat.id);
          if (seatIds.has(id)) add(issues, 'duplicate', `zones[${index}].rows[${rowIndex}].seats[${seatIndex}].id`, 'ID ghế bị trùng.');
          seatIds.add(id);
          if (knownSeatIds && !knownSeatIds.has(id)) {
            add(issues, 'foreign-id', `zones[${index}].rows[${rowIndex}].seats[${seatIndex}].id`, 'ID ghế không thuộc venue/map hiện tại.');
          }
        }
        const seatKey = key(seat.n);
        if (seatNumbers.has(seatKey)) {
          add(issues, 'duplicate', `zones[${index}].rows[${rowIndex}].seats[${seatIndex}].n`, 'Số ghế bị trùng trong hàng.');
        }
        seatNumbers.add(seatKey);
        if (seat.active !== true && seat.active !== false) {
          add(issues, 'invalid', `zones[${index}].rows[${rowIndex}].seats[${seatIndex}].active`, 'Trạng thái ghế phải là boolean.');
        }
        if (seat.positioned !== false && (!Number.isFinite(seat.x) || !Number.isFinite(seat.y))) {
          add(issues, 'invalid', `zones[${index}].rows[${rowIndex}].seats[${seatIndex}]`, 'Tọa độ ghế phải finite.');
        }
      });
    });
  });
  // A new section may reuse a name once the old ID is accounted for anywhere in the layout.
  if (stableNames.size) {
    zones.forEach((zone, index) => {
      if (zone.id) return;
      const previousId = stableNames.get(key(zone.name));
      if (previousId && !sectionIds.has(mapIdKey(previousId))) {
        add(issues, 'stable-id', `zones[${index}].id`, 'Khu vực đã tồn tại phải giữ ID cũ khi cập nhật.');
      }
    });
  }
  return issues.concat(validateMapRequest(
    { sections: zones.map(editorZoneToRequest) },
    { knownSectionIds, knownRowIds, knownSeatIds },
  ));
}

export function validationMessage(issues: MapValidationIssue[]): string {
  return issues.map((issue) => issue.message).join(' ');
}
