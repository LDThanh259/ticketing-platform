import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider } from '../../components/ui/ConfirmDialog';
import { NotificationsPage } from './NotificationsPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({ hasPermission: () => true }),
}));

describe('NotificationsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockImplementation(async (path: string) => {
      if (String(path).startsWith('/api/notifications/query?')) {
        return {
          items: [],
          totalCount: 0,
          pageNumber: 1,
          pageSize: 15,
          totalPages: 1,
          hasNext: false,
          hasPrevious: false,
        };
      }
      if (path === '/api/notifications/stats') {
        return {
          totalNotifications: 0,
          unreadCount: 0,
          sentCount: 0,
          failedCount: 0,
          byType: {},
          byStatus: {},
        };
      }
      if (path === '/api/notification-templates') {
        return [
          {
            id: 'template-1',
            code: 'ORDER_PAID',
            name: 'Đơn hàng đã thanh toán',
            currentVersion: 1,
            isActive: true,
            isPushEnabled: true,
            isEmailEnabled: true,
            isSmsEnabled: false,
          },
        ];
      }
      if (path === '/api/notification-templates/template-1') {
        return { versions: [{ variables: ['Username'] }] };
      }
      throw new Error(`Unexpected notifications request: ${path}`);
    });
  });

  it('asks before discarding a dirty draft and keeps it open when the user cancels', async () => {
    render(
      <ConfirmProvider>
        <NotificationsPage />
      </ConfirmProvider>
    );

    fireEvent.click(screen.getByRole('button', { name: 'Soạn thông báo' }));
    const composer = await screen.findByRole('dialog', { name: 'Soạn và gửi thông báo' });
    fireEvent.change(
      within(composer).getByPlaceholderText('{"Username": "ngocanh", "Otp": "123456"}'),
      { target: { value: '{"Username":"Mai Anh"}' } }
    );

    fireEvent.click(within(composer).getByRole('button', { name: 'Hủy' }));
    const confirmDialog = await screen.findByRole('alertdialog', {
      name: 'Bỏ nội dung đang soạn?',
    });
    fireEvent.click(within(confirmDialog).getByRole('button', { name: 'Tiếp tục chỉnh sửa' }));

    expect(screen.getByRole('dialog', { name: 'Soạn và gửi thông báo' })).toBeInTheDocument();
    expect(
      within(screen.getByRole('dialog', { name: 'Soạn và gửi thông báo' })).getByPlaceholderText(
        '{"Username": "ngocanh", "Otp": "123456"}'
      )
    ).toHaveValue('{"Username":"Mai Anh"}');

    await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument());
    fireEvent.click(within(composer).getByRole('button', { name: 'Hủy' }));
    const secondConfirm = await screen.findByRole('alertdialog', {
      name: 'Bỏ nội dung đang soạn?',
    });
    fireEvent.click(within(secondConfirm).getByRole('button', { name: 'Bỏ nội dung' }));
    await waitFor(() =>
      expect(
        screen.queryByRole('dialog', { name: 'Soạn và gửi thông báo' })
      ).not.toBeInTheDocument()
    );
  });
});
