import { render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { getEventPresentation } from './eventPresentation';
import { toDisplayEvent, formatDateLabel } from './catalogUtils';
import type { PublicEventDto, PublicShowDto, PublicTicketTypeDto } from '../shared/catalogApi';
import CatalogEventCard from './CatalogEventCard';
import EventCard from '../components/common/EventCard';
import TrendingEvents from '../components/home/TrendingEvents';
import HeroBanner from '../components/home/HeroBanner';
import SpecialEvents from '../components/home/SpecialEvents';

const now = Date.parse('2030-12-11T13:00:00Z');
function ticket(overrides: Partial<PublicTicketTypeDto> = {}): PublicTicketTypeDto {
  return { id: 'ticket', name: 'GA', price: 12, capacity: 100, minPerOrder: 1, maxPerOrder: 4,
    status: 1, saleStartAt: '2030-12-01T00:00:00Z', saleEndAt: '2030-12-17T00:00:00Z', ...overrides };
}
function show(overrides: Partial<PublicShowDto> = {}): PublicShowDto {
  return { id: 'show', startAt: '2030-12-17T12:30:00Z', endAt: '2030-12-17T15:30:00Z',
    status: 0, ticketTypes: [ticket()], ...overrides };
}
function event(overrides: Partial<PublicEventDto> = {}): PublicEventDto {
  return { id: 'event', title: 'Multi-show play', currency: 'USD', mode: 1, status: 2,
    startAt: '2030-12-09T12:30:00Z', endAt: '2030-12-17T15:30:00Z', shows: [show()], ...overrides };
}

describe('discovery presentation', () => {
  it.each([
    ['on-sale', [ticket()], 12, undefined],
    ['not-open', [ticket({ status: 0, saleStartAt: '2030-12-12T00:00:00Z' })], null, 'Chưa mở bán'],
    ['not-open', [ticket({ status: 0 })], null, 'Chưa mở bán'],
    ['sold-out', [ticket({ status: 2 })], null, 'Hết vé'],
    ['closed', [ticket({ status: 3 })], null, 'Đã ngừng bán'],
    ['closed', [ticket({ saleEndAt: '2030-12-10T00:00:00Z' })], null, 'Đã ngừng bán'],
    ['unknown', [], null, 'Giá chưa công bố'],
    ['unknown', [ticket({ price: Number.NaN })], null, 'Giá chưa công bố'],
    ['free', [ticket({ price: 0 })], 0, 'Miễn phí'],
  ] as const)('separates %s from the numeric price', (state, tickets, price, label) => {
    const result = getEventPresentation(event({ shows: [show({ ticketTypes: [...tickets] })] }), now);
    expect(result.salesState).toBe(state);
    expect(result.price).toBe(price);
    expect(result.badges.map((badge) => badge.label)).toEqual(label ? [label] : []);
  });

  it.each([
    [ticket(), 'Đang diễn ra'],
    [ticket({ status: 3 }), 'Đã ngừng bán'],
    [ticket({ status: 2 }), 'Hết vé'],
    [ticket({ status: 0 }), 'Chưa mở bán'],
    [ticket({ price: Number.NaN }), 'Giá chưa công bố'],
    [ticket({ price: 0 }), 'Miễn phí'],
  ])('selects one priority badge for an ongoing show: %s', (ticketType, label) => {
    const result = getEventPresentation(event({ shows: [show({ status: 1,
      startAt: '2030-12-11T12:30:00Z', endAt: '2030-12-11T15:30:00Z', ticketTypes: [ticketType] })] }), now);
    expect(result.lifecycle).toBe('ongoing');
    expect(result.badges.map((badge) => badge.label)).toEqual([label]);
  });

  it('picks the next show and excludes cheaper historical and cancelled tickets', () => {
    const result = getEventPresentation(event({ shows: [
      show({ id: 'old', status: 2, startAt: '2030-12-09T12:30:00Z', endAt: '2030-12-09T15:30:00Z', ticketTypes: [ticket({ price: 1 })] }),
      show({ id: 'cancelled', status: 3, ticketTypes: [ticket({ price: 0 })] }), show(),
    ] }), now);
    expect(result.lifecycle).toBe('upcoming');
    expect(result.displayStartAt).toBe('2030-12-17T12:30:00Z');
    expect(result.price).toBe(12);
  });

  it.each([0, 1, 2, 3] as const)('prioritizes ended over ticket status %s and hides the price', (status) => {
    const result = getEventPresentation(event({ status: 3, shows: [show({ ticketTypes: [ticket({ status })] })] }), now);
    expect(result.lifecycle).toBe('past');
    expect(result.price).toBeNull();
    expect(result.badges.map((badge) => badge.label)).toEqual(['Đã kết thúc']);
  });

  it('does not keep an event upcoming when all shows are completed, expired or cancelled', () => {
    for (const shows of [[], [show({ status: 2 })], [show({ status: 3 })],
      [show({ endAt: '2030-12-10T15:30:00Z' })]]) {
      expect(getEventPresentation(event({ shows }), now).lifecycle).toBe('past');
    }
  });

  it('keeps the same corner labels and empty price line throughout Home and Catalog', () => {
    vi.spyOn(Date, 'now').mockReturnValue(now);
    const dto = event({ shows: [show({ status: 1, startAt: '2030-12-11T12:30:00Z',
      endAt: '2030-12-11T15:30:00Z', ticketTypes: [ticket({ status: 3 })] })] });
    const mapped = toDisplayEvent(dto);
    const presentation = getEventPresentation(dto);
    const home = { id: dto.id, title: dto.title, image: mapped.image, price: presentation.price,
      currency: mapped.currency, date: mapped.dateLabel, location: mapped.location, statusBadges: presentation.badges };
    render(<MemoryRouter>
      <div data-testid="catalog"><CatalogEventCard event={mapped} /></div>
      <div data-testid="home"><EventCard {...home} /></div>
      <div data-testid="trending"><TrendingEvents events={[home]} /></div>
      <div data-testid="hero"><HeroBanner banners={[home]} /></div>
      <div data-testid="special"><SpecialEvents events={[home]} /></div>
    </MemoryRouter>);
    for (const area of ['catalog', 'home', 'trending', 'hero', 'special']) {
      expect(within(screen.getByTestId(area)).getByText('Đã ngừng bán')).toBeInTheDocument();
      expect(within(screen.getByTestId(area)).queryByText('Đang diễn ra')).not.toBeInTheDocument();
    }
    expect(screen.queryByText(/Từ|Đang cập nhật|Miễn phí/)).not.toBeInTheDocument();
    expect(mapped.dateLabel).toBe(formatDateLabel(dto.shows[0].startAt));
  });
});
