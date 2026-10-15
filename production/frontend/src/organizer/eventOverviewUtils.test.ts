import { describe, expect, it } from 'vitest';
import { estimateSalesPace, resolveCheckInContext, resolveEventLifecycle } from './eventOverviewUtils';

const now = Date.parse('2026-10-15T12:00:00Z');

describe('event overview state labels', () => {
  it('maps only real event and ticket sale states', () => {
    expect(resolveEventLifecycle(0, '2026-11-01T00:00:00Z', [], now)).toBe('draft');
    expect(resolveEventLifecycle(1, '2026-11-01T00:00:00Z', [], now)).toBe('pending');
    expect(resolveEventLifecycle(2, '2026-11-01T00:00:00Z', [1], now)).toBe('onSale');
    expect(resolveEventLifecycle(2, '2026-11-01T00:00:00Z', [2, 2], now)).toBe('soldOut');
    expect(resolveEventLifecycle(2, '2026-11-01T00:00:00Z', [0, 3], now)).toBe('published');
    expect(resolveEventLifecycle(3, '2026-11-01T00:00:00Z', [], now)).toBe('completed');
    expect(resolveEventLifecycle(4, '2026-11-01T00:00:00Z', [], now)).toBe('cancelled');
  });

  it('does not label a published event as paused when the API has no paused state', () => {
    expect(resolveEventLifecycle(2, '2026-11-01T00:00:00Z', [0], now)).toBe('published');
  });

  it('shows check-in context without a misleading zero rate before the event', () => {
    expect(resolveCheckInContext('2026-11-01T00:00:00Z', '2026-11-01T04:00:00Z', now)).toBe(
      'upcoming'
    );
    expect(resolveCheckInContext('2026-10-15T11:00:00Z', '2026-10-15T15:00:00Z', now)).toBe('live');
    expect(resolveCheckInContext('2026-10-14T11:00:00Z', '2026-10-14T15:00:00Z', now)).toBe(
      'ended'
    );
  });

  it('estimates sellout only with at least seven calendar days of real sales history', () => {
    expect(
      estimateSalesPace(
        [{ dateUtc: '2026-10-10T00:00:00Z', ticketsSold: 14 }],
        '7d',
        7,
        Date.parse('2026-10-15T12:00:00Z')
      )
    ).toEqual({ averageTicketsPerDay: 2, daysToSellOut: 4 });

    expect(
      estimateSalesPace(
        [{ dateUtc: '2026-10-10T00:00:00Z', ticketsSold: 14 }],
        'all',
        7,
        Date.parse('2026-10-15T12:00:00Z')
      )
    ).toBeNull();
  });
});
