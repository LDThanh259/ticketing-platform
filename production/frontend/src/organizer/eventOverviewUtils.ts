import type { EventStatusNumber, TicketTypeStatusNumber } from '../shared/catalogApi';

export type EventLifecycle =
  'draft' | 'pending' | 'onSale' | 'soldOut' | 'published' | 'completed' | 'cancelled';

/** Use only states represented by Catalog or the event's ticket-type statuses. */
export function resolveEventLifecycle(
  status: EventStatusNumber,
  endAt: string,
  ticketStatuses: TicketTypeStatusNumber[],
  now = Date.now()
): EventLifecycle {
  if (status === 4) return 'cancelled';
  if (status === 0) return 'draft';
  if (status === 1) return 'pending';
  if (status === 3 || Date.parse(endAt) <= now) return 'completed';
  if (ticketStatuses.length > 0 && ticketStatuses.every((value) => value === 2)) return 'soldOut';
  if (ticketStatuses.includes(1)) return 'onSale';
  return 'published';
}

export type CheckInContext = 'upcoming' | 'live' | 'ended';

/** Avoid presenting a zero-percent check-in rate before any show has started. */
export function resolveCheckInContext(
  startAt: string,
  endAt: string,
  now = Date.now()
): CheckInContext {
  const start = Date.parse(startAt);
  const end = Date.parse(endAt);
  if (Number.isFinite(start) && now < start) return 'upcoming';
  if (Number.isFinite(end) && now <= end) return 'live';
  return 'ended';
}

export interface SalesPace {
  averageTicketsPerDay: number;
  daysToSellOut: number | null;
}

/** Estimate only when at least seven calendar days of paid-ticket history are available. */
export function estimateSalesPace(
  points: ReadonlyArray<{ dateUtc: string; ticketsSold: number }>,
  range: '7d' | '30d' | 'all',
  availableTickets: number | null,
  now = Date.now()
): SalesPace | null {
  if (points.length === 0) return null;
  let firstDay = Number.POSITIVE_INFINITY;
  for (const point of points) {
    const timestamp = Date.parse(point.dateUtc);
    if (Number.isFinite(timestamp)) firstDay = Math.min(firstDay, timestamp);
  }
  if (!Number.isFinite(firstDay)) return null;
  const utcToday = Date.UTC(new Date(now).getUTCFullYear(), new Date(now).getUTCMonth(), new Date(now).getUTCDate());
  const firstUtcDay = Date.UTC(new Date(firstDay).getUTCFullYear(), new Date(firstDay).getUTCMonth(), new Date(firstDay).getUTCDate());
  const observedDays = range === '7d' ? 7 : range === '30d' ? 30 : Math.floor((utcToday - firstUtcDay) / 86_400_000) + 1;
  if (observedDays < 7) return null;

  const averageTicketsPerDay = points.reduce((total, point) => total + point.ticketsSold, 0) / observedDays;
  if (averageTicketsPerDay <= 0) return null;
  return {
    averageTicketsPerDay,
    daysToSellOut: availableTickets !== null && availableTickets > 0
      ? Math.ceil(availableTickets / averageTicketsPerDay)
      : null,
  };
}
