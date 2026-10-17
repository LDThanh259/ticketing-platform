import { describe, expect, it } from 'vitest';
import type { AvailabilitySnapshot } from '../shared/inventoryApi';
import type { PublicTicketTypeDto } from '../shared/catalogApi';
import {
  CHECKOUT_TERMS_VERSION,
  IdempotencyKey,
  buildHoldRequest,
  formatRemaining,
  holdRemainingMs,
  orderFingerprint,
  priceSelection,
  validateBuyer,
} from './checkoutFlow';

const ticketTypes = [
  { id: 'tt-vip', name: 'VIP', price: 500000 },
  { id: 'tt-ga', name: 'GA', price: 200000 },
] as PublicTicketTypeDto[];

function availability(overrides: Partial<AvailabilitySnapshot> = {}): AvailabilitySnapshot {
  return {
    showId: 'show-1',
    snapshotVersion: 1,
    serverTime: '2026-10-01T10:00:00Z',
    seats: [
      { id: 'unit-1', ticketTypeId: 'tt-vip', seatDefinitionId: 'sd-1', status: 0, version: 1, rowLabel: 'A', seatNumber: '1' },
      { id: 'unit-2', ticketTypeId: 'tt-vip', seatDefinitionId: 'sd-2', status: 0, version: 1, rowLabel: 'A', seatNumber: '2' },
      { id: 'unit-3', ticketTypeId: 'tt-vip', seatDefinitionId: 'sd-3', status: 1, version: 1, rowLabel: 'A', seatNumber: '3' },
    ],
    buckets: [{ id: 'bucket-ga', ticketTypeId: 'tt-ga', version: 1, available: 5 }],
    ...overrides,
  };
}

describe('buildHoldRequest', () => {
  it('maps reserved seats to inventoryUnitId and GA ticket quantities to bucketId', () => {
    const result = buildHoldRequest({
      showId: 'show-1',
      seatIds: ['unit-2', 'unit-1'],
      gaQuantities: { 'tt-ga': 2, 'tt-vip': 0 },
      availability: availability(),
      ticketTypes,
    });
    expect(result.reason).toBeUndefined();
    expect(result.request).toEqual({
      showId: 'show-1',
      seats: [{ inventoryUnitId: 'unit-2' }, { inventoryUnitId: 'unit-1' }],
      gaItems: [{ bucketId: 'bucket-ga', quantity: 2 }],
    });
  });

  it('refuses an empty selection instead of posting a hold', () => {
    const result = buildHoldRequest({
      showId: 'show-1', seatIds: [], gaQuantities: { 'tt-ga': 0 }, availability: availability(), ticketTypes,
    });
    expect(result.reason).toBe('empty');
    expect(result.request.seats).toHaveLength(0);
  });

  it('refuses the whole selection when one seat is no longer available (no partial hold)', () => {
    const result = buildHoldRequest({
      showId: 'show-1', seatIds: ['unit-1', 'unit-3'], gaQuantities: {}, availability: availability(), ticketTypes,
    });
    expect(result.reason).toBe('stale-seat');
    expect(result.request.seats).toHaveLength(0);
  });

  it('refuses GA whose bucket disappeared from the snapshot', () => {
    const result = buildHoldRequest({
      showId: 'show-1', seatIds: [], gaQuantities: { 'tt-vip': 1 }, availability: availability(), ticketTypes,
    });
    expect(result.reason).toBe('no-bucket');
  });
});

describe('priceSelection', () => {
  it('prices exactly like the server: round(unit price) * quantity per ticket type', () => {
    const priced = priceSelection(
      [
        { inventoryUnitId: 'unit-1', bucketId: null, quantity: 1 },
        { inventoryUnitId: 'unit-2', bucketId: null, quantity: 1 },
        { inventoryUnitId: null, bucketId: 'bucket-ga', quantity: 3 },
      ],
      availability(),
      ticketTypes,
      (unitId) => (unitId === 'unit-1' ? 'A1' : 'A2'),
    );
    expect(priced.complete).toBe(true);
    // 2 × 500.000 + 3 × 200.000
    expect(priced.totalMinor).toBe(1_600_000);
    expect(priced.lines).toEqual([
      { label: 'A1', quantity: 2, unitPriceMinor: 500000 },
      { label: 'GA', quantity: 3, unitPriceMinor: 200000 },
    ]);
  });

  it('marks the pricing incomplete instead of sending a zero total', () => {
    const priced = priceSelection(
      [{ inventoryUnitId: 'unit-unknown', bucketId: null, quantity: 1 }],
      availability(),
      ticketTypes,
      () => '?',
    );
    expect(priced).toEqual({ lines: [], totalMinor: 0, complete: false, currency: 'VND' });
  });

  it('scales minor units by the event currency: USD prices are cents, VND prices are dong', () => {
    // Cùng một giá 500.00 nhưng đơn vị khác nhau phải ra hai con số khác nhau 100 lần.
    // Nếu client cứ làm tròn như VND thì một vé $500 sẽ bị thành $5.
    const fiveHundred = [{ id: 'tt-vip', name: 'VIP', price: 500 }] as PublicTicketTypeDto[];
    const usd = priceSelection(
      [{ inventoryUnitId: 'unit-1', bucketId: null, quantity: 2 }],
      availability(),
      fiveHundred,
      () => 'A1',
      'USD',
    );
    expect(usd.totalMinor).toBe(100_000);
    expect(usd.currency).toBe('USD');

    const vnd = priceSelection(
      [{ inventoryUnitId: 'unit-1', bucketId: null, quantity: 2 }],
      availability(),
      fiveHundred,
      () => 'A1',
      'VND',
    );
    expect(vnd.totalMinor).toBe(1_000);
    expect(vnd.currency).toBe('VND');
  });

  it('falls back to VND when the event has no currency field (legacy events)', () => {
    const priced = priceSelection(
      [{ inventoryUnitId: 'unit-1', bucketId: null, quantity: 1 }],
      availability(),
      ticketTypes,
      () => 'A1',
    );
    expect(priced.currency).toBe('VND');
    expect(priced.totalMinor).toBe(500_000);
  });
});

describe('hold deadline', () => {
  const expiresAt = '2026-10-01T10:15:00Z';
  const serverTime = '2026-10-01T10:00:00Z';

  it('derives the countdown from server time, not the browser clock', () => {
    // Client nhận hold lúc 10:20 local (lệch 5 phút so với server) → vẫn còn ~14:00.
    const loadedAt = Date.parse('2026-10-01T10:20:00Z');
    const now = loadedAt + 30_000;
    expect(holdRemainingMs(expiresAt, serverTime, loadedAt, now)).toBe(14 * 60_000 + 30_000);
  });

  it('never returns negative time and never extends the TTL', () => {
    const loadedAt = Date.parse('2026-10-01T10:00:00Z');
    expect(holdRemainingMs(expiresAt, serverTime, loadedAt, loadedAt + 20 * 60_000)).toBe(0);
  });

  it('formats minutes:seconds', () => {
    expect(formatRemaining(14 * 60_000 + 5_000)).toBe('14:05');
    expect(formatRemaining(45_000)).toBe('00:45');
    expect(formatRemaining(-1)).toBe('00:00');
  });
});

describe('validateBuyer', () => {
  it('accepts a valid buyer with terms', () => {
    expect(validateBuyer({ fullName: ' Nguyễn Văn A ', email: 'a@example.com', phone: '0987654321' }, true)).toEqual({});
  });

  it.each([
    ['fullName', { fullName: '', email: 'a@example.com', phone: '0987654321' }, true],
    ['email', { fullName: 'A', email: 'khong-phai-email', phone: '0987654321' }, true],
    ['phone', { fullName: 'A', email: 'a@example.com', phone: '123' }, true],
    ['terms', { fullName: 'A', email: 'a@example.com', phone: '0987654321' }, false],
  ] as const)('rejects an invalid %s', (field, buyer, terms) => {
    expect(Object.keys(validateBuyer(buyer, terms))).toContain(field);
  });
});

describe('IdempotencyKey', () => {
  it('reuses the key for an identical payload and rotates it when the payload changes', () => {
    const keys = new IdempotencyKey();
    const first = keys.forRequest('payload-a');
    expect(keys.forRequest('payload-a')).toBe(first);
    expect(keys.forRequest('payload-b')).not.toBe(first);
  });

  it('builds a stable fingerprint that ignores key order but tracks the accepted total', () => {
    const base = {
      holdId: 'h1',
      buyer: { fullName: 'A', email: 'a@example.com', phone: '0987654321' },
      termsAccepted: true,
      termsVersion: CHECKOUT_TERMS_VERSION,
      acceptedTotal: 1000,
      acceptedFeePolicyVersion: 3,
    };
    expect(orderFingerprint(base)).toBe(orderFingerprint({ ...base }));
    expect(orderFingerprint(base)).not.toBe(orderFingerprint({ ...base, acceptedTotal: 2000 }));
    expect(orderFingerprint(base)).not.toBe(orderFingerprint({ ...base, acceptedFeePolicyVersion: 4 }));
    expect(orderFingerprint(base)).not.toBe(orderFingerprint({ ...base, acceptedCurrency: 'USD' }));
  });
});
