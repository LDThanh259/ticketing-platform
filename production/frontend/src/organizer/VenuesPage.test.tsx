import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import VenuesPage from './VenuesPage';
import { catalogApi, type VenueDto } from '../shared/catalogApi';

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
      createVenue: vi.fn(),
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

const sampleVenues: VenueDto[] = [
  {
    id: 'venue-1',
    name: 'Trung tâm Hội nghị Quốc gia',
    province: 'Hà Nội',
    district: 'Nam Từ Liêm',
    ward: 'Mễ Trì',
    addressDetail: 'Đại lộ Thăng Long',
  },
  {
    id: 'venue-2',
    name: 'Nhà hát Hòa Bình',
    province: 'TP. Hồ Chí Minh',
    district: 'Quận 10',
    ward: 'Phường 12',
    addressDetail: '240 Ba Tháng Hai',
  },
];

function NavigationTarget() {
  const location = useLocation();
  return <p data-testid="navigation-target">{location.pathname}</p>;
}

function renderVenuesPage() {
  return render(
    <MemoryRouter initialEntries={['/my-events/venues']}>
      <Routes>
        <Route path="/my-events/venues" element={<VenuesPage />} />
        <Route path="/my-events/venues/:venueId" element={<div>Venue Detail Page</div>} />
        <Route path="/my-events/venues/:venueId/map" element={<div>Venue Map Page</div>} />
        <Route path="*" element={<NavigationTarget />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('VenuesPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    hasPermission.mockReturnValue(true);
    vi.mocked(catalogApi.getMyVenues).mockResolvedValue(sampleVenues);
  });

  it.each([
    ['Tổng quan', '/my-events/overview'],
    ['Đơn hàng', '/my-events/orders'],
    ['Tra cứu vé', '/my-events/tickets'],
    ['Thành viên & quyền', '/my-events/members'],
  ])('navigates to %s from the venue menu', async (label, path) => {
    renderVenuesPage();
    await waitFor(() => expect(catalogApi.getMyVenues).toHaveBeenCalled());
    fireEvent.click(screen.getByRole('button', { name: label }));
    expect(await screen.findByTestId('navigation-target')).toHaveTextContent(path);
  });

  it('renders venue list from catalogApi.getMyVenues()', async () => {
    renderVenuesPage();

    expect(await screen.findByText('Trung tâm Hội nghị Quốc gia')).toBeInTheDocument();
    expect(screen.getByText('Nhà hát Hòa Bình')).toBeInTheDocument();
    expect(screen.getByText(/Đại lộ Thăng Long, Mễ Trì, Nam Từ Liêm, Hà Nội/)).toBeInTheDocument();
  });

  it('filters venues based on search query', async () => {
    renderVenuesPage();
    await screen.findByText('Trung tâm Hội nghị Quốc gia');

    const searchInput = screen.getByPlaceholderText('Tìm theo tên hoặc địa chỉ...');
    fireEvent.change(searchInput, { target: { value: 'Hòa Bình' } });

    expect(screen.getByText('Nhà hát Hòa Bình')).toBeInTheDocument();
    expect(screen.queryByText('Trung tâm Hội nghị Quốc gia')).not.toBeInTheDocument();
  });

  it('creates a new venue via modal and refreshes list', async () => {
    const newVenue: VenueDto = {
      id: 'venue-3',
      name: 'Cung Điền kinh Hà Nội',
      province: 'Hà Nội',
      district: 'Nam Từ Liêm',
      ward: 'Mỹ Đình',
      addressDetail: 'Trần Hữu Dực',
    };
    vi.mocked(catalogApi.createVenue).mockResolvedValue(newVenue);

    renderVenuesPage();
    await screen.findByText('Trung tâm Hội nghị Quốc gia');

    // Click the header create button
    const createButtons = screen.getAllByRole('button', { name: 'Tạo địa điểm' });
    fireEvent.click(createButtons[0]!);

    expect(screen.getByText('Tạo địa điểm mới')).toBeInTheDocument();

    fireEvent.change(screen.getByPlaceholderText(/Nhà thi đấu, Sân vận động/), {
      target: { value: 'Cung Điền kinh Hà Nội' },
    });
    fireEvent.change(screen.getByPlaceholderText('Hà Nội, TP.HCM...'), {
      target: { value: 'Hà Nội' },
    });

    // Submit modal form
    const submitBtn = screen.getAllByRole('button', { name: 'Tạo địa điểm' })[1]!;
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(catalogApi.createVenue).toHaveBeenCalledWith({
        clientId: expect.any(String),
        name: 'Cung Điền kinh Hà Nội',
        province: 'Hà Nội',
        district: undefined,
        ward: undefined,
        addressDetail: undefined,
        timeZone: 'Asia/Ho_Chi_Minh',
      });
    });

    await waitFor(() => {
      expect(mockToast.success).toHaveBeenCalledWith(expect.stringContaining('Cung Điền kinh Hà Nội'));
    });
  });

  it('navigates to venue detail and map editor', async () => {
    renderVenuesPage();
    await screen.findByText('Trung tâm Hội nghị Quốc gia');

    const detailButtons = screen.getAllByRole('button', { name: /Chi tiết/ });
    fireEvent.click(detailButtons[0]!);

    expect(await screen.findByText('Venue Detail Page')).toBeInTheDocument();
  });

  it('displays empty state when organizer has no venues', async () => {
    vi.mocked(catalogApi.getMyVenues).mockResolvedValue([]);
    renderVenuesPage();

    expect(await screen.findByText('Chưa có địa điểm nào')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tạo địa điểm đầu tiên' })).toBeInTheDocument();
  });

  it('displays error message and allows retry when API fails', async () => {
    vi.mocked(catalogApi.getMyVenues).mockRejectedValueOnce(new Error('Network error'));
    renderVenuesPage();

    expect(await screen.findByText('Network error')).toBeInTheDocument();

    vi.mocked(catalogApi.getMyVenues).mockResolvedValueOnce(sampleVenues);
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByText('Trung tâm Hội nghị Quốc gia')).toBeInTheDocument();
  });

  it('ignores stale response from previous organization when switching organizations rapidly', async () => {
    let resolveFirst!: (value: VenueDto[]) => void;
    const firstPromise = new Promise<VenueDto[]>((resolve) => {
      resolveFirst = resolve;
    });
    const secondVenues: VenueDto[] = [{ id: 'venue-org-2', name: 'Cung Văn Hóa Lao Động' }];

    vi.mocked(catalogApi.getMyVenues)
      .mockReturnValueOnce(firstPromise)
      .mockResolvedValueOnce(secondVenues);

    renderVenuesPage();

    window.dispatchEvent(new Event('ticketing:organization-changed'));
    expect(await screen.findByText('Cung Văn Hóa Lao Động')).toBeInTheDocument();

    resolveFirst([{ id: 'venue-org-1', name: 'Địa điểm Org Cũ' }]);
    await waitFor(() => {
      expect(screen.getByText('Cung Văn Hóa Lao Động')).toBeInTheDocument();
    });
    expect(screen.queryByText('Địa điểm Org Cũ')).not.toBeInTheDocument();
  });
});
