import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventOverviewPage from './EventOverviewPage';
import { calendarDateInZone } from '../shared/eventTime';

const {
  getEventOverview,
  getEventInventory,
  getEventSalesTimeseries,
  getRecentEventOrders,
  getEventCheckInOperations,
  getEventReadiness,
  getMyEvent,
  getVenue,
} = vi.hoisted(() => ({
  getEventOverview: vi.fn(),
  getEventInventory: vi.fn(),
  getEventSalesTimeseries: vi.fn(),
  getRecentEventOrders: vi.fn(),
  getEventCheckInOperations: vi.fn(),
  getEventReadiness: vi.fn(),
  getMyEvent: vi.fn(),
  getVenue: vi.fn(),
}));

vi.mock('../shared/organizerApi', () => ({ organizerApi: {
  getEventOverview,
  getEventInventory,
  getEventSalesTimeseries,
  getRecentEventOrders,
  getEventCheckInOperations,
  getEventReadiness,
} }));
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
        <Route path="/org/:orgId/events/:eventId/checkin" element={<p>checkin route</p>} />
      </Routes>
    </MemoryRouter>
  );
}

describe('EventOverviewPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    getEventOverview.mockResolvedValue(overview);
    getEventInventory.mockResolvedValue({
      event: overview.event,
      capturedAtUtc: '2099-10-15T00:00:00Z',
      ticketTypes: [{
        showId: 'show-1', showStartAt: overview.event.startAt, ticketTypeId: 'type-1',
        ticketTypeName: 'Standard', price: 100_000, currency: 'VND', configuredCapacity: 10,
        inventoryProvisioned: true, sellableCapacity: 10, inventorySold: 4, held: 2, available: 4,
        blocked: 0, saleStartAt: '2099-01-01T00:00:00Z', saleEndAt: '2099-11-14T00:00:00Z', status: 1,
      }],
    });
    getEventSalesTimeseries.mockResolvedValue({ window: overview.window, currency: 'VND', bucket: 'day', days: [] });
    getRecentEventOrders.mockResolvedValue({ orders: [], limit: 5, buyerEmailIsFull: false });
    getEventCheckInOperations.mockResolvedValue({
      capturedAtUtc: '2099-10-15T00:00:00Z', configuredGateCount: 0, activeGateCount: 0,
      assignedStaffCount: 0, failedScansLast7Days: 0, duplicateScansLast7Days: 0,
      scanAttemptRetentionDays: 7, byGate: [], byHourLast24Hours: [],
    });
    getEventReadiness.mockRejectedValue(new Error('not available'));
    getMyEvent.mockResolvedValue(event);
    getVenue.mockResolvedValue(null);
  });

  it('hides the one-show breakdown and shows no check-in rate on the overview', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Doanh thu gộp' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Theo suất diễn' })).toBeNull();
    // Design C: chỉ bốn ô số; số liệu check-in nằm ở mục Check-in & cổng.
    expect(screen.queryByRole('heading', { name: 'Check-in' })).toBeNull();
    expect(screen.queryByText(/0%/)).toBeNull();
  });

  it('shows the server readiness checklist with a fix action for each missing item', async () => {
    getEventReadiness.mockResolvedValue({
      eventId: 'event-1', startAt: '2099-11-15T12:00:00Z', doneCount: 2,
      items: [
        { key: 'published', done: true }, { key: 'ticketsOnSale', done: true, count: 1 },
        { key: 'seatMap', done: false, count: 1, total: 2 }, { key: 'gates', done: false, count: 0 },
      ],
    });
    renderPage();

    const panel = await screen.findByRole('region', { name: 'Sẵn sàng cho ngày diễn' });
    expect(panel).toHaveTextContent('2/4 mục đã xong');
    expect(panel).toHaveTextContent('1/2');
    expect(screen.queryByRole('button', { name: 'Xử lý: Sự kiện đã công khai' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Xử lý: Đã cấu hình cổng check-in' }));
    expect(await screen.findByText('checkin route')).toBeInTheDocument();
    // Không lặp lại cảnh báo thiếu cổng/nhân viên khi checklist đã có.
    expect(screen.queryByText(/chưa đủ cổng và nhân viên/)).toBeNull();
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

  it('renders available inventory and recent orders without exposing a technical order ID', async () => {
    getRecentEventOrders.mockResolvedValue({
      orders: [{
        showId: 'show-1', showStartAt: overview.event.startAt, status: 'Paid', amountMinor: 100_000,
        currency: 'VND', ticketQuantity: 1, createdAt: '2099-10-14T00:00:00Z', paidAt: '2099-10-14T00:01:00Z',
        buyerEmail: 'a***@example.com', paymentProvider: 'VNPay',
      }], limit: 5, buyerEmailIsFull: false,
    });
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Xu hướng bán vé' })).toBeInTheDocument();
    expect(screen.getByText('a***@example.com')).toBeInTheDocument();
    expect(screen.getByText(/VNPay/)).toBeInTheDocument();
    expect(screen.getAllByText('2').length).toBeGreaterThan(0);
    expect(screen.queryByText(/order-[0-9a-f-]+/i)).toBeNull();
  });
  it('đặt điểm doanh thu vào đúng ngày theo múi giờ của timeseries', async () => {
    // Backend trả nửa đêm giờ VN quy về UTC: hôm nay giờ VN là 17:00Z của hôm trước theo UTC.
    const todayKey = calendarDateInZone(new Date(), 'Asia/Ho_Chi_Minh');
    const [year, month, day] = todayKey.split('-').map(Number);
    const midnightVnUtc = new Date(Date.UTC(year, month - 1, day) - 7 * 3_600_000).toISOString();
    getEventSalesTimeseries.mockResolvedValue({
      window: { from: null, toExclusive: null, timeZone: 'Asia/Ho_Chi_Minh' }, currency: 'VND', bucket: 'day',
      days: [{ dateUtc: midnightVnUtc, paidOrders: 3, ticketsSold: 5, grossRevenueMinor: 0 }],
    });
    renderPage();

    const label = `${String(day).padStart(2, '0')}/${String(month).padStart(2, '0')}`;
    const headers = await screen.findAllByRole('rowheader', { name: label });
    const row = headers[headers.length - 1].closest('tr')!;
    expect(row).toHaveTextContent(`${label}35`);
  });
});
