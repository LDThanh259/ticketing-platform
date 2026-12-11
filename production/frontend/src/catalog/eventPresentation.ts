import type { PublicEventDto, PublicShowDto } from '../shared/catalogApi';

export type EventLifecycle = 'ongoing' | 'upcoming' | 'past';
export type EventSalesState = 'on-sale' | 'not-open' | 'sold-out' | 'closed' | 'unknown' | 'free';
export interface EventBadge { label: string; tone: 'live' | 'ended' | 'neutral' | 'free' }

type EventSchedule = Pick<PublicEventDto, 'status' | 'startAt' | 'endAt' | 'shows'>;

/** Shared by Home and Catalog. A price is never a substitute for a sales status. */
export function getEventPresentation(event: EventSchedule, now = Date.now()) {
  const shows = event.shows.filter((show) => show.status !== 3);
  const active = event.status === 2 ? shows.filter((show) =>
    (show.status === 0 || show.status === 1) && Date.parse(show.endAt) > now) : [];
  const live = active.filter((show) => show.status === 1 && Date.parse(show.startAt) <= now);
  const lifecycle: EventLifecycle = live.length > 0 ? 'ongoing'
    : active.length > 0
      ? 'upcoming' : 'past';
  const earliest = (items: PublicShowDto[]) => items.reduce<PublicShowDto | undefined>(
    (selected, show) => !selected || Date.parse(show.startAt) < Date.parse(selected.startAt) ? show : selected, undefined);
  const latest = shows.reduce<PublicShowDto | undefined>(
    (selected, show) => !selected || Date.parse(show.endAt) > Date.parse(selected.endAt) ? show : selected, undefined);
  const representative = earliest(live) ?? earliest(active) ?? latest;
  const tickets = active.flatMap((show) => show.ticketTypes);
  const onSale = tickets.filter((ticket) => ticket.status === 1
    && Date.parse(ticket.saleStartAt) <= now && Date.parse(ticket.saleEndAt) > now);
  const prices = onSale.map((ticket) => ticket.price)
    .filter((price) => Number.isFinite(price) && price >= 0);
  const price = prices.length ? Math.min(...prices) : null;
  const salesState: EventSalesState = price !== null ? price === 0 ? 'free' : 'on-sale'
    : onSale.length > 0 ? 'unknown'
    : tickets.some((ticket) => (ticket.status === 0 || ticket.status === 1)
      && Date.parse(ticket.saleEndAt) > now && (ticket.status === 0 || Date.parse(ticket.saleStartAt) > now)) ? 'not-open'
    : tickets.some((ticket) => ticket.status === 2) ? 'sold-out'
    : tickets.length > 0 ? 'closed' : 'unknown';
  const badges: EventBadge[] = [];
  if (lifecycle === 'past') badges.push({ label: 'Đã kết thúc', tone: 'ended' });
  else {
    const label = { 'on-sale': '', 'not-open': 'Chưa mở bán', 'sold-out': 'Hết vé',
      closed: 'Đã ngừng bán', unknown: 'Giá chưa công bố', free: 'Miễn phí' }[salesState];
    // One corner label: ended first, then sales/free information, then live.
    // Sales information determines whether the visitor can still buy a ticket.
    if (label) badges.push({ label, tone: salesState === 'free' ? 'free' : 'neutral' });
    else if (lifecycle === 'ongoing') badges.push({ label: 'Đang diễn ra', tone: 'live' });
  }
  return { lifecycle, salesState, badges,
    price: lifecycle === 'past' ? null : price,
    displayStartAt: representative?.startAt ?? event.startAt };
}
