import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { EventReviewPage } from './EventReviewPage';

const { getAdminEvents, reviewEvent, authState } = vi.hoisted(() => ({
  getAdminEvents: vi.fn(),
  reviewEvent: vi.fn(),
  authState: { isMfa: false, privilegedMfaRequired: true },
}));

vi.mock('../../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => key === 'catalog.events.approve.global',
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

    await waitFor(() => expect(reviewEvent).toHaveBeenCalledWith(
      'event-1',
      true,
      undefined,
      '2026-09-23T09:30:00Z',
      false,
    ));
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

    await waitFor(() => expect(reviewEvent).toHaveBeenCalledWith(
      'event-1',
      true,
      undefined,
      '2026-09-23T09:30:00Z',
      true,
    ));
    expect(await screen.findByRole('status')).toHaveTextContent('đưa lên slide trang chủ');
  });

  it('requires and sends a rejection reason', async () => {
    authState.isMfa = true;
    render(<EventReviewPage />);

    await screen.findByText('Concert');
    fireEvent.click(screen.getByRole('button', { name: 'Từ chối' }));
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận từ chối' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Vui lòng nhập lý do từ chối.');

    fireEvent.change(screen.getByRole('textbox', { name: /Lý do từ chối/ }), { target: { value: 'Thiếu thông tin pháp lý' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận từ chối' }));

    await waitFor(() => expect(reviewEvent).toHaveBeenCalledWith(
      'event-1',
      false,
      'Thiếu thông tin pháp lý',
      '2026-09-23T09:30:00Z',
      undefined,
    ));
  });

  it('shows a featured badge on already-featured events', async () => {
    // Mặc định lọc "Chờ duyệt" (status 1) nên dùng pendingEvent + cờ featured.
    getAdminEvents.mockResolvedValue([{ ...pendingEvent, isFeatured: true }]);
    render(<EventReviewPage />);

    expect(await screen.findByText('★ Nổi bật')).toBeInTheDocument();
  });
});
