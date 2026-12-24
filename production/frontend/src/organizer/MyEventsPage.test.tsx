import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import MyEventsPage from './MyEventsPage';
import { eventsListPath } from './eventsListReturn';
import { setCurrentOrganizationId } from '../shared/organizationContext';
import { ToastProvider } from '../components/ui/Toast';
import { ApiError } from '../shared/apiTypes';

const { getMyEventsPaged, getVenue, getMyVenues, cancelEvent, apiFetch } = vi.hoisted(() => ({
  getMyEventsPaged: vi.fn(),
  getMyVenues: vi.fn(),
  getVenue: vi.fn(),
  cancelEvent: vi.fn(),
  apiFetch: vi.fn(),
}));
const permissions = { events: new Set<string>(), attendees: true, reports: true };

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => {
      if (key === 'catalog.events.attendees.read') return permissions.attendees;
      if (key === 'catalog.events.reports.read') return permissions.reports;
      return permissions.events.has(key);
    },
    logout: vi.fn(),
    session: { authenticated: true, subject: 'internal-user-id', userName: 'an@example.com' },
  }),
}));
vi.mock('../shared/catalogApi', () => ({ catalogApi: { getMyEventsPaged, getVenue, getMyVenues, cancelEvent } }));
vi.mock('./useAccountDisplayName', () => ({
  useAccountDisplayName: () => 'An Nguyễn',
  ACCOUNT_FALLBACK_LABEL: 'Tài khoản',
}));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../auth/accountApi', () => ({ getAccountProfile: vi.fn() }));

const event = {
  id: 'event-1', organizerId: 'internal-user-id', title: 'Đêm nhạc', mode: 1, status: 2,
  startAt: '2099-10-01T10:00:00Z', endAt: '2099-10-01T12:00:00Z', shows: [],
};

const pendingEvent = { ...event, id: 'event-2', title: 'Hội thảo', status: 1 };

let currentPath = '';

function LocationProbe() {
  currentPath = useLocation().pathname + useLocation().search;
  return null;
}

function renderPage(path = '/my-events') {
  return render(
    <ToastProvider>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/my-events" element={<><MyEventsPage /><LocationProbe /></>} />
          <Route path="/my-events/:eventId" element={<LocationProbe />} />
          <Route path="/my-events/:eventId/attendees" element={<LocationProbe />} />
          <Route path="/my-events/:eventId/reports" element={<LocationProbe />} />
          <Route path="/my-events/:eventId/map" element={<LocationProbe />} />
          <Route path="/edit/:id" element={<LocationProbe />} />
          <Route path="*" element={<LocationProbe />} />
        </Routes>
      </MemoryRouter>
    </ToastProvider>,
  );
}

describe('MyEventsPage quick actions', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    permissions.events = new Set(['catalog.events.read.own', 'catalog.events.update']);
    permissions.attendees = true;
    permissions.reports = true;
    currentPath = '';
    setCurrentOrganizationId('org-a');
    apiFetch.mockResolvedValue([]);
    getMyEventsPaged.mockResolvedValue({
      items: [event], totalCount: 1, pageNumber: 1, pageSize: 5,
      totalPages: 1, hasNext: false, hasPrevious: false,
    });
  });

  it('shows the server total instead of the length of the current page', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [event], totalCount: 37, pageNumber: 1, pageSize: 5,
      totalPages: 8, hasNext: true, hasPrevious: false,
    });
    renderPage();

    await waitFor(() => expect(screen.getByText('37 sự kiện')).toBeInTheDocument());
    expect(screen.getByRole('button', { name: 'Trang sau' })).toBeEnabled();
  });

  it('shows server facet counts on tabs and per-event sales from the metrics endpoint', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [event], totalCount: 1, pageNumber: 1, pageSize: 5, totalPages: 1, hasNext: false, hasPrevious: false,
      facets: { all: 9, upcoming: 4, past: 2, pending: 1, draft: 1, cancelled: 1 },
    });
    apiFetch.mockImplementation((url: string) => Promise.resolve(url.includes('/mine/metrics')
      ? [{ eventId: 'event-1', ticketsIssued: 120, capacity: 200, netRevenueMinor: 12_000_000, currency: 'VND' }]
      : []));
    renderPage();

    expect(await screen.findByRole('button', { name: 'Tất cả 9' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Đã hủy 1' })).toBeInTheDocument();
    expect(getMyEventsPaged).toHaveBeenLastCalledWith(expect.objectContaining({ includeFacets: true }));
    expect(await screen.findByText('120')).toBeInTheDocument();
    expect(screen.getByText('/ 200')).toBeInTheDocument();
    expect(apiFetch).toHaveBeenCalledWith(expect.stringContaining('/mine/metrics?ids=event-1'), expect.anything());
  });

  it('does not request sales metrics without the reports permission', async () => {
    permissions.reports = false;
    renderPage();
    await waitFor(() => expect(screen.getByRole('heading', { name: 'Đêm nhạc' })).toBeInTheDocument());
    expect(apiFetch).not.toHaveBeenCalledWith(expect.stringContaining('/mine/metrics'), expect.anything());
    expect(screen.getByLabelText('Chưa có số liệu bán')).toBeInTheDocument();
  });

  it('shows the cancellation impact and cancels with the previewed version', async () => {
    permissions.events.add('catalog.events.cancel');
    const preview = { eventId: 'event-1', status: 2, canCancel: true, version: '2026-12-24T10:00:00.123456Z', paidOrders: 3,
      ticketsIssued: 7, pendingPaymentOrders: 1, refundTotalMinor: 1_500_000, currency: 'VND', refundablePayments: 3 };
    apiFetch.mockImplementation((url: string) => Promise.resolve(url.includes('/cancel-preview') ? preview : []));
    cancelEvent.mockResolvedValue({});
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Thao tác khác cho Đêm nhạc' }));
    fireEvent.click(screen.getByRole('menuitem', { name: /Hủy sự kiện/ }));

    const impact = await screen.findByRole('region', { name: 'Tác động khi hủy' });
    await waitFor(() => expect(impact).toHaveTextContent('Đơn đã thanh toán3'));
    expect(impact).toHaveTextContent('Vé đã phát hành7');
    expect(impact).toHaveTextContent(/1\.500\.000/);
    expect(impact).toHaveTextContent('1 đơn đang chờ thanh toán');

    fireEvent.change(screen.getByLabelText('Lý do hủy'), { target: { value: 'Nghệ sĩ ốm' } });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Gửi email báo hủy cho người mua' }));
    fireEvent.click(screen.getByRole('button', { name: 'Hủy sự kiện' }));

    await waitFor(() => expect(cancelEvent).toHaveBeenCalledWith('event-1', 'Nghệ sĩ ốm',
      { notifyBuyers: false, expectedUpdatedAt: preview.version }));
  });

  it('reloads the preview instead of cancelling when the event changed meanwhile', async () => {
    permissions.events.add('catalog.events.cancel');
    let previews = 0;
    apiFetch.mockImplementation((url: string) => {
      if (!url.includes('/cancel-preview')) return Promise.resolve([]);
      previews += 1;
      return Promise.resolve({ eventId: 'event-1', status: 2, canCancel: true, version: `v${previews}`, paidOrders: previews,
        ticketsIssued: 0, pendingPaymentOrders: 0, refundTotalMinor: 0, currency: 'VND', refundablePayments: 0 });
    });
    cancelEvent.mockRejectedValue(new ApiError(409, 'Event changed'));
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Thao tác khác cho Đêm nhạc' }));
    fireEvent.click(screen.getByRole('menuitem', { name: /Hủy sự kiện/ }));
    await screen.findByText('Đơn đã thanh toán');
    fireEvent.change(screen.getByLabelText('Lý do hủy'), { target: { value: 'Đổi lịch diễn' } });
    fireEvent.click(screen.getByRole('button', { name: 'Hủy sự kiện' }));

    expect(await screen.findByText(/Sự kiện vừa thay đổi/)).toBeInTheDocument();
    await waitFor(() => expect(previews).toBe(2));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
  });

  it('resets to page 1 when the tab changes', async () => {
    renderPage();
    await waitFor(() => expect(getMyEventsPaged).toHaveBeenCalled());

    fireEvent.click(screen.getByRole('button', { name: 'Đã hủy' }));

    await waitFor(() =>
      expect(getMyEventsPaged).toHaveBeenLastCalledWith(
        expect.objectContaining({ status: 'cancelled', page: 1 }),
      ));
  });

  it('giữ bộ lọc trên URL và nhớ để quay lại từ một sự kiện', async () => {
    renderPage('/my-events?tab=draft&q=nh%E1%BA%A1c');
    await waitFor(() => expect(getMyEventsPaged).toHaveBeenLastCalledWith(
      expect.objectContaining({ status: 'draft', q: 'nhạc', page: 1 }),
    ));

    fireEvent.click(screen.getByRole('button', { name: 'Đã hủy' }));

    await waitFor(() => expect(currentPath).toBe('/my-events?tab=cancelled&q=nh%E1%BA%A1c'));
    expect(eventsListPath()).toBe('/my-events?tab=cancelled&q=nh%E1%BA%A1c');
  });

  it('có tab Đang mở bán và Đang diễn, đếm theo facet của server', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [event], totalCount: 1, pageNumber: 1, pageSize: 5, totalPages: 1, hasNext: false, hasPrevious: false,
      facets: { all: 9, upcoming: 4, onSale: 3, live: 1, past: 2, pending: 1, draft: 1, cancelled: 1 },
    });
    renderPage();
    expect(await screen.findByRole('button', { name: /Đang mở bán\s*3/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Đang diễn\s*1/ }));
    await waitFor(() => expect(getMyEventsPaged).toHaveBeenLastCalledWith(
      expect.objectContaining({ status: 'live', page: 1 }),
    ));
  });

  it('lọc theo thời gian, địa điểm và sắp xếp gửi lên server và giữ trên URL', async () => {
    getMyVenues.mockResolvedValue([{ id: 'v-1', name: 'Nhà hát Hòa Bình' }]);
    renderPage();
    await waitFor(() => expect(getMyEventsPaged).toHaveBeenCalled());

    fireEvent.change(screen.getByLabelText('Lọc theo thời gian diễn'), { target: { value: 'next7' } });
    fireEvent.change(await screen.findByLabelText('Lọc theo địa điểm'), { target: { value: 'v-1' } });
    fireEvent.change(screen.getByLabelText('Sắp xếp sự kiện'), { target: { value: 'start_asc' } });

    await waitFor(() => expect(getMyEventsPaged).toHaveBeenLastCalledWith(
      expect.objectContaining({ venueId: 'v-1', sort: 'start_asc', from: expect.any(String), to: expect.any(String), page: 1 }),
    ));
    expect(currentPath).toBe('/my-events?time=next7&venue=v-1&sort=start_asc');
  });

  it('exposes a cancelled tab — a cancelled event is not "past"', async () => {
    renderPage();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đã hủy' })).toBeInTheDocument());
    expect(screen.queryByRole('button', { name: /Đã qua$/ })).not.toBeNull();
  });

  it('bấm tên sự kiện mở sự kiện; không còn nút tắt sang trang cấp tổ chức', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('link', { name: 'Đêm nhạc' }));
    await waitFor(() => expect(currentPath).toBe('/my-events/event-1'));
    for (const label of ['Tổng quan', 'Tra cứu vé', 'Đơn hàng']) {
      expect(screen.queryByRole('button', { name: label })).toBeNull();
    }
  });

  it('menu ⋮ có Sơ đồ chỗ ngồi cho sự kiện tại địa điểm', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [{ ...event, mode: 0 }], totalCount: 1, pageNumber: 1, pageSize: 5,
      totalPages: 1, hasNext: false, hasPrevious: false,
    });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Thao tác khác cho Đêm nhạc' }));
    fireEvent.click(screen.getByRole('menuitem', { name: 'Sơ đồ chỗ ngồi' }));
    await waitFor(() => expect(currentPath).toBe('/my-events/event-1/map'));
  });

  // Sự kiện đã phát hành mở wizard ra chỉ là form khoá toàn bộ, nên không hiện nút.
  it('hides "Chỉnh sửa" for a published (upcoming) event', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Thao tác khác cho Đêm nhạc' }));
    expect(screen.queryByRole('menuitem', { name: 'Chỉnh sửa sự kiện' })).not.toBeInTheDocument();
  });

  it.each([
    ['draft', 0],
    ['pending', 1],
  ])('keeps "Chỉnh sửa" for a %s event (status %i)', async (_label, status) => {
    getMyEventsPaged.mockResolvedValue({
      items: [{ ...event, status }], totalCount: 1, pageNumber: 1, pageSize: 5,
      totalPages: 1, hasNext: false, hasPrevious: false,
    });
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: 'Thao tác khác cho Đêm nhạc' }));
    fireEvent.click(screen.getByRole('menuitem', { name: 'Chỉnh sửa sự kiện' }));

    await waitFor(() => expect(currentPath).toBe('/edit/event-1'));
  });

  it('không hiện cảnh báo duyệt khi trang hiện tại không có sự kiện chờ duyệt', async () => {
    // Tab "Sắp tới" không bao giờ chứa sự kiện PendingReview. Cảnh báo vô điều kiện ở đây
    // khiến người dùng tưởng mình đang bị chặn một cách vô lý.
    renderPage();

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Đêm nhạc' })).toBeInTheDocument());
    expect(screen.queryByText(/đang chờ duyệt/i)).toBeNull();
  });

  it('cảnh báo duyệt nói rõ áp dụng cho bao nhiêu sự kiện trong danh sách', async () => {
    getMyEventsPaged.mockResolvedValue({
      items: [event, pendingEvent], totalCount: 2, pageNumber: 1, pageSize: 5,
      totalPages: 1, hasNext: false, hasPrevious: false,
    });
    renderPage();

    const banner = await screen.findByText(/1 sự kiện trong danh sách này đang chờ duyệt/);
    expect(banner).toBeInTheDocument();
    // Phải đếm đúng số dòng pending, không phải "có sự kiện pending nào đó".
    expect(screen.queryByText(/2 sự kiện.*đang chờ duyệt/)).toBeNull();
  });

  it('không có nút Tìm kiếm chết — lọc chạy ngay khi gõ', async () => {
    renderPage();
    await waitFor(() => expect(screen.getByRole('heading', { name: 'Đêm nhạc' })).toBeInTheDocument());

    // Nút submit chỉ preventDefault là nút bấm không phản hồi. Vì lọc là sống, nút là thừa.
    expect(screen.queryByRole('button', { name: /^Tìm kiếm$/ })).toBeNull();
    expect(screen.getByPlaceholderText(/lọc ngay khi bạn nhập/i)).toBeInTheDocument();
  });

  it('hides actions the user has no permission for instead of rendering dead buttons', async () => {
    permissions.attendees = false;
    permissions.reports = false;
    renderPage();

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Đêm nhạc' })).toBeInTheDocument());
    expect(screen.queryByRole('button', { name: /Tra cứu vé/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Tổng quan/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Đơn hàng/ })).toBeNull();
    // Không được xem mục nào của sự kiện thì tên không là liên kết vào ngõ cụt.
    expect(screen.queryByRole('link', { name: 'Đêm nhạc' })).toBeNull();
  });
});
