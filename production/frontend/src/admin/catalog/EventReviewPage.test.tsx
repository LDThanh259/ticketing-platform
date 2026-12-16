import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';
import { EventReviewPage, EventReviewRoute } from './EventReviewPage';
import { ApiError } from '../../shared/apiTypes';
import { chooseArcSelectOption } from '../../test/selectRadix';

const { getAdminEvents, reviewEvent, authState } = vi.hoisted(() => ({
  getAdminEvents: vi.fn(),
  reviewEvent: vi.fn(),
  authState: { isMfa: false, privilegedMfaRequired: true, canApprove: true },
}));

vi.mock('../../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => authState.canApprove && key === 'catalog.events.approve.global',
    session: { isMfa: authState.isMfa, privilegedMfaRequired: authState.privilegedMfaRequired },
  }),
}));
vi.mock('../../shared/catalogApi', () => ({
  catalogApi: { getAdminEvents, reviewEvent },
}));

const pendingEvent = {
  id: 'event-1',
  title: 'Concert',
  description: 'A live music event',
  categoryName: 'Music',
  mode: 1,
  organizerId: 'organizer-1',
  organizerName: 'North Organizer',
  startAt: '2026-09-24T10:00:00Z',
  endAt: '2026-09-24T12:00:00Z',
  status: 1,
  updatedAt: '2026-09-23T09:30:00Z',
  createdAt: '2026-09-22T09:00:00Z',
  shows: [{ id: 'show-1', ticketTypes: [{ id: 'ticket-1' }] }],
};

describe('EventReviewPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    authState.isMfa = false;
    authState.privilegedMfaRequired = true;
    authState.canApprove = true;
    getAdminEvents.mockResolvedValue([pendingEvent]);
    reviewEvent.mockResolvedValue({ ...pendingEvent, status: 2 });
  });

  it('hides review actions until MFA evidence is present', async () => {
    render(<EventReviewPage />);

    // Tên sự kiện trong bảng là dữ liệu một ô, không phải heading.
    await waitFor(() => expect(screen.getByText('Concert')).toBeInTheDocument());
    expect(screen.getByRole('status')).toHaveTextContent('MFA');
    expect(screen.queryByRole('button', { name: 'Phê duyệt' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Từ chối' })).not.toBeInTheDocument();
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument();
  });

  it('allows review without MFA when the privileged MFA policy is disabled', async () => {
    authState.privilegedMfaRequired = false;
    render(<EventReviewPage />);

    await screen.findByText('Concert');
    expect(screen.getByRole('button', { name: 'Phê duyệt' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Từ chối' })).toBeInTheDocument();
    expect(screen.queryByText('Cần xác thực MFA để phê duyệt')).not.toBeInTheDocument();
  });

  it('confirms approval and sends the event version for concurrency protection', async () => {
    authState.isMfa = true;
    render(<EventReviewPage />);

    await screen.findByText('Concert');
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt' }));
    expect(screen.getByRole('dialog')).toHaveTextContent('Phê duyệt sự kiện');
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận phê duyệt' }));

    await waitFor(() =>
      expect(reviewEvent).toHaveBeenCalledWith(
        'event-1',
        true,
        undefined,
        '2026-09-23T09:30:00Z',
        false
      )
    );
    expect(await screen.findByRole('status')).toHaveTextContent('Đã phê duyệt');
  });

  it('sends isFeatured when the reviewer puts the event on the home slide', async () => {
    authState.isMfa = true;
    render(<EventReviewPage />);

    await screen.findByText('Concert');
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt' }));
    const checkbox = screen.getByRole('checkbox', { name: /slide trang chủ/ });
    expect(checkbox).not.toBeChecked();
    fireEvent.click(checkbox);
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận phê duyệt' }));

    await waitFor(() =>
      expect(reviewEvent).toHaveBeenCalledWith(
        'event-1',
        true,
        undefined,
        '2026-09-23T09:30:00Z',
        true
      )
    );
    expect(await screen.findByRole('status')).toHaveTextContent('đưa lên slide trang chủ');
  });

  it('requires and sends a rejection reason', async () => {
    authState.isMfa = true;
    render(<EventReviewPage />);

    await screen.findByText('Concert');
    fireEvent.click(screen.getByRole('button', { name: 'Từ chối' }));
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận từ chối' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Vui lòng nhập lý do từ chối.');

    fireEvent.change(screen.getByRole('textbox', { name: /Lý do từ chối/ }), {
      target: { value: 'Thiếu thông tin pháp lý' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận từ chối' }));

    await waitFor(() =>
      expect(reviewEvent).toHaveBeenCalledWith(
        'event-1',
        false,
        'Thiếu thông tin pháp lý',
        '2026-09-23T09:30:00Z',
        undefined
      )
    );
  });

  it('shows a featured badge on already-featured events', async () => {
    // Mặc định lọc "Chờ duyệt" (status 1) nên dùng pendingEvent + cờ featured.
    getAdminEvents.mockResolvedValue([{ ...pendingEvent, isFeatured: true }]);
    render(<EventReviewPage />);

    expect(await screen.findByText('★ Nổi bật')).toBeInTheDocument();
  });

  it('selects only pending rows, shows mixed selection, and approves their exact versions', async () => {
    authState.isMfa = true;
    getAdminEvents.mockResolvedValue([
      pendingEvent,
      { ...pendingEvent, id: 'event-2', title: 'Festival', isFeatured: true },
      { ...pendingEvent, id: 'published', title: 'Published', status: 2 },
    ]);
    render(<EventReviewPage initialOrganizerId="organizer-1" />);
    await screen.findByText('Concert');
    expect(
      screen.getByRole('checkbox', { name: 'Chọn sự kiện Published (published)' })
    ).toBeDisabled();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn sự kiện Concert (event-1)' }));
    const selectAll = screen.getByRole('checkbox', {
      name: 'Chọn tất cả sự kiện chờ duyệt trên trang này',
    });
    expect(selectAll).toHaveAttribute('aria-checked', 'mixed');
    fireEvent.click(selectAll);
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt đã chọn (2)' }));
    expect(reviewEvent).not.toHaveBeenCalled();
    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveTextContent('Concert');
    expect(dialog).toHaveTextContent('Festival');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận phê duyệt hàng loạt' }));
    await waitFor(() => expect(reviewEvent).toHaveBeenCalledTimes(2));
    expect(reviewEvent).toHaveBeenNthCalledWith(
      1,
      'event-1',
      true,
      undefined,
      pendingEvent.updatedAt,
      undefined
    );
    expect(reviewEvent).toHaveBeenNthCalledWith(
      2,
      'event-2',
      true,
      undefined,
      pendingEvent.updatedAt,
      undefined
    );
    expect(await screen.findByRole('status')).toHaveTextContent('Đã phê duyệt 2/2');
  });

  it('filters event statuses with the Arc select', async () => {
    getAdminEvents.mockResolvedValue([
      pendingEvent,
      { ...pendingEvent, id: 'published', title: 'Published', status: 2 },
    ]);
    render(<EventReviewPage />);
    await screen.findByText('Concert');
    expect(screen.queryByText('Published')).not.toBeInTheDocument();
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Trạng thái' }),
      'Đã xuất bản (1)'
    );
    expect(screen.getByText('Published')).toBeInTheDocument();
    expect(screen.queryByText('Concert')).not.toBeInTheDocument();
  });

  it('limits select all to this page and clears hidden selections when filters or pages change', async () => {
    authState.isMfa = true;
    getAdminEvents.mockResolvedValue(
      Array.from({ length: 12 }, (_, index) => ({
        ...pendingEvent,
        id: `item-${index}`,
        title: `Event ${index}`,
      }))
    );
    render(<EventReviewPage />);
    await screen.findByText('Event 0');
    fireEvent.click(
      screen.getByRole('checkbox', { name: 'Chọn tất cả sự kiện chờ duyệt trên trang này' })
    );
    expect(screen.getByRole('button', { name: 'Phê duyệt đã chọn (10)' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: /Trang sau/ }));
    expect(screen.getByRole('button', { name: 'Phê duyệt đã chọn (0)' })).toBeDisabled();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Chọn sự kiện Event 10 (item-10)' }));
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm kiếm' }), {
      target: { value: 'Event 0' },
    });
    expect(screen.getByRole('button', { name: 'Phê duyệt đã chọn (0)' })).toBeDisabled();
    expect(screen.getByText('Event 0')).toBeInTheDocument();
  });

  it('reports partial failure and continues after a version conflict', async () => {
    authState.isMfa = true;
    getAdminEvents.mockResolvedValue([
      pendingEvent,
      { ...pendingEvent, id: 'event-2', title: 'Festival' },
    ]);
    reviewEvent
      .mockRejectedValueOnce(new ApiError(409, 'Sự kiện đã thay đổi'))
      .mockResolvedValueOnce({ ...pendingEvent, id: 'event-2', status: 2 });
    render(<EventReviewPage />);
    await screen.findByText('Concert');
    fireEvent.click(
      screen.getByRole('checkbox', { name: 'Chọn tất cả sự kiện chờ duyệt trên trang này' })
    );
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt đã chọn (2)' }));
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận phê duyệt hàng loạt' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Concert (event-1): Sự kiện đã thay đổi (409)'
    );
    expect(screen.getByRole('status')).toHaveTextContent('Đã phê duyệt 1/2');
    expect(reviewEvent).toHaveBeenCalledTimes(2);
    expect(getAdminEvents).toHaveBeenCalledTimes(2);
  });

  it('stops a batch on lost permission and does not send duplicate submissions', async () => {
    authState.isMfa = true;
    getAdminEvents.mockResolvedValue([
      pendingEvent,
      { ...pendingEvent, id: 'event-2', title: 'Festival' },
    ]);
    let reject!: (reason: unknown) => void;
    reviewEvent.mockImplementationOnce(
      () =>
        new Promise((_, no) => {
          reject = no;
        })
    );
    render(<EventReviewPage />);
    await screen.findByText('Concert');
    fireEvent.click(
      screen.getByRole('checkbox', { name: 'Chọn tất cả sự kiện chờ duyệt trên trang này' })
    );
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt đã chọn (2)' }));
    const confirm = screen.getByRole('button', { name: 'Xác nhận phê duyệt hàng loạt' });
    fireEvent.click(confirm);
    fireEvent.click(confirm);
    expect(screen.getByRole('button', { name: 'Hủy' })).toBeDisabled();
    expect(reviewEvent).toHaveBeenCalledTimes(1);
    reject(new ApiError(403, 'Không còn quyền'));
    expect(await screen.findByRole('alert')).toHaveTextContent('Chưa xử lý vì lượt duyệt đã dừng');
    expect(screen.getByRole('status')).toHaveTextContent('Đã phê duyệt 0/2');
    expect(reviewEvent).toHaveBeenCalledTimes(1);
  });

  it('filters organizer IDs independently even when names match and includes all statuses', async () => {
    getAdminEvents.mockResolvedValue([
      pendingEvent,
      { ...pendingEvent, id: 'event-2', title: 'Published Festival', status: 2 },
      { ...pendingEvent, id: 'other', title: 'Other', organizerId: 'organizer-2' },
    ]);
    render(<EventReviewPage />);
    await screen.findByText('Concert');
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Ban tổ chức (BTC)' }),
      'North Organizer · organizer-1 (2)'
    );
    expect(screen.getByText('Published Festival')).toBeInTheDocument();
    expect(screen.queryByText('Other')).not.toBeInTheDocument();
    expect(getAdminEvents).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole('button', { name: 'Xoá lọc' }));
    expect(screen.getByText('Other')).toBeInTheDocument();
  });

  it('supports a shareable organizer URL and retains the filter when returning from detail', async () => {
    getAdminEvents.mockResolvedValue([
      { ...pendingEvent, status: 2 },
      { ...pendingEvent, id: 'other', title: 'Other', organizerId: 'organizer-2' },
    ]);
    render(
      <MemoryRouter
        initialEntries={['/admin/event-review?organizerId=organizer-1&eventId=event-1']}
      >
        <EventReviewRoute />
      </MemoryRouter>
    );
    await screen.findByRole('heading', { name: 'Concert' });
    fireEvent.click(screen.getAllByRole('button', { name: 'Về bảng' })[0]);
    await screen.findByText('Concert');
    expect(screen.queryByText('Other')).not.toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Ban tổ chức (BTC)' })).toHaveTextContent(
      'organizer-1'
    );
  });

  it('does not offer bulk selection to read-only reviewers', async () => {
    authState.isMfa = true;
    authState.canApprove = false;
    render(<EventReviewPage />);
    await screen.findByText('Concert');
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Phê duyệt đã chọn/ })).not.toBeInTheDocument();
  });
});
