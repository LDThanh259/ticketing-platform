import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventReportsPage from './EventReportsPage';
import { ApiError } from '../shared/apiTypes';

const { getEventRevenueReport, apiFetch } = vi.hoisted(() => ({
  getEventRevenueReport: vi.fn(),
  apiFetch: vi.fn(),
}));
const granted = new Set<string>();

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => granted.has(key),
    logout: vi.fn(),
    session: { authenticated: true, subject: 'internal-user-id', userName: 'an@example.com' },
  }),
}));
vi.mock('../shared/organizerApi', () => ({ organizerApi: { getEventRevenueReport } }));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'An Nguyễn' }));

const report = {
  event: { id: 'e-1', title: 'Đêm nhạc', status: 2, currency: 'VND', startAt: '2099-01-01T00:00:00Z', endAt: '2099-01-02T00:00:00Z', showCount: 1 },
  window: { from: null, toExclusive: null },
  currency: 'VND',
  summary: { paidOrders: 3, ticketsIssued: 5, ticketsRevoked: 0, checkedIn: 2, grossRevenueMinor: 100000, refundedRevenueMinor: 0, netRevenueMinor: 100000, platformFeeMinor: 0, platformFeeRefundedMinor: 0, providerFeeMinor: null, providerFeeStatus: 'Unknown', organizerPayableMinor: null, payoutStatus: 'Unknown' },
  byShow: [],
  orders: { items: [], totalCount: 0, pageNumber: 1, pageSize: 20, totalPages: 0, hasNext: false, hasPrevious: false },
};

function renderPage(path = '/my-events/e-1/reports?tab=orders') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/my-events/:eventId/reports" element={<EventReportsPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('EventReportsPage ô tìm email theo quyền', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    granted.clear();
    granted.add('catalog.events.reports.read');
    getEventRevenueReport.mockResolvedValue(report);
  });

  it('ẩn ô tìm email khi thiếu quyền người tham dự và KHÔNG gửi q', async () => {
    renderPage();

    await screen.findByRole('heading', { name: 'Đơn hàng' });
    expect(screen.queryByPlaceholderText(/Tìm theo email người mua/)).toBeNull();
    // Quan trọng hơn cả việc ẩn: không gửi q thì không bao giờ ăn 403.
    expect(getEventRevenueReport.mock.calls[0][1].q).toBeUndefined();
  });

  it('renders unknown provider fees and historical payout as missing data, not zero', async () => {
    renderPage();

    await screen.findByRole('heading', { name: 'Đơn hàng' });

    expect(screen.getAllByText('Chưa có dữ liệu').length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText('Chưa đối soát')).toBeInTheDocument();
  });

  it('labels a non-confirmed order as payable by policy and keeps unknown provider fee blank', async () => {
    getEventRevenueReport.mockResolvedValue({
      ...report,
      orders: {
        ...report.orders,
        totalCount: 1,
        totalPages: 1,
        items: [{
          orderId: 'o-1', showId: 's-1', status: 'Paid', amountMinor: 100, currency: 'VND', ticketQuantity: 1,
          createdAt: '2026-10-01T00:00:00Z', paidAt: '2026-10-01T00:00:00Z', refundedAmountMinor: 0,
          ticketSubtotalMinor: 100, platformFeeMinor: 0, platformFeeRefundedMinor: 0, vatOnFeeMinor: 0,
          buyerTotalMinor: 100, providerFeeMinor: null, providerFeeStatus: 'Unknown', organizerPayableMinor: 100,
          payoutStatus: 'Calculated',
        }],
      },
    });
    renderPage();

    expect(await screen.findByText(/Phải trả theo chính sách/)).toBeInTheDocument();
    expect(screen.getAllByText('Chưa có dữ liệu').length).toBeGreaterThanOrEqual(1);
    expect(screen.queryByText('Đã thực nhận')).toBeNull();
  });

  it('hiện ô tìm email khi có quyền người tham dự', async () => {
    granted.add('catalog.events.attendees.read');
    renderPage();

    expect(await screen.findByPlaceholderText(/Tìm theo email người mua/)).toBeInTheDocument();
  });

  it('403 khi lọc không làm mất báo cáo đã tải', async () => {
    granted.add('catalog.events.attendees.read');
    // Lần đầu thành công (đã có dữ liệu), lần sau API từ chối bộ lọc.
    getEventRevenueReport
      .mockResolvedValueOnce(report)
      .mockRejectedValue(new ApiError(403, 'Forbidden'));
    renderPage();

    await screen.findByRole('link', { name: 'Đêm nhạc' });
    expect(getEventRevenueReport).toHaveBeenCalledTimes(1);
  });
});

describe('EventReportsPage theo design H', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    granted.clear();
    granted.add('catalog.events.reports.read');
    getEventRevenueReport.mockResolvedValue(report);
  });

  it('một trang: doanh thu, theo suất và đơn hàng cùng hiện, không có tab; check-in trỏ sang mục riêng', async () => {
    renderPage('/my-events/e-1/reports');

    expect(await screen.findByRole('heading', { name: 'Doanh thu' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Theo suất diễn' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Đơn hàng' })).toBeInTheDocument();
    expect(screen.queryByRole('tab')).toBeNull();
    expect(screen.getByRole('link', { name: /nằm ở mục Check-in & cổng/ })).toHaveAttribute('href', '/my-events/e-1/checkin');
  });
});
