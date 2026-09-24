import { describe, expect, it } from 'vitest';
import { editorZoneToRequest, generateSeatPositions, sectionToEditorZone } from './mapModel';
import type { MapSectionDto } from '../shared/mapApi';

describe('generated seat layout', () => {
  it('keeps a generated grid canonical through load, preview, and save', () => {
    const section: MapSectionDto = {
      id: 'section-1', name: 'A', type: 1, points: [0, 0, 100, 0, 100, 100, 0, 100],
      seatCount: 2, rows: [{
        id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 2, isGenerated: true,
        seats: [
          { id: 'seat-1', seatNumber: '1', positionX: null, positionY: null, isActive: true },
          { id: 'seat-2', seatNumber: '2', positionX: null, positionY: null, isActive: true },
        ],
      }],
    };

    const zone = sectionToEditorZone(section);
    expect(zone.rows[0]?.seats).toBeUndefined();
    expect(editorZoneToRequest(zone).rows?.[0]?.seats).toBeUndefined();

    const positions = generateSeatPositions(section.points ?? [], [{ label: 'A', seatCount: 2 }]);
    expect(positions[0]?.seats).toHaveLength(2);
    expect(positions[0]?.seats.every((seat) => Number.isFinite(seat.x) && Number.isFinite(seat.y))).toBe(true);
  });
});
