import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import OrganizerGatesPage from './OrganizerGatesPage';
import { ApiError } from '../shared/apiTypes';

const { admissionApi, getEventCheckInOperations, apiFetch, getMyEvent } = vi.hoisted(() => ({
  admissionApi: {
    getEventShows: vi.fn(),
    getActiveStaff: vi.fn(),
    getGates: vi.fn(),
    getAssignments: vi.fn(),
    setGateActive: vi.fn(),
    createGate: vi.fn(),
    grantAssignment: vi.fn(),
    revokeAssignment: vi.fn(),
  },
  getEventCheckInOperations: vi.fn(),
  apiFetch: vi.fn(),
  getMyEvent: vi.fn(),
}));
const granted = new Set<string>();

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => granted.has(key),
    logout: vi.fn(),
    session: { authenticated: true, subject: 'u1', userName: 'an@example.com' },
  }),
}));
vi.mock('../shared/admissionApi', () => ({ admissionApi }));
vi.mock('../shared/organizerApi', () => ({ organizerApi: { getEventCheckInOperations } }));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../shared/catalogApi', () => ({ catalogApi: { getMyEvent } }));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'An Nguyễn' }));

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/my-events/e-1/checkin']}>
      <Routes>
        <Route path="/my-events/:eventId/checkin" element={<OrganizerGatesPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('OrganizerGatesPage theo design E', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    granted.clear();
    granted.add('admission.assignment.manage');
    // Mặc định flag tắt: GET /{eventId}/staff trả 404, trang dùng thành viên BTC như cũ.
    apiFetch.mockImplementation((url: string) => url.endsWith('/staff') ? Promise.reject(new ApiError(404, 'disabled')) : Promise.resolve([]));
    admissionApi.getEventShows.mockResolvedValue({ eventId: 'e-1', eventTitle: 'Đêm nhạc', items: [{ showId: 's-1', startAt: '2099-01-01T13:00:00Z', endAt: '2099-01-01T16:00:00Z', status: 0 }] });
    admissionApi.getActiveStaff.mockResolvedValue([{ userId: 'u2', displayName: 'Trần Minh' }]);
    admissionApi.getGates.mockResolvedValue([
      { id: 'g1', showId: 's-1', code: 'A1', name: 'Cổng chính', status: 'Active' },
      { id: 'g2', showId: 's-1', code: 'V1', name: 'Cổng VIP', status: 'Inactive' },
    ]);
    admissionApi.getAssignments.mockResolvedValue([{ id: 'as1', staffUserId: 'u2', showId: 's-1', gateId: 'g1', validFrom: '2099-01-01T00:00:00Z' }]);
    admissionApi.setGateActive.mockResolvedValue({});
    getMyEvent.mockResolvedValue({ id: 'e-1', timeZone: 'Asia/Ho_Chi_Minh' });
  });

  it('hiện giờ suất theo múi giờ sự kiện, xếp theo thời gian và chọn suất chưa kết thúc', async () => {
    admissionApi.getEventShows.mockResolvedValue({ eventId: 'e-1', eventTitle: 'Đêm nhạc', items: [
      { showId: 's-2', startAt: '2099-01-02T11:00:00Z', endAt: '2099-01-02T14:00:00Z', status: 0 },
      { showId: 's-1', startAt: '2099-01-01T11:00:00Z', endAt: '2099-01-01T14:00:00Z', status: 2 },
    ] });
    renderPage();
    const select = await screen.findByRole('combobox', { name: 'Suất diễn' });
    // 11:00Z là 18:00 giờ Việt Nam; trước đây trang ép UTC nên hiện 11:00.
    await waitFor(() => expect(within(select).getAllByRole('option').map((option) => option.textContent)).toEqual([
      '18:00 · T5, 01/01/2099 · Đã kết thúc',
      '18:00 · T6, 02/01/2099 · Sắp diễn',
    ]));
    expect(select).toHaveValue('s-2');
    expect(screen.getByText(/Kết thúc 21:00 02\/01\/2099 · GMT\+7/)).toBeInTheDocument();
  });

  it('bảng cổng đếm nhân viên theo cổng và bật/tắt bằng công tắc', async () => {
    renderPage();
    const table = await screen.findByRole('table', { name: 'Cổng check-in của suất đang chọn' });
    expect(within(table).getByText('1 nhân viên')).toBeInTheDocument();
    expect(within(table).getByText('Chưa phân công')).toBeInTheDocument();

    fireEvent.click(within(table).getByRole('switch', { name: 'Bật cổng V1' }));
    await waitFor(() => expect(admissionApi.setGateActive).toHaveBeenCalledWith('g2', true));
    expect(screen.getByRole('link', { name: /Mở trang quét vé/ })).toHaveAttribute('href', '/scanner');
  });

  it('flag bật: chỉ xếp ca cho nhân sự soát vé của sự kiện, gửi giờ bắt đầu và kết thúc ca', async () => {
    apiFetch.mockImplementation((url: string) => url.endsWith('/events/e-1/staff')
      ? Promise.resolve([{ eventMemberId: 'm-1', userId: 'u3', displayName: 'Lê Ngọc', source: 'internal', expiresAt: null }])
      : Promise.resolve([]));
    admissionApi.grantAssignment.mockResolvedValue({});
    renderPage();

    const staffSelect = await screen.findByLabelText('Nhân viên');
    expect(admissionApi.getActiveStaff).not.toHaveBeenCalled();
    expect(Array.from((staffSelect as HTMLSelectElement).options).map((option) => option.textContent)).toEqual(['Chọn nhân viên', 'Lê Ngọc']);
    expect(screen.getByText(/Chỉ nhân sự sự kiện có vai trò Soát vé/)).toBeInTheDocument();

    fireEvent.change(staffSelect, { target: { value: 'u3' } });
    fireEvent.change(screen.getByLabelText('Bắt đầu ca'), { target: { value: '2099-01-01T18:00' } });
    fireEvent.change(screen.getByLabelText('Kết thúc ca'), { target: { value: '2099-01-01T22:00' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xếp ca' }));

    await waitFor(() => expect(admissionApi.grantAssignment).toHaveBeenCalledWith('s-1', 'g1', 'u3', {
      validFrom: new Date('2099-01-01T18:00').toISOString(),
      validUntil: new Date('2099-01-01T22:00').toISOString(),
    }));
  });

  it('không gửi ca có giờ kết thúc trước giờ bắt đầu', async () => {
    admissionApi.getActiveStaff.mockResolvedValue([{ userId: 'u2', displayName: 'Trần Minh' }, { userId: 'u4', displayName: 'Phạm Lan' }]);
    renderPage();
    const staffSelect = await screen.findByLabelText('Nhân viên');
    await waitFor(() => expect(screen.getByLabelText('Cổng đang hoạt động')).toHaveValue('g1'));
    fireEvent.change(staffSelect, { target: { value: 'u4' } });
    fireEvent.change(screen.getByLabelText('Bắt đầu ca'), { target: { value: '2099-01-01T22:00' } });
    fireEvent.change(screen.getByLabelText('Kết thúc ca'), { target: { value: '2099-01-01T18:00' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xếp ca' }));

    expect(await screen.findByText('Giờ kết thúc ca phải sau giờ bắt đầu.')).toBeInTheDocument();
    expect(admissionApi.grantAssignment).not.toHaveBeenCalled();
  });

  it('chỉ tải thống kê check-in khi có quyền xem báo cáo', async () => {
    renderPage();
    await screen.findByRole('table', { name: 'Cổng check-in của suất đang chọn' });
    expect(getEventCheckInOperations).not.toHaveBeenCalled();
  });
});
