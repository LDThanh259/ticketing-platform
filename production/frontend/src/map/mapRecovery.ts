import type { SaveVenueMapRequest, SeatRequestDto, VenueMapDto } from '../shared/mapApi';
import { editorZoneToRequest, sectionToEditorZone, type EditorZone } from './mapModel';

function cleanText(value: string): string {
  return value.trim();
}

function seatSignature(seat: SeatRequestDto) {
  return {
    number: (seat.seatNumber ?? '').trim(),
    active: seat.isActive !== false,
    x: seat.positionX ?? null,
    y: seat.positionY ?? null,
  };
}

export function editorZoneRowsSignature(zone: EditorZone): string {
  const req = editorZoneToRequest(zone);
  return JSON.stringify(
    (req.rows ?? []).map((row, rowIdx) => ({
      id: row.id?.toLowerCase() ?? null,
      label: cleanText(row.rowLabel),
      displayOrder: row.displayOrder,
      seatCount: row.seats?.filter((seat) => seat.isActive !== false).length ?? row.seatCount,
      seatIds: row.seats == null
        ? (row.seatIds ?? []).map((id) => id.toLowerCase())
        : null,
      seats: row.seats == null
        ? null
        : row.seats.map((seat, seatIdx) => ({
          id: zone.rows[rowIdx]?.seats?.[seatIdx]?.id?.toLowerCase() ?? null,
          ...seatSignature(seat),
        })),
    })),
  );
}

export function editorZoneSignature(zone: EditorZone): string {
  const req = editorZoneToRequest(zone);
  return JSON.stringify({
    id: req.id?.toLowerCase() ?? null,
    name: cleanText(req.name),
    type: req.type,
    points: req.points ?? [],
    color: req.color?.toLowerCase() ?? null,
    gaCapacity: req.type === 0 ? (req.gaCapacity ?? 0) : null,
    rows: JSON.parse(editorZoneRowsSignature(zone)),
  });
}

export function mergeZoneThreeWay(
  baseZone: EditorZone,
  localZone: EditorZone,
  serverZone: EditorZone,
): { merged: EditorZone; hasConflict: boolean } {
  const normalizeColor = (c: string) => c.trim().toLowerCase();
  const pointsSig = (pts: number[]) => JSON.stringify(pts);

  let hasConflict = false;

  const localNameTrimmed = cleanText(localZone.name);
  const baseNameTrimmed = cleanText(baseZone.name);
  const serverNameTrimmed = cleanText(serverZone.name);

  const localNameChanged = localNameTrimmed !== baseNameTrimmed;
  const serverNameChanged = serverNameTrimmed !== baseNameTrimmed;
  if (localNameChanged && serverNameChanged && localNameTrimmed !== serverNameTrimmed) {
    hasConflict = true;
  }

  const localTypeChanged = localZone.type !== baseZone.type;
  const serverTypeChanged = serverZone.type !== baseZone.type;
  if (localTypeChanged && serverTypeChanged && localZone.type !== serverZone.type) {
    hasConflict = true;
  }

  const localPointsChanged = pointsSig(localZone.points) !== pointsSig(baseZone.points);
  const serverPointsChanged = pointsSig(serverZone.points) !== pointsSig(baseZone.points);
  if (localPointsChanged && serverPointsChanged && pointsSig(localZone.points) !== pointsSig(serverZone.points)) {
    hasConflict = true;
  }

  const localColorChanged = normalizeColor(localZone.color) !== normalizeColor(baseZone.color);
  const serverColorChanged = normalizeColor(serverZone.color) !== normalizeColor(baseZone.color);
  if (localColorChanged && serverColorChanged && normalizeColor(localZone.color) !== normalizeColor(serverZone.color)) {
    hasConflict = true;
  }

  const localGaChanged = localZone.gaCapacity !== baseZone.gaCapacity;
  const serverGaChanged = serverZone.gaCapacity !== baseZone.gaCapacity;
  if (localGaChanged && serverGaChanged && localZone.gaCapacity !== serverZone.gaCapacity) {
    hasConflict = true;
  }

  const baseRowsSig = editorZoneRowsSignature(baseZone);
  const localRowsSig = editorZoneRowsSignature(localZone);
  const serverRowsSig = editorZoneRowsSignature(serverZone);
  const localRowsChanged = localRowsSig !== baseRowsSig;
  const serverRowsChanged = serverRowsSig !== baseRowsSig;
  if (localRowsChanged && serverRowsChanged && localRowsSig !== serverRowsSig) {
    hasConflict = true;
  }

  const merged: EditorZone = {
    id: serverZone.id ?? localZone.id ?? baseZone.id,
    clientId: localZone.clientId,
    name: localNameChanged ? localZone.name : serverZone.name,
    type: localTypeChanged ? localZone.type : serverZone.type,
    points: localPointsChanged ? [...localZone.points] : [...serverZone.points],
    color: localColorChanged ? localZone.color : serverZone.color,
    gaCapacity: localGaChanged ? localZone.gaCapacity : serverZone.gaCapacity,
    rows: localRowsChanged ? localZone.rows : serverZone.rows,
  };

  return { merged, hasConflict };
}

export function venueSnapshotsMatch(
  left: VenueMapDto | null | undefined,
  right: VenueMapDto | null | undefined,
): boolean {
  if (!left || !right) return false;
  if (left.venueId.toLowerCase() !== right.venueId.toLowerCase()) return false;
  if ((left.mapImageUrl ?? null) !== (right.mapImageUrl ?? null)) return false;
  if ((left.mapImageRotation ?? 0) !== (right.mapImageRotation ?? 0)) return false;
  if (left.sections.length !== right.sections.length) return false;

  const leftZones = left.sections.map(sectionToEditorZone).map(editorZoneSignature).sort();
  const rightZones = right.sections.map(sectionToEditorZone).map(editorZoneSignature).sort();
  return JSON.stringify(leftZones) === JSON.stringify(rightZones);
}

/** Canonical content signature used only to reconcile a lost PUT response. */
export function mapContentMatches(
  venueId: string,
  map: VenueMapDto | null | undefined,
  request: SaveVenueMapRequest,
  submittedZones: EditorZone[],
): boolean {
  if (!map || map.venueId.toLowerCase() !== venueId.toLowerCase()) return false;
  if (request.sections.length !== submittedZones.length) return false;
  if ((map.mapImageUrl ?? null) !== (request.mapImageUrl ?? null)) return false;
  if ((map.mapImageRotation ?? 0) !== (request.mapImageRotation ?? 0)) return false;

  const expected = request.sections
    .map((section) => ({
      name: cleanText(section.name),
      type: section.type,
      gaCapacity: section.gaCapacity ?? 0,
      rows: (section.rows ?? []).map((row) => ({
        label: cleanText(row.rowLabel),
        count: row.seats?.filter((seat) => seat.isActive !== false).length ?? row.seatCount,
        // A generated row deliberately sends no seat list. The server may
        // materialize those seats; compare only the declared count in that case.
        seats: row.seats == null
          ? null
          : row.seats.map(seatSignature).sort((a, b) => a.number.localeCompare(b.number)),
      })).sort((a, b) => a.label.localeCompare(b.label)),
    }))
    .sort((a, b) => a.name.localeCompare(b.name));

  const actual = map.sections
    .map((section) => ({
      name: cleanText(section.name),
      type: section.type,
      gaCapacity: section.gaCapacity ?? 0,
      rows: section.rows.map((row) => {
        const expectedRow = expected
          .find((candidate) => candidate.name === cleanText(section.name))
          ?.rows.find((candidate) => candidate.label === cleanText(row.rowLabel));
        return {
          label: cleanText(row.rowLabel),
          count: row.seatCount,
          seats: expectedRow?.seats == null
            ? null
            : (row.seats ?? []).map((seat) => ({
              number: seat.seatNumber.trim(),
              active: seat.isActive,
              x: seat.positionX ?? null,
              y: seat.positionY ?? null,
            })).sort((a, b) => a.number.localeCompare(b.number)),
        };
      }).sort((a, b) => a.label.localeCompare(b.label)),
    }))
    .sort((a, b) => a.name.localeCompare(b.name));
  return JSON.stringify(expected) === JSON.stringify(actual);
}
