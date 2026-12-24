import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventManualCheckInPage from './EventManualCheckInPage';
import { ApiError } from '../shared/apiTypes';
import type { OrganizerCheckInSearch, OrganizerCheckInTicket } from '../shared/organizerApi';

const { searchCheckInTickets, manualCheckIn, apiFetch } = vi.hoisted(() => ({
  searchCheckInTickets: vi.fn(),
  manualCheckIn: vi.fn(),
  apiFetch: vi.fn(),
}));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => key === 'admission.checkin.manual',
    logout: vi.fn(),
    session: { authenticated: true, subject: 'internal-user-id', userName: 'btc@example.com' },
  }),
}));
vi.mock('../shared/organizerApi', () => ({ organizerApi: { searchCheckInTickets, manualCheckIn } }));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'Ban tổ chức' }));

const open: OrganizerCheckInTicket = {
  ticketId: '77c0e4aa-1111-2222-3333-444455556666', showId: 's-1', orderId: 'o-1', seatLabel: 'A-12',
  ticketTypeName: 'Thường', buyerName: 'Nguyễn Thị Lan', buyerEmail: 'l***@gmail.com', buyerPhone: '*** *** 567',
  status: 0, revokeReason: null, checkedInAt: null, checkInMethod: null,
};
const used: OrganizerCheckInTicket = { ...open, ticketId: '77c0e4ab-0000-0000-0000-000000000000', seatLabel: 'A-13', checkedInAt: '2099-01-01T14:40:00Z', checkInMethod: 'Qr' };
const revoked: OrganizerCheckInTicket = { ...open, ticketId: '3f9d21c0-0000-0000-0000-000000000000', seatLabel: 'VIP-07', status: 1, revokeReason: 'Hoàn tiền' };

function result(items: OrganizerCheckInTicket[]): OrganizerCheckInSearch {
  return {
    event: { id: 'e-1', title: 'Countdown Party', status: 2, currency: 'VND', startAt: '2099-01-01T15:00:00Z', endAt: '2099-01-01T18:00:00Z', showCount: 1, timeZone: 'Asia/Ho_Chi_Minh' },
    shows: [{ showId: 's-1', startAt: '2099-01-01T15:00:00Z', endAt: '2099-01-01T18:00:00Z', status: 0 }],
    showId: 's-1',
    items,
    truncated: false,
  };
}

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/org/org-1/events/e-1/manual-checkin']}>
      <Routes>
        <Route path="/org/:orgId/events/:eventId/manual-checkin" element={<EventManualCheckInPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

async function searchFor(text: string) {
  fireEvent.change(await screen.findByRole('searchbox'), { target: { value: text } });
  fireEvent.click(screen.getByRole('button', { name: 'Tìm vé' }));
}

describe('EventManualCheckInPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    searchCheckInTickets.mockImplementation((_eventId: string, query?: { q?: string }) =>
      Promise.resolve(result(query?.q ? [open, used, revoked] : [])));
  });

  it('tìm theo suất và chỉ cho check-in vé còn hiệu lực chưa vào cổng', async () => {
    renderPage();
    await searchFor('lan');

    await screen.findByRole('heading', { name: '3 vé khớp “lan”' });
    expect(searchCheckInTickets).toHaveBeenLastCalledWith('e-1', { showId: 's-1', q: 'lan' });
    const table = screen.getByRole('table');
    expect(within(table).getAllByRole('button', { name: /Check-in vé/ })).toHaveLength(1);
    expect(within(table).getByText('Đã thu hồi')).toBeInTheDocument();
    expect(within(table).getByText(/quét QR/)).toBeInTheDocument();
  });

  it('không gọi API khi chuỗi tìm kiếm quá ngắn', async () => {
    renderPage();
    await searchFor('a');

    expect(await screen.findByRole('alert')).toHaveTextContent('Gõ ít nhất 2 ký tự');
    expect(searchCheckInTickets).toHaveBeenCalledTimes(1);
  });

  it('hỏi lại rồi check-in, sau đó cập nhật dòng vé', async () => {
    manualCheckIn.mockResolvedValue({ ...open, checkedInAt: '2099-01-01T14:42:00Z', checkInMethod: 'Manual' });
    renderPage();
    await searchFor('lan');
    fireEvent.click(within(await screen.findByRole('table')).getByRole('button', { name: /Check-in vé #77C0E4AA/ }));

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('Check-in vé này?')).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Check-in' }));

    await waitFor(() => expect(manualCheckIn).toHaveBeenCalledWith('e-1', 's-1', open.ticketId));
    expect(await screen.findByRole('status')).toHaveTextContent('Đã check-in vé #77C0E4AA');
    expect(within(screen.getByRole('table')).queryAllByRole('button', { name: /Check-in vé/ })).toHaveLength(0);
    expect(within(screen.getByRole('table')).getByText(/thủ công/)).toBeInTheDocument();
  });

  it('báo vé đã check-in khi server trả TICKET_ALREADY_USED', async () => {
    manualCheckIn.mockRejectedValue(new ApiError(409, 'Conflict', {
      errorCode: 'TICKET_ALREADY_USED', firstCheckedInAt: '2099-01-01T14:40:00Z',
    } as never));
    renderPage();
    await searchFor('lan');
    fireEvent.click(within(await screen.findByRole('table')).getByRole('button', { name: /Check-in vé #77C0E4AA/ }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Check-in' }));

    expect(await screen.findByText(/đã check-in lúc .*Không check-in lại/)).toBeInTheDocument();
  });

  it('báo vé không hợp lệ khi server trả TICKET_REVOKED', async () => {
    manualCheckIn.mockRejectedValue(new ApiError(409, 'Conflict', { errorCode: 'TICKET_REVOKED' } as never));
    renderPage();
    await searchFor('lan');
    fireEvent.click(within(await screen.findByRole('table')).getByRole('button', { name: /Check-in vé #77C0E4AA/ }));
    fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Check-in' }));

    expect(await screen.findByText(/đã bị thu hồi nên không check-in được/)).toBeInTheDocument();
  });
});
