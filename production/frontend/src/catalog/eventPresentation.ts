import type { PublicEventDto, PublicShowDto, PublicTicketTypeDto } from '../shared/catalogApi';

export type EventLifecycle = 'ongoing' | 'upcoming' | 'past';
export type EventSalesState = 'on-sale' | 'not-open' | 'sold-out' | 'closed' | 'unknown' | 'free';
export interface EventBadge { label: string; tone: 'live' | 'ended' | 'neutral' | 'free' }

type EventSchedule = Pick<PublicEventDto, 'status' | 'startAt' | 'endAt' | 'shows'>;

/**
 * Khớp với backend (CatalogDtoMapper.OrderShowsForPublic): suất đang diễn ra trước,
 * sắp diễn ra (gần nhất) tiếp theo, đã qua xuống cuối (mới nhất trong nhóm đã qua lên
 * trước). Xếp theo cửa sổ thời gian thực thay cho ShowStatus lưu trữ, vì trạng thái
 * backend chuyển theo chu kỳ nền có thể trễ hơn đồng hồ. Tie-break bằng Id.
 */
export function orderPublicShows<T extends Pick<PublicShowDto, 'id' | 'startAt' | 'endAt' | 'status'>>(
  shows: readonly T[],
  now = Date.now(),
): T[] {
  const rank = (show: T): 0 | 1 | 2 => {
    const start = Date.parse(show.startAt);
    const end = Date.parse(show.endAt);
    if (show.status === 2 || (Number.isFinite(end) && end <= now)) return 2;
    if (Number.isFinite(start) && start <= now) return 0;
    return 1;
  };
  return [...shows].sort((left, right) => {
    const rankDiff = rank(left) - rank(right);
    if (rankDiff !== 0) return rankDiff;
    const leftStart = Date.parse(left.startAt);
    const rightStart = Date.parse(right.startAt);
    const leftEnd = Date.parse(left.endAt);
    const rightEnd = Date.parse(right.endAt);
    if (rank(left) === 2) {
      if (leftEnd !== rightEnd) return rightEnd - leftEnd;
    } else if (leftStart !== rightStart) {
      return leftStart - rightStart;
    }
    if (leftEnd !== rightEnd) return leftEnd - rightEnd;
    return left.id < right.id ? -1 : left.id > right.id ? 1 : 0;
  });
}

/** Trong mỗi suất, vé theo giá tăng dần; tie-break tên rồi Id. */
export function orderPublicTicketTypes<T extends Pick<PublicTicketTypeDto, 'id' | 'name' | 'price'>>(
  ticketTypes: readonly T[],
): T[] {
  return [...ticketTypes].sort((left, right) => {
    if (left.price !== right.price) return left.price - right.price;
    const nameDiff = left.name.localeCompare(right.name);
    if (nameDiff !== 0) return nameDiff;
    return left.id < right.id ? -1 : left.id > right.id ? 1 : 0;
  });
}

export function orderPublicEventShows<T extends PublicEventDto>(event: T, now = Date.now()): T {
  return {
    ...event,
    shows: orderPublicShows(event.shows ?? [], now).map((show) => ({
      ...show,
      ticketTypes: orderPublicTicketTypes(show.ticketTypes ?? []),
    })),
  };
}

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
