import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventOverviewPage from './EventOverviewPage';

const { getEventOverview, getMyEvent, getVenue } = vi.hoisted(() => ({
  getEventOverview: vi.fn(),
  getMyEvent: vi.fn(),
  getVenue: vi.fn(),
}));

vi.mock('../shared/organizerApi', () => ({ organizerApi: { getEventOverview } }));
vi.mock('../shared/catalogApi', () => ({ catalogApi: { getMyEvent, getVenue } }));
vi.mock('./EventWorkspace', () => ({
  default: ({ title, children }: { title: string; children: React.ReactNode }) => (
    <div>
      <h1>{title}</h1>
      {children}
    </div>
  ),
  WorkspaceState: ({
    loading,
    error,
    isEmpty,
    onRetry,
    children,
  }: {
    loading: boolean;
    error: string | null;
    isEmpty: boolean;
    onRetry?: () => void;
    children: React.ReactNode;
  }) =>
    loading ? (
      <p>Loading</p>
    ) : error ? (
      <button onClick={onRetry}>{error}</button>
    ) : isEmpty ? (
      <p>Empty</p>
    ) : (
      children
    ),
}));

const overview = {
  event: {
    id: 'event-1',
    title: 'Summer Music',
    status: 2,
    currency: 'VND',
    startAt: '2099-11-15T02:00:00Z',
    endAt: '2099-11-15T05:00:00Z',
    showCount: 1,
  },
  window: { from: null, toExclusive: null, timeZone: 'UTC' },
  ticketsIssued: 4,
  ticketsRevoked: 0,
  paidOrders: 3,
  grossRevenueMinor: 400_000,
  refundedRevenueMinor: 0,
  checkedIn: 0,
  currency: 'VND',
  netRevenueMinor: 400_000,
  byShow: [
    {
      showId: 'show-1',
      startAt: '2099-11-15T02:00:00Z',
      endAt: '2099-11-15T05:00:00Z',
      status: 0,
      ticketsIssued: 4,
      ticketsRevoked: 0,
      checkedIn: 0,
      paidOrders: 3,
      grossRevenueMinor: 400_000,
      refundedRevenueMinor: 0,
      netRevenueMinor: 400_000,
    },
  ],
  byTicketType: [
    {
      ticketTypeId: 'type-1',
      showId: 'show-1',
      ticketTypeName: 'Standard',
      ticketsIssued: 4,
      revenueMinor: 400_000,
    },
  ],
};

const event = {
  id: 'event-1',
  title: 'Summer Music',
  status: 2,
  currency: 'VND',
  startAt: overview.event.startAt,
  endAt: overview.event.endAt,
  mode: 0,
  organizerId: 'org-1',
  shows: [
    {
      id: 'show-1',
      eventId: 'event-1',
      startAt: overview.event.startAt,
      endAt: overview.event.endAt,
      status: 0,
      ticketTypes: [
        {
          id: 'type-1',
          showId: 'show-1',
          name: 'Standard',
          price: 100_000,
          capacity: 10,
          minPerOrder: 1,
          maxPerOrder: 4,
          saleStartAt: '2099-01-01T00:00:00Z',
          saleEndAt: '2099-11-14T00:00:00Z',
          status: 1,
        },
      ],
    },
  ],
};

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/org/org-1/events/event-1']}>
      <Routes>
        <Route path="/org/:orgId/events/:eventId" element={<EventOverviewPage />} />
      </Routes>
    </MemoryRouter>
  );
}

describe('EventOverviewPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    getEventOverview.mockResolvedValue(overview);
    getMyEvent.mockResolvedValue(event);
    getVenue.mockResolvedValue(null);
  });

  it('hides the one-show breakdown and avoids a pre-event zero check-in rate', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Tổng quan sự kiện' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Theo suất diễn' })).toBeNull();
    expect(screen.getByText('Chưa mở check-in')).toBeInTheDocument();
    expect(screen.queryByText(/0%/)).toBeNull();
  });

  it('shows the configured capacity alongside issued tickets and exposes the UTC toggle', async () => {
    renderPage();

    expect(await screen.findByText('4 / 10')).toBeInTheDocument();
    const utcToggle = screen.getByRole('button', { name: 'UTC' });
    expect(utcToggle).toHaveAttribute('aria-pressed', 'false');
    fireEvent.click(utcToggle);
    expect(utcToggle).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByText(/Chưa trừ phí nền tảng/)).toBeInTheDocument();
  });

  it('shows the show breakdown when the event has multiple shows', async () => {
    getEventOverview.mockResolvedValue({
      ...overview,
      event: { ...overview.event, showCount: 2 },
      byShow: [
        overview.byShow[0],
        { ...overview.byShow[0], showId: 'show-2', startAt: '2099-11-15T06:00:00Z' },
      ],
    });
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Theo suất diễn' })).toBeInTheDocument();
  });
});
