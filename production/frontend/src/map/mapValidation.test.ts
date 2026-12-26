import { describe, expect, it, vi } from 'vitest';
import { MAP_LIMITS, validateEditorZones, validateMapRequest } from './mapValidation';
import type { SaveVenueMapRequest } from '../shared/mapApi';
import {
  editorZonesToVenueMap,
  rotatePointsOnce,
  rotateSeatsOnce,
  type EditorSeat,
  type EditorZone,
} from './mapModel';

const seatedZone: EditorZone = {
  id: 'section-1',
  clientId: 'client-1',
  name: 'A',
  type: 1,
  points: [0, 0, 100, 0, 100, 50, 0, 50],
  color: '#22c55e',
  gaCapacity: 0,
  rows: [{
    id: 'row-1',
    label: 'A1',
    seatCount: 1,
    seats: [{ id: 'seat-1', n: '1', x: 10, y: 20, active: true, positioned: true }],
  }],
};

describe('map validation', () => {
  it('normalizes known IDs once for the whole layout and rejects unknown seats', () => {
    const seats = Array.from({ length: 100 }, (_, i) => ({
      id: 'seat-' + i, n: String(i + 1), x: i, y: 20, active: true, positioned: true,
    }));
    const knownSeatIds = new Set(seats.slice(0, -1).map((seat) => seat.id.toUpperCase()));
    const iterations = vi.spyOn(knownSeatIds, Symbol.iterator);
    const issues = validateEditorZones([{
      ...seatedZone, rows: [{ ...seatedZone.rows[0]!, seatCount: seats.length, seats }],
    }], { knownSeatIds });
    expect(iterations).toHaveBeenCalledTimes(1);
    expect(issues.length).toBeGreaterThan(0);
    expect(issues.every((issue) => issue.code === 'foreign-id' && issue.path.endsWith('seats[99].id'))).toBe(true);
  });

  it('rejects duplicate section names and invalid polygons', () => {
    const issues = validateMapRequest({
      mapImageUrl: undefined,
      mapImageRotation: 0,
      sections: [
        { name: 'A', type: 0, points: [0, 0, 10, 10, 10, 0, 0, 10], gaCapacity: 1, rows: [] },
        { name: 'a', type: 0, points: [0, 0, 10, 0, 10, 10, 0, 10], gaCapacity: 1, rows: [] },
      ],
    });
    expect(issues.some((issue) => issue.code === 'duplicate')).toBe(true);
    expect(issues.some((issue) => issue.path.endsWith('points'))).toBe(true);
  });

  it('rejects oversized polygons before the quadratic intersection check', () => {
    const points = new Array((MAP_LIMITS.polygonVertices + 1) * 2).fill(0);
    const issues = validateMapRequest({
      mapImageUrl: undefined,
      mapImageRotation: 0,
      sections: [{ name: 'A', type: 0, points, gaCapacity: 1 }],
    });
    expect(issues.some((issue) => issue.code === 'limit' && issue.path.endsWith('points'))).toBe(true);
  });

  it('rejects aggregate row and seat limits', () => {
    const rowSectionCount = Math.floor(MAP_LIMITS.rowsTotal / MAP_LIMITS.rowsPerSection) + 1;
    const rowSections = Array.from({ length: rowSectionCount }, (_, sectionIndex) => ({
      name: `Zone ${sectionIndex}`,
      type: 1,
      rows: Array.from({
        length: sectionIndex === rowSectionCount - 1
          ? MAP_LIMITS.rowsTotal % MAP_LIMITS.rowsPerSection + 1
          : MAP_LIMITS.rowsPerSection,
      }, (_, rowIndex) => ({
        rowLabel: `R${sectionIndex}-${rowIndex}`,
        displayOrder: rowIndex,
        seatCount: 0,
      })),
    }));
    const rowIssues = validateMapRequest({
      mapImageUrl: undefined,
      mapImageRotation: 0,
      sections: rowSections,
    } as unknown as SaveVenueMapRequest);
    expect(rowIssues.some((issue) => issue.message.includes(`${MAP_LIMITS.rowsTotal} hàng`))).toBe(true);

    const seatRowCount = Math.ceil((MAP_LIMITS.seatsTotal + 1) / MAP_LIMITS.seatsPerRow);
    const lastSeatCount = (MAP_LIMITS.seatsTotal + 1) % MAP_LIMITS.seatsPerRow || MAP_LIMITS.seatsPerRow;
    const seatRows = Array.from({ length: seatRowCount }, (_, rowIndex) => ({
      rowLabel: `R${rowIndex}`,
      displayOrder: rowIndex,
      seatCount: rowIndex === seatRowCount - 1 ? lastSeatCount : MAP_LIMITS.seatsPerRow,
    }));
    const seatSections = Array.from({ length: Math.ceil(seatRowCount / MAP_LIMITS.rowsPerSection) }, (_, sectionIndex) => ({
      name: `Seat zone ${sectionIndex}`,
      type: 1,
      rows: seatRows.slice(sectionIndex * MAP_LIMITS.rowsPerSection, (sectionIndex + 1) * MAP_LIMITS.rowsPerSection),
    }));
    const seatIssues = validateMapRequest({
      mapImageUrl: undefined,
      mapImageRotation: 0,
      sections: seatSections,
    } as unknown as SaveVenueMapRequest);
    expect(seatIssues.some((issue) => issue.message.includes(`${MAP_LIMITS.seatsTotal} ghế`))).toBe(true);
  });
  it('allows reusing the old section name when its ID remains on a renamed section in either order', () => {
    const renamed = { ...seatedZone, name: 'B' };
    const added: EditorZone = {
      ...seatedZone, id: undefined, clientId: 'client-2', type: 0, gaCapacity: 10, rows: [],
    };
    const stableSectionNames = new Map([['a', 'SECTION-1']]);
    expect(validateEditorZones([renamed, added], { stableSectionNames })).toEqual([]);
    expect(validateEditorZones([added, renamed], { stableSectionNames })).toEqual([]);
  });

  it('checks seat identity, positions, and stable section ids', () => {
    const requestIssues = validateMapRequest({
      mapImageUrl: undefined,
      mapImageRotation: 0,
      sections: [{
        name: 'A',
        type: 1,
        points: seatedZone.points,
        rows: [{
          rowLabel: 'A1',
          displayOrder: 0,
          seatCount: 2,
          seats: [
            { id: 'seat-1', seatNumber: '1', positionX: 1, positionY: 100001, isActive: true },
            { id: 'seat-1', seatNumber: '1', positionX: 2, positionY: 2, isActive: true },
          ],
        }],
      }],
    } as unknown as SaveVenueMapRequest);
    expect(requestIssues.some((issue) => issue.code === 'duplicate')).toBe(true);
    expect(requestIssues.some((issue) => issue.code === 'invalid')).toBe(true);

    const stableIssues = validateEditorZones(
      [{ ...seatedZone, id: undefined }],
      { stableSectionNames: new Map([['a', 'section-1']]) },
    );
    expect(stableIssues.some((issue) => issue.code === 'stable-id')).toBe(true);
  });
});

describe('map coordinate and DTO parity', () => {
  it('returns exact coordinates and seat details after four rotations', () => {
    const points = [10, 20, 90, 40];
    const seats = [{ id: 'seat-1', n: '1', x: 10, y: 20, active: false, positioned: true }];
    let currentPoints = points;
    let currentSeats: EditorSeat[] = seats;
    let width = 160;
    let height = 90;
    for (let i = 0; i < 4; i += 1) {
      currentPoints = rotatePointsOnce(currentPoints, height);
      currentSeats = rotateSeatsOnce(currentSeats, height);
      [width, height] = [height, width];
    }
    expect(currentPoints).toEqual(points);
    expect(currentSeats).toEqual(seats);
  });

  it('keeps detailed seats, disabled state, ids, and nullable positions in preview DTO', () => {
    const zone: EditorZone = {
      ...seatedZone,
      rows: [{
        ...seatedZone.rows[0],
        seats: [
          { id: 'seat-1', n: '1', x: 0, y: 0, active: false, positioned: false },
          { id: 'seat-2', n: '2', x: 12.5, y: 8.25, active: true, positioned: true },
        ],
      }],
    };
    const map = editorZonesToVenueMap('venue-1', undefined, 90, [zone]);
    const previewRow = map.sections[0]?.rows[0];
    const previewSeats = previewRow?.seats ?? [];
    expect(previewSeats).toHaveLength(2);
    expect(previewSeats[0]).toMatchObject({
      id: 'seat-1', seatNumber: '1', positionX: null, positionY: null, isActive: false,
    });
    expect(previewSeats[1]).toMatchObject({
      id: 'seat-2', positionX: 12.5, positionY: 8.25, isActive: true,
    });
    expect(map.mapImageRotation).toBe(90);
  });
});
