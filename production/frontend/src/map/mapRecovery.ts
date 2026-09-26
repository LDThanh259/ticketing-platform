import type { SaveVenueMapRequest, SeatRequestDto, VenueMapDto } from '../shared/mapApi';
import type { EditorZone } from './mapModel';

function normalizeText(value: string): string {
  return value.trim().toLocaleLowerCase('vi-VN');
}

function seatSignature(seat: SeatRequestDto) {
  return {
    number: seat.seatNumber.trim(),
    active: seat.isActive !== false,
    x: seat.positionX ?? null,
    y: seat.positionY ?? null,
  };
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
      name: normalizeText(section.name),
      type: section.type,
      gaCapacity: section.gaCapacity ?? 0,
      rows: (section.rows ?? []).map((row) => ({
        label: normalizeText(row.rowLabel),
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
      name: normalizeText(section.name),
      type: section.type,
      gaCapacity: section.gaCapacity ?? 0,
      rows: section.rows.map((row) => {
        const expectedRow = expected
          .find((candidate) => candidate.name === normalizeText(section.name))
          ?.rows.find((candidate) => candidate.label === normalizeText(row.rowLabel));
        return {
          label: normalizeText(row.rowLabel),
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
