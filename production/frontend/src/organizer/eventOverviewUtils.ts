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
