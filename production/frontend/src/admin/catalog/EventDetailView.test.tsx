import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { CatalogEventDto } from '../../shared/catalogApi';
import { EventDetailView } from './EventDetailView';

const event: CatalogEventDto = {
  id: 'event-1',
  title: 'Concert',
  description:
    '<p>Overview <strong>Formatting survives</strong></p><script>badCall()</script><img src="x" onerror="badCall()"><iframe src="https://example.test">Hidden iframe</iframe>',
  mode: 1,
  organizerId: 'org-1',
  organizerName: 'Organizer',
  startAt: '2026-12-01T10:00:00Z',
  endAt: '2026-12-01T12:00:00Z',
  createdAt: '2026-11-01T10:00:00Z',
  updatedAt: '2026-11-28T10:00:00Z',
  status: 1,
  currency: 'USD',
  shows: [
    {
      id: 'show-1',
      eventId: 'event-1',
      startAt: '2026-12-01T10:00:00Z',
      endAt: '2026-12-01T12:00:00Z',
      status: 0,
      ticketTypes: [
        {
          id: 'ticket-1',
          showId: 'show-1',
          name: 'VIP',
          price: 25,
          capacity: 100,
          minPerOrder: 1,
          maxPerOrder: 4,
          saleStartAt: '2026-11-01T10:00:00Z',
          saleEndAt: '2026-12-01T10:00:00Z',
          status: 1,
        },
      ],
    },
  ],
};
function open() {
  return render(
    <EventDetailView
      event={event}
      canReview
      mfaBlocked={false}
      busy={false}
      onBack={vi.fn()}
      onApprove={vi.fn()}
      onReject={vi.fn()}
    />
  );
}

describe('Event detail tabs', () => {
  it('supports keyboard navigation between existing information, shows and ticket fields', () => {
    open();
    const info = screen.getByRole('tab', { name: 'Thông tin' });
    expect(info).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('heading', { name: 'Thông tin sự kiện' })).toBeVisible();
    expect(screen.queryByRole('heading', { name: 'Lịch diễn' })).not.toBeInTheDocument();
    fireEvent.keyDown(info, { key: 'ArrowRight' });
    const tickets = screen.getByRole('tab', { name: 'Lịch & vé' });
    expect(tickets).toHaveFocus();
    expect(tickets).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tabpanel', { name: 'Lịch & vé' })).toHaveTextContent('VIP');
    expect(screen.getByRole('heading', { name: 'Lịch diễn' })).toBeVisible();
    fireEvent.keyDown(tickets, { key: 'Home' });
    expect(info).toHaveFocus();
    expect(screen.getByRole('heading', { name: 'Thông tin sự kiện' })).toBeVisible();
  });

  it('renders allowed HTML formatting in the content tab while discarding executable markup', () => {
    const { container } = open();
    fireEvent.keyDown(screen.getByRole('tab', { name: 'Thông tin' }), { key: 'End' });
    expect(screen.getByRole('tab', { name: 'Nội dung & ảnh' })).toHaveFocus();
    const formatted = screen.getByText('Formatting survives');
    expect(formatted.tagName).toBe('STRONG');
    expect(formatted).toBeVisible();
    expect(container.querySelector('script, iframe, img, [onerror]')).toBeNull();
    expect(screen.queryByText('badCall()')).not.toBeInTheDocument();
    expect(screen.queryByText('Hidden iframe')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Phê duyệt' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Từ chối' })).toBeInTheDocument();
  });
});
