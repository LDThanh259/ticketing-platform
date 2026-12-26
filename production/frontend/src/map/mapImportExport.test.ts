import { describe, expect, it } from 'vitest';
import { buildExportPayload, sectionToEditorZone, type EditorZone } from './mapModel';
import { MAP_LIMITS, MapImportError, parseMapImport } from './mapImportExport';
import { editorZoneRowsSignature, mergeZoneThreeWay } from './mapRecovery';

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

  it('preserves distinct editor IDs when two saved zones exchange names', () => {
    const first: EditorZone = { ...zone, type: 0, gaCapacity: 100, rows: [] };
    const second = { ...first, id: 'section-2', clientId: 'client-2', name: 'Standard' };
    const exported = buildExportPayload(undefined, 0, [
      { ...first, name: second.name },
      { ...second, name: first.name },
    ], 'venue-1');
    const parsed = parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1',
      knownSectionIds: new Set([first.id!, second.id]),
      currentZones: [first, second],
    });
    expect(parsed.zones.map((item) => item.clientId)).toEqual([first.clientId, second.clientId]);
  });

  it.each([false, true])('reserves the saved zone before matching a new zone by name (new first: %s)', (newFirst) => {
    const saved: EditorZone = { ...zone, type: 0, gaCapacity: 100, rows: [] };
    const added = { ...saved, id: undefined, clientId: 'new', name: 'Balcony' };
    const exported = buildExportPayload(undefined, 0, newFirst ? [added, saved] : [saved, added], 'venue-1', undefined, 7);
    // After export, delete the new zone and give its name to the saved one.
    const { zones } = parseMapImport(JSON.stringify(exported), {
      currentZones: [{ ...saved, name: added.name }],
      knownSectionIds: new Set([saved.id!]),
      currentVersion: 7,
    });
    const restored = zones.find((item) => item.name === saved.name)!;
    const other = zones.find((item) => item.name === added.name)!;
    expect(restored).toMatchObject({ id: saved.id, clientId: saved.clientId });
    expect(other.id).toBeUndefined();
    expect(other.clientId).not.toBe(restored.clientId);
  });

  it('reserves row and seat IDs before falling back to labels and seat numbers', () => {
    const row = zone.rows[0];
    const savedSeat = row.seats![0];
    const exported = buildExportPayload(undefined, 0, [{
      ...zone,
      rows: [
        { label: 'B', seatCount: 1 },
        { ...row, seats: [{ ...savedSeat, id: undefined, n: '2' }, savedSeat] },
      ],
    }], 'venue-1');
    const { zones } = parseMapImport(JSON.stringify(exported), {
      currentZones: [{ ...zone, rows: [{ ...row, label: 'B', seats: [{ ...savedSeat, n: '2' }] }] }],
      knownRowIds: new Set([row.id!]),
      knownSeatIds: new Set([savedSeat.id!]),
    });
    expect(zones[0].rows.map((item) => item.id)).toEqual([undefined, row.id]);
    expect(zones[0].rows[1].seats?.map((seat) => seat.id)).toEqual([undefined, savedSeat.id]);
  });

  it('retains unclaimed IDs on a legacy export without section, row or seat IDs', () => {
    const exported = buildExportPayload(undefined, 0, [zone], 'venue-1');
    const section = exported.sections[0];
    delete section.id;
    delete section.rows![0].id;
    for (const seat of section.rows![0].seats!) delete seat.id;
    const { zones } = parseMapImport(JSON.stringify(exported), { currentZones: [zone] });
    expect(zones[0]).toMatchObject({ id: zone.id, clientId: zone.clientId });
    expect(editorZoneRowsSignature(zones[0])).toBe(editorZoneRowsSignature(zone));
  });

  it('does not reintroduce duplicate IDs from a previously imported draft during fallback', () => {
    const current = { ...zone, rows: [{ id: 'row-1', label: 'A', seatCount: 1, seatIds: ['s1'] }] };
    const other = { ...current, id: 'section-2', name: 'Balcony' };
    const exported = buildExportPayload(undefined, 0, [current, other].map((item) => ({
      ...item, rows: [{ label: 'A', seatCount: 1 }],
    })), 'venue-1');
    const { zones } = parseMapImport(JSON.stringify(exported), { currentZones: [current, other] });
    expect(zones[0].clientId).not.toBe(zones[1].clientId);
    expect(zones[0].rows[0]).toMatchObject({ id: 'row-1', seatIds: ['s1'] });
    expect(zones[1].rows[0].id).toBeUndefined();
    expect(zones[1].rows[0].seatIds).toBeUndefined();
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

  it.each([false, true])('keeps generated seat IDs and merges a later server row edit (legacy: %s)', (legacy) => {
    const row = { id: 'row-1', label: 'A', seatCount: 2, seatIds: ['s1', 's2'] };
    const grid = { ...zone, rows: [row] };
    const exported = buildExportPayload(undefined, 0, [grid], 'venue-1');
    expect(exported.sections[0].rows![0].seatIds).toEqual(row.seatIds);
    if (legacy) delete exported.sections[0].rows![0].seatIds;
    const { zones } = parseMapImport(JSON.stringify(exported), {
      currentZones: [grid],
      knownSeatIds: new Set(['S1', 's2']),
    });
    expect(zones[0].rows[0].seats).toBeUndefined();
    expect(editorZoneRowsSignature(zones[0])).toBe(editorZoneRowsSignature(grid));
    const server = { ...grid, rows: [{ ...row, label: 'B' }] };
    const { merged, hasConflict } = mergeZoneThreeWay(grid, zones[0], server);
    expect(hasConflict).toBe(false);
    expect(merged.rows).toEqual(server.rows);
  });

  it.each([1, 3])('keeps only existing generated IDs after resizing a row to %i seats', (seatCount) => {
    const row = { label: 'A', seatCount, seatIds: ['s1', 's2'] };
    const exported = buildExportPayload(undefined, 0, [{ ...zone, rows: [row] }], 'venue-1');
    const { zones } = parseMapImport(JSON.stringify(exported), { knownSeatIds: new Set(row.seatIds) });
    expect(zones[0].rows[0].seatIds).toEqual(row.seatIds.slice(0, seatCount));
    expect(zones[0].rows[0].seatCount).toBe(seatCount);
  });

  it.each([0, 2])('imports a schema-1 grid reduced to %i seats without changing the original map', (seatCount) => {
    const baseline = sectionToEditorZone({
      id: 'section-1', name: 'Premium', type: 1, points: zone.points, seatCount: 3,
      rows: [{
        id: 'row-1', rowLabel: 'A', displayOrder: 0, seatCount: 3, isGenerated: true,
        seats: ['s1', 's2', 's3'].map((id, index) => ({
          id, seatNumber: String(index + 1), positionX: null, positionY: null, isActive: true,
        })),
      }],
    });
    const exported = buildExportPayload(undefined, 0, [baseline], 'venue-1', undefined, 7);
    // Reproduce the old exporter: change only the count, leaving all three IDs.
    exported.sections[0].rows![0].seatCount = seatCount;
    const { zones, file } = parseMapImport(JSON.stringify(exported), {
      venueId: 'venue-1', currentVersion: 7, currentZones: [baseline],
      knownSectionIds: new Set(['section-1']), knownRowIds: new Set(['row-1']),
      knownSeatIds: new Set(['s1', 's2', 's3']),
    });
    const expected = { id: 'row-1', seatCount, seatIds: ['s1', 's2', 's3'].slice(0, seatCount) };
    expect(file.sections[0].rows![0]).toMatchObject(expected);
    expect(zones[0].rows[0]).toMatchObject(expected);
    expect(zones[0].rows[0].seats).toBeUndefined();
    expect(baseline.rows[0]).toMatchObject({ seatCount: 3, seatIds: ['s1', 's2', 's3'] });
    const { merged, hasConflict } = mergeZoneThreeWay(baseline, zones[0], { ...baseline, name: 'VIP' });
    expect(hasConflict).toBe(false);
    expect(merged.name).toBe('VIP');
    expect(merged.rows[0]).toMatchObject(expected);
  });

  it.each(['unknown', 'S1', 'seat-1', ' ', 42, null])('validates even discarded schema-1 IDs (%j)', (tail) => {
    const exported = buildExportPayload(undefined, 0, [zone], 'venue-1');
    exported.sections[0].rows!.push({
      rowLabel: 'B', displayOrder: 1, seatCount: 1, seatIds: ['s1', tail] as string[],
    });
    expect(() => parseMapImport(JSON.stringify(exported), {
      knownSeatIds: new Set(['s1', 'seat-1', 'seat-2']),
    })).toThrow(MapImportError);
  });

  it('enforces the row limit before trimming old generated IDs', () => {
    const ids = Array.from({ length: MAP_LIMITS.seatsPerRow + 1 }, (_, index) => 's' + index);
    const exported = buildExportPayload(undefined, 0, [{ ...zone, rows: [{ label: 'A', seatCount: 1 }] }], 'venue-1');
    exported.sections[0].rows![0].seatIds = ids;
    expect(() => parseMapImport(JSON.stringify(exported), { knownSeatIds: new Set(ids) })).toThrow(MapImportError);
  });

  it('counts all original grid identities against the map limit, even after reducing each row', () => {
    const rows = Math.floor(MAP_LIMITS.seatsTotal / MAP_LIMITS.seatsPerRow / 2) + 1;
    const grids = [1, 2].map((section) => ({
      ...zone, name: 'Zone ' + section, id: 'section-' + section,
      rows: Array.from({ length: rows }, (_, index) => ({
        label: 'R' + index, seatCount: MAP_LIMITS.seatsPerRow,
        seatIds: Array.from({ length: MAP_LIMITS.seatsPerRow }, (_, seat) => [section, index, seat].join('-')),
      })),
    }));
    const exported = buildExportPayload(undefined, 0, grids, 'venue-1');
    for (const section of exported.sections) {
      for (const row of section.rows!) row.seatCount = 1;
    }
    expect(() => parseMapImport(JSON.stringify(exported))).toThrow(/Tổng tối đa .* ghế/);
  });

  it('never shifts legacy grid IDs or borrows an ID explicitly assigned to another row', () => {
    const grid = { id: 'row-1', label: 'A', seatCount: 3 };
    const exported = buildExportPayload(undefined, 0, [{
      ...zone,
      rows: [grid, { label: 'B', seatCount: 1, seatIds: ['s2'] }],
    }], 'venue-1');
    const { zones } = parseMapImport(JSON.stringify(exported), {
      currentZones: [{ ...zone, rows: [{ ...grid, seatIds: ['s1', 's2', 's3'] }] }],
      knownSeatIds: new Set(['s1', 's2', 's3']),
    });
    expect(zones[0].rows.map((row) => row.seatIds)).toEqual([['s1'], ['s2']]);
  });

  it.each([
    { seatIds: 's1' },
    { seatIds: [42] },
    { seatIds: [' '] },
    { seatIds: ['unknown'] },
    { seatIds: ['s1', 'S1'] },
    { seatIds: ['seat-1'] }, // Also explicitly used by a detailed seat.
  ])('rejects invalid generated identities %j', ({ seatIds }) => {
    const exported = buildExportPayload(undefined, 0, [zone], 'venue-1');
    exported.sections[0].rows!.push({
      rowLabel: 'B', displayOrder: 1, seatCount: 2, seatIds: seatIds as string[],
    });
    expect(() => parseMapImport(JSON.stringify(exported), {
      knownSeatIds: new Set(['s1', 's2', 's3', 'seat-1', 'seat-2']),
    })).toThrow(MapImportError);
  });

  it('rejects a row that mixes generated IDs and a detailed layout', () => {
    const exported = buildExportPayload(undefined, 0, [zone], 'venue-1');
    exported.sections[0].rows![0].seatIds = ['s1'];
    expect(() => parseMapImport(JSON.stringify(exported))).toThrow(MapImportError);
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
