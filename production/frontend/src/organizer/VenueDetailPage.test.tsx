import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import VenueDetailPage from './VenueDetailPage';
import { catalogApi, type VenueDto } from '../shared/catalogApi';
import { ApiError } from '../shared/apiTypes';

const { hasPermission } = vi.hoisted(() => ({
  hasPermission: vi.fn((_key: string) => true),
}));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission,
    session: { authenticated: true, subject: 'user-1', userName: 'org@example.com' },
  }),
}));

vi.mock('../shared/catalogApi', async () => {
  const actual = await vi.importActual<typeof import('../shared/catalogApi')>('../shared/catalogApi');
  return {
    ...actual,
    catalogApi: {
      ...actual.catalogApi,
      getMyVenues: vi.fn(),
      updateVenue: vi.fn(),
    },
  };
});

const mockToast = {
  success: vi.fn(),
  error: vi.fn(),
  info: vi.fn(),
  warning: vi.fn(),
};

vi.mock('../components/ui/Toast', () => ({
  useToast: () => mockToast,
}));

const sampleVenue: VenueDto = {
  id: 'venue-1',
  name: 'Nhà thi đấu Quân khu 7',
  province: 'TP. Hồ Chí Minh',
  district: 'Phú Nhuận',
  ward: 'Phường 2',
  addressDetail: '202 Hoàng Văn Thụ',
};

function NavigationTarget() {
  const location = useLocation();
  return <p data-testid="navigation-target">{location.pathname}</p>;
}

function renderVenueDetailPage(venueId = 'venue-1') {
  return render(
    <MemoryRouter initialEntries={[`/my-events/venues/${venueId}`]}>
      <Routes>
        <Route path="/my-events/venues/:venueId" element={<VenueDetailPage />} />
        <Route path="/my-events/venues" element={<div>Venues List Page</div>} />
        <Route path="/my-events/venues/:venueId/map" element={<div>Venue Map Page</div>} />
        <Route path="*" element={<NavigationTarget />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('VenueDetailPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    hasPermission.mockReturnValue(true);
    vi.mocked(catalogApi.getMyVenues).mockResolvedValue([sampleVenue]);
  });

  it.each([
    ['Tổng quan', '/my-events/overview'],
    ['Đơn hàng', '/my-events/orders'],
    ['Tra cứu vé', '/my-events/tickets'],
    ['Thành viên & quyền', '/my-events/members'],
  ])('navigates to %s from the venue menu', async (label, path) => {
    renderVenueDetailPage();
    await waitFor(() => expect(catalogApi.getMyVenues).toHaveBeenCalled());
    fireEvent.click(screen.getByRole('button', { name: label }));
    expect(await screen.findByTestId('navigation-target')).toHaveTextContent(path);
  });

  it('verifies organizer scope and renders 403 when venue is not owned by organizer', async () => {
    vi.mocked(catalogApi.getMyVenues).mockResolvedValue([
      { id: 'other-venue', name: 'Other Venue' },
    ]);

    renderVenueDetailPage('venue-1');

    expect(await screen.findByText('Bạn không có quyền quản lý địa điểm này.')).toBeInTheDocument();
    expect(screen.getByText('Địa điểm này không thuộc phạm vi quản lý của tổ chức hiện tại.')).toBeInTheDocument();
    expect(screen.queryByLabelText(/Tên địa điểm/)).not.toBeInTheDocument();
  });

  it('loads venue details and renders form when scope check passes', async () => {
    renderVenueDetailPage('venue-1');

    expect(await screen.findByDisplayValue('Nhà thi đấu Quân khu 7')).toBeInTheDocument();
    expect(screen.getByDisplayValue('TP. Hồ Chí Minh')).toBeInTheDocument();
    expect(screen.getByDisplayValue('Phú Nhuận')).toBeInTheDocument();
    expect(screen.getByDisplayValue('Phường 2')).toBeInTheDocument();
    expect(screen.getByDisplayValue('202 Hoàng Văn Thụ')).toBeInTheDocument();

    // Warning banner for shared venue
    expect(screen.getByText(/Lưu ý khi cập nhật địa điểm dùng chung/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Mở sơ đồ mẫu/ })).toBeInTheDocument();
  });

  it('updates venue details successfully', async () => {
    const updatedVenue: VenueDto = {
      ...sampleVenue,
      name: 'Nhà thi đấu Quân khu 7 (Đã sửa)',
      addressDetail: '202A Hoàng Văn Thụ',
    };
    vi.mocked(catalogApi.updateVenue).mockResolvedValue(updatedVenue);

    renderVenueDetailPage('venue-1');
    await screen.findByDisplayValue('Nhà thi đấu Quân khu 7');

    const nameInput = screen.getByDisplayValue('Nhà thi đấu Quân khu 7');
    fireEvent.change(nameInput, { target: { value: 'Nhà thi đấu Quân khu 7 (Đã sửa)' } });

    const addressInput = screen.getByDisplayValue('202 Hoàng Văn Thụ');
    fireEvent.change(addressInput, { target: { value: '202A Hoàng Văn Thụ' } });

    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));

    await waitFor(() => {
      expect(catalogApi.updateVenue).toHaveBeenCalledWith('venue-1', {
        name: 'Nhà thi đấu Quân khu 7 (Đã sửa)',
        province: 'TP. Hồ Chí Minh',
        district: 'Phú Nhuận',
        ward: 'Phường 2',
        addressDetail: '202A Hoàng Văn Thụ',
        timeZone: 'Asia/Ho_Chi_Minh',
      });
    });

    await waitFor(() => {
      expect(mockToast.success).toHaveBeenCalledWith('Đã cập nhật thông tin địa điểm.');
    });
  });

  it('handles 409 conflict and shows lock reason when venue cannot be updated', async () => {
    vi.mocked(catalogApi.updateVenue).mockRejectedValueOnce(
      new ApiError(409, 'Venue is locked by active events', {
        code: 4003,
        detail: 'Địa điểm đang có sự kiện bán vé đang diễn ra.',
        title: 'Conflict',
      }),
    );

    renderVenueDetailPage('venue-1');
    await screen.findByDisplayValue('Nhà thi đấu Quân khu 7');

    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));

    expect(await screen.findByText('Địa điểm bị khóa chỉnh sửa thông tin')).toBeInTheDocument();
    expect(screen.getByText('Địa điểm đang có sự kiện bán vé đang diễn ra.')).toBeInTheDocument();
  });

  it('navigates to venue template map when clicking Mở sơ đồ mẫu', async () => {
    renderVenueDetailPage('venue-1');
    await screen.findByDisplayValue('Nhà thi đấu Quân khu 7');

    fireEvent.click(screen.getByRole('button', { name: /Mở sơ đồ mẫu/ }));

    expect(await screen.findByText('Venue Map Page')).toBeInTheDocument();
  });

  it('ignores stale response from previous organization when organization changes while loading', async () => {
    let resolveFirst!: (value: VenueDto[]) => void;
    const firstPromise = new Promise<VenueDto[]>((resolve) => {
      resolveFirst = resolve;
    });

    vi.mocked(catalogApi.getMyVenues)
      .mockReturnValueOnce(firstPromise)
      .mockResolvedValueOnce([{ id: 'other-venue', name: 'Other Venue' }]);

    renderVenueDetailPage('venue-1');

    window.dispatchEvent(new Event('ticketing:organization-changed'));
    expect(await screen.findByText('Bạn không có quyền quản lý địa điểm này.')).toBeInTheDocument();

    resolveFirst([sampleVenue]);
    await waitFor(() => {
      expect(screen.getByText('Bạn không có quyền quản lý địa điểm này.')).toBeInTheDocument();
    });
    expect(screen.queryByDisplayValue('Nhà thi đấu Quân khu 7')).not.toBeInTheDocument();
  });
});
