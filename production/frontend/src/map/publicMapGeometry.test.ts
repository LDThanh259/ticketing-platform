import { describe, expect, it } from 'vitest';
import { hasSectionPolygon, publicMapBounds } from './publicMapGeometry';
import type { MapSectionDto } from '../shared/mapApi';

describe('public map bounds', () => {
  const section: MapSectionDto = { id: 's', name: 'Seats', type: 1, seatCount: 2, rows: [{
    id: 'r', rowLabel: 'A', displayOrder: 0, seatCount: 2, seats: [
      { id: 'a', seatNumber: '1', positionX: -100, positionY: -200, isActive: true },
      { id: 'b', seatNumber: '2', positionX: 2948, positionY: 14240, isActive: false },
    ],
  }] };
  it('includes negative coordinates and disabled seats, without assuming a fixed canvas', () => {
    expect(publicMapBounds([section])).toEqual({ x: -124, y: -224, width: 3096, height: 14488 });
  });
  it('includes background dimensions and valid polygons while ignoring unpositioned seats', () => {
    const value = { ...section, points: [0, 0, 3000, 0, 3000, 20000, 0, 20000] };
    expect(hasSectionPolygon(value)).toBe(true);
    expect(publicMapBounds([value], { width: 4000, height: 1000 })).toEqual({ x: -124, y: -224, width: 4148, height: 20248 });
    expect(publicMapBounds([{ ...section, rows: [] }])).toEqual({ x: 0, y: 0, width: 1200, height: 588 });
  });
});
