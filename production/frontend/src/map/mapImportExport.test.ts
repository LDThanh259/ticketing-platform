import { describe, expect, it } from 'vitest';
import { buildExportPayload, type EditorZone } from './mapModel';
import { MAP_LIMITS, MapImportError, parseMapImport } from './mapImportExport';

const zone: EditorZone = {
  id: 'section-1',
  clientId: 'client-1',
  name: 'Premium',
  type: 1,
  points: [0, 0, 100, 0, 100, 80, 0, 80],
  color: '#f97316',
  gaCapacity: 0,
  rows: [{
    id: 'row-1',
    label: 'A',
    seatCount: 2,
    seats: [
      { id: 'seat-1', n: '1', x: 10, y: 20, active: true, positioned: true },
      { id: 'seat-2', n: '2', x: 0, y: 0, active: false, positioned: false },
    ],
  }],
};

describe('map import/export', () => {
  it('round-trips detailed seats, disabled state, positions, and rotation', () => {
    const exported = buildExportPayload(undefined, 90, [zone], 'venue-1', '2026-01-01T00:00:00.000Z');
    const parsed = parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1',
      knownSectionIds: new Set(['section-1']),
      knownRowIds: new Set(['row-1']),
      knownSeatIds: new Set(['seat-1', 'seat-2']),
      currentZones: [zone],
    });

    expect(parsed.mapImageRotation).toBe(90);
    expect(parsed.zones[0].id).toBe('section-1');
    expect(parsed.zones[0].rows[0].id).toBe('row-1');
    expect(parsed.zones[0].rows[0].seats).toEqual(zone.rows[0].seats);
  });

  it('rejects malformed nested map data', () => {
    const file = { ...buildExportPayload(undefined, 0, [zone], 'venue-1'), sections: [null] };
    expect(() => parseMapImport(JSON.stringify(file), { venueId: 'venue-1' })).toThrow('Section 1');
  });

  it('rejects unknown schema, foreign venue, and oversized files', () => {
    const base = buildExportPayload(undefined, 0, [zone], 'venue-1');
    expect(() => parseMapImport(JSON.stringify({ ...base, schemaVersion: 99 }))).toThrow(MapImportError);
    expect(() => parseMapImport(JSON.stringify({ ...base, venueId: 'venue-2' }), { venueId: 'venue-1' })).toThrow(/venue khác/);
    expect(() => parseMapImport(JSON.stringify({ ...base, mapImageRotation: 45 }))).toThrow(/mapImageRotation/);
    expect(() => parseMapImport('x'.repeat(MAP_LIMITS.importBytes + 1))).toThrow(/File quá lớn/);
  });

  it('fails closed on missing envelope fields and malformed primitive values', () => {
    const base = buildExportPayload(undefined, 0, [zone], 'venue-1');
    expect(() => parseMapImport(JSON.stringify({ ...base, format: undefined }))).toThrow(/thiếu format/);
    expect(() => parseMapImport(JSON.stringify({ ...base, exportedAt: undefined }))).toThrow(/exportedAt/);
    expect(() => parseMapImport(JSON.stringify({ ...base, venueId: undefined }))).toThrow(/thiếu venueId/);
    expect(() => parseMapImport(JSON.stringify({ ...base, mapImageUrl: 42 }))).toThrow(/mapImageUrl/);
    expect(() => parseMapImport(JSON.stringify({
      ...base,
      sections: [{ ...base.sections[0]!, color: 42 }],
    }))).toThrow(/Màu/);
    expect(() => parseMapImport(JSON.stringify({
      ...base,
      sections: [{
        ...base.sections[0]!,
        rows: [{
          ...base.sections[0]!.rows![0]!,
          seats: [{ ...base.sections[0]!.rows![0]!.seats![0]!, isActive: 'yes' }],
        }],
      }],
    }))).toThrow(/isActive/);
    expect(() => parseMapImport(JSON.stringify({ ...base, venueId: undefined }), {
      venueId: 'venue-1',
      allowVenueTemplate: true,
    })).toThrow(/thiếu venueId/);
    expect(parseMapImport(JSON.stringify({ ...base, venueId: undefined }), {
      allowVenueTemplate: true,
      knownSectionIds: new Set(['section-1']),
      knownRowIds: new Set(['row-1']),
      knownSeatIds: new Set(['seat-1', 'seat-2']),
    }).file.venueId).toBeUndefined();
  });
  it('keeps a generated row without a detailed seat list as generated', () => {
    const generated = { ...zone, rows: [{ id: 'row-generated', label: 'B', seatCount: 2 }] };
    const parsed = parseMapImport(JSON.stringify(buildExportPayload(undefined, 0, [generated], 'venue-1')), {
      venueId: 'venue-1',
      knownSectionIds: new Set(['section-1']),
      knownRowIds: new Set(['row-generated']),
    });
    expect(parsed.zones[0]?.rows[0]?.seats).toBeUndefined();
  });

  it('rejects active imported seats without finite coordinates', () => {
    const invalid = {
      ...zone,
      rows: [{
        ...zone.rows[0]!,
        seats: [{ ...zone.rows[0]!.seats![0]!, active: true, x: 0, y: 0, positioned: false }],
      }],
    };
    const exported = buildExportPayload(undefined, 0, [invalid], 'venue-1');
    expect(() => parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1',
      knownSectionIds: new Set(['section-1']),
      knownRowIds: new Set(['row-1']),
      knownSeatIds: new Set(['seat-1']),
    })).toThrow(/chưa có tọa độ/);
  });

  it('rejects an export from a stale source revision', () => {
    const exported = buildExportPayload(undefined, 2, [zone], 'venue-1', undefined, 2);
    expect(() => parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1',
      currentVersion: 3,
      knownSectionIds: new Set(['section-1']),
    })).toThrow(/revision 2/);
  });

  it('rejects IDs that are not part of the current map', () => {
    const exported = buildExportPayload(undefined, 0, [zone], 'venue-1');
    expect(() => parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1',
      knownSectionIds: new Set(['another-section']),
    })).toThrow(/không thuộc venue\/map/);
  });
});
