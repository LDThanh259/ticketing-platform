import { describe, expect, it } from 'vitest';
import { editorZoneRowsSignature, editorZoneSignature, mergeZoneThreeWay, venueSnapshotsMatch } from './mapRecovery';
import type { EditorZone } from './mapModel';
import type { VenueMapDto } from '../shared/mapApi';

const baseZone = (overrides: Partial<EditorZone> = {}): EditorZone => ({
  id: 'sec-1',
  clientId: 'c1',
  name: 'vip',
  type: 0,
  points: [0, 0, 10, 0, 10, 10, 0, 10],
  color: '#3b82f6',
  gaCapacity: 20,
  rows: [],
  ...overrides,
});

describe('mapRecovery three-way merge and signatures', () => {
  it('preserves casing changes on section name when server updates a different field', () => {
    const base = baseZone({ name: 'vip', gaCapacity: 20 });
    const local = baseZone({ name: 'VIP', gaCapacity: 20 });
    const server = baseZone({ name: 'vip', gaCapacity: 50 });

    const result = mergeZoneThreeWay(base, local, server);
    expect(result.hasConflict).toBe(false);
    expect(result.merged.name).toBe('VIP');
    expect(result.merged.gaCapacity).toBe(50);
  });

  it('detects conflict when both local and server change section name to different casing/values', () => {
    const base = baseZone({ name: 'vip' });
    const local = baseZone({ name: 'VIP' });
    const server = baseZone({ name: 'Vip Gold' });

    const result = mergeZoneThreeWay(base, local, server);
    expect(result.hasConflict).toBe(true);
  });

  it('preserves row label casing change during merge', () => {
    const base = baseZone({
      type: 1,
      rows: [{
        id: 'row-1',
        label: 'a',
        seatCount: 1,
        seats: [{ id: 's1', n: '1', x: 5, y: 5, active: true }],
      }],
    });
    const local = baseZone({
      type: 1,
      rows: [{
        id: 'row-1',
        label: 'A',
        seatCount: 1,
        seats: [{ id: 's1', n: '1', x: 5, y: 5, active: true }],
      }],
    });
    const server = baseZone({
      type: 1,
      color: '#10b981',
      rows: [{
        id: 'row-1',
        label: 'a',
        seatCount: 1,
        seats: [{ id: 's1', n: '1', x: 5, y: 5, active: true }],
      }],
    });

    const result = mergeZoneThreeWay(base, local, server);
    expect(result.hasConflict).toBe(false);
    expect(result.merged.color).toBe('#10b981');
    expect(result.merged.rows[0].label).toBe('A');
  });

  it('editorZoneSignature distinguishes case differences', () => {
    const zoneLower = baseZone({ name: 'standard' });
    const zoneUpper = baseZone({ name: 'STANDARD' });
    expect(editorZoneSignature(zoneLower)).not.toBe(editorZoneSignature(zoneUpper));

    const rowLower = baseZone({
      type: 1,
      rows: [{ id: 'r1', label: 'balcony', seatCount: 0 }],
    });
    const rowUpper = baseZone({
      type: 1,
      rows: [{ id: 'r1', label: 'BALCONY', seatCount: 0 }],
    });
    expect(editorZoneRowsSignature(rowLower)).not.toBe(editorZoneRowsSignature(rowUpper));
  });

  it('venueSnapshotsMatch returns false when seat IDs differ', () => {
    const makeMap = (seatId: string): VenueMapDto => ({
      venueId: 'v1',
      version: 1,
      sections: [{
        id: 'sec-1',
        name: 'Zone A',
        type: 1,
        points: [0, 0, 10, 0, 10, 10, 0, 10],
        seatCount: 1,
        rows: [{
          id: 'row-1',
          rowLabel: 'A',
          displayOrder: 0,
          seatCount: 1,
          seats: [{ id: seatId, seatNumber: '1', positionX: 0, positionY: 0, isActive: true }],
        }],
      }],
    });

    expect(venueSnapshotsMatch(makeMap('seat-1'), makeMap('seat-1'))).toBe(true);
    expect(venueSnapshotsMatch(makeMap('seat-1'), makeMap('seat-2'))).toBe(false);
  });
});
