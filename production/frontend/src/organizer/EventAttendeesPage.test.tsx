import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import EventAttendeesPage from './EventAttendeesPage';
import type { OrganizerAttendeePage, OrganizerShowRef } from '../shared/organizerApi';

const { getEventAttendees, getEventOverview, apiFetch } = vi.hoisted(() => ({
  getEventAttendees: vi.fn(),
  getEventOverview: vi.fn(),
  apiFetch: vi.fn(),
}));

/** CHỈ có quyền người tham dự — đúng trường hợp mà bản cũ gọi /overview rồi bị 403. */
const granted = new Set<string>(['catalog.events.attendees.read']);

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => granted.has(key),
    logout: vi.fn(),
    session: { authenticated: true, subject: 'internal-user-id', userName: 'an@example.com' },
  }),
}));
vi.mock('../shared/organizerApi', () => ({ organizerApi: { getEventAttendees, getEventOverview } }));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('./useAccountDisplayName', () => ({ useAccountDisplayName: () => 'An Nguyễn' }));

function page(shows: OrganizerShowRef[]): OrganizerAttendeePage {
  return {
    event: {
      id: 'e-1', title: 'Đêm nhạc', status: 2, currency: 'VND',
      startAt: '2099-01-01T00:00:00Z', endAt: '2099-01-02T00:00:00Z', showCount: shows.length,
    },
    shows,
    attendees: {
      items: [{
        ticketId: 't-1', showId: 's-1', orderId: 'o-1', seatLabel: 'A1',
        status: 1, revokeReason: null, issuedAt: '2099-01-01T01:00:00Z',
        checkedIn: false, buyerEmail: 'kh@example.com',
      }],
      totalCount: 1, pageNumber: 1, pageSize: 20, totalPages: 1, hasNext: false, hasPrevious: false,
    },
  };
}

function renderPage(path = '/my-events/e-1/attendees') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/my-events/:eventId/attendees" element={<EventAttendeesPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('EventAttendeesPage phụ thuộc quyền', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    getEventAttendees.mockResolvedValue(page([
      { showId: 's-1', startAt: '2099-01-01T10:00:00Z', endAt: '2099-01-01T12:00:00Z', status: 0 },
      { showId: 's-2', startAt: '2099-01-02T10:00:00Z', endAt: '2099-01-02T12:00:00Z', status: 0 },
    ]));
  });

  it('KHÔNG gọi /overview — màn hình này chỉ cần quyền người tham dự', async () => {
    renderPage();

    await screen.findByText('kh@example.com');
    // Gọi /overview là bắt buộc quyền báo cáo; người chỉ có attendees.read sẽ ăn 403 và mất
    // tên sự kiện + bộ lọc suất diễn. Metadata đã đi kèm response /attendees.
    expect(getEventOverview).not.toHaveBeenCalled();
  });

  it('tên sự kiện và bộ lọc suất diễn vẫn hiện với chỉ quyền người tham dự', async () => {
    renderPage();

    expect(await screen.findByRole('link', { name: 'Đêm nhạc' })).toBeInTheDocument();
    expect(await screen.findByLabelText('Lọc theo suất diễn')).toBeInTheDocument();
  });
});

describe('EventAttendeesPage trang vượt quá trang cuối', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
  });

  /** Vé vẫn còn (totalCount > 0) nhưng trang yêu cầu nằm ngoài vùng dữ liệu. */
  function outOfRange() {
    const empty = page([]);
    return {
      ...empty,
      attendees: {
        items: [], totalCount: 42, pageNumber: 9, pageSize: 20,
        totalPages: 3, hasNext: false, hasPrevious: true,
      },
    };
  }

  it('KHÔNG báo "chưa có vé nào" khi trang rỗng nhưng còn vé', async () => {
    getEventAttendees.mockResolvedValue(outOfRange());
    renderPage();

    // totalCount = 42: sự kiện CÓ vé. Báo rỗng ở đây là nói dối.
    expect(await screen.findByText(/không có dòng nào, nhưng sự kiện còn/)).toBeInTheDocument();
    expect(screen.queryByText(/Chưa có vé nào được phát hành/)).toBeNull();
  });

  it('vẫn hiện phân trang và có lối quay về trang hợp lệ', async () => {
    getEventAttendees.mockResolvedValue(outOfRange());
    renderPage();

    await screen.findByText(/không có dòng nào/);
    // Không có phân trang thì người dùng bị kẹt vĩnh viễn ở một trang không tồn tại.
    expect(screen.getByRole('button', { name: 'Trang trước' })).toBeEnabled();

    getEventAttendees.mockResolvedValue(page([
      { showId: 's-1', startAt: '2099-01-01T10:00:00Z', endAt: '2099-01-01T12:00:00Z', status: 0 },
    ]));
    fireEvent.click(screen.getByRole('button', { name: 'Về trang đầu' }));

    await waitFor(() => expect(screen.getByRole('button', { name: 'Trang trước' })).toBeInTheDocument());
    expect(getEventAttendees.mock.calls[getEventAttendees.mock.calls.length - 1][1].page).toBe(1);
  });

  it('báo "chưa có vé" chỉ khi tổng thật sự bằng 0', async () => {
    getEventAttendees.mockResolvedValue({
      ...page([]),
      attendees: {
        items: [], totalCount: 0, pageNumber: 1, pageSize: 20,
        totalPages: 0, hasNext: false, hasPrevious: false,
      },
    });
    renderPage();

    expect(await screen.findByText(/Chưa có vé nào được phát hành/)).toBeInTheDocument();
  });
});

describe('EventAttendeesPage lọc theo vé', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([]);
    getEventAttendees.mockResolvedValue(page([]));
  });

  it('mở từ Tra cứu vé thì lọc sẵn đúng vé và bỏ lọc được', async () => {
    renderPage('/my-events/e-1/attendees?q=77c0e4aa-1111-2222-3333-444455556666');

    expect(await screen.findByText('77C0E4AA')).toBeInTheDocument();
    await waitFor(() => expect(getEventAttendees).toHaveBeenLastCalledWith('e-1', expect.objectContaining({
      q: '77c0e4aa-1111-2222-3333-444455556666', page: 1,
    })));

    fireEvent.click(screen.getByRole('button', { name: 'Bỏ lọc theo vé' }));
    await waitFor(() => expect(getEventAttendees).toHaveBeenLastCalledWith('e-1', expect.objectContaining({ q: undefined })));
    expect(screen.queryByText('77C0E4AA')).toBeNull();
  });

  it('tìm theo ghế từ ô tìm kiếm', async () => {
    renderPage();
    await screen.findByLabelText('Tìm mã vé đầy đủ hoặc ghế');

    fireEvent.change(screen.getByLabelText('Tìm mã vé đầy đủ hoặc ghế'), { target: { value: 'A1' } });
    fireEvent.submit(screen.getByRole('search'));

    await waitFor(() => expect(getEventAttendees).toHaveBeenLastCalledWith('e-1', expect.objectContaining({ q: 'A1' })));
  });
});
