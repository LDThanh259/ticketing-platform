import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider } from '../../components/ui/ConfirmDialog';
import { chooseArcSelectOption } from '../../test/selectRadix';
import { UsersPage } from './UsersPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({ ApiError: class ApiError extends Error {} }));

const fixtureUsers = Array.from({ length: 22 }, (_, index) => ({
  id: `user-${index + 1}`,
  email: index === 21 ? 'bob@example.com' : `alice${index + 1}@example.com`,
  displayName: index === 21 ? 'Bob' : `Alice ${index + 1}`,
  status: index === 0 ? 'locked' : 'active',
  emailConfirmed: index !== 1,
  failedLoginCount: index,
  rowVersion: 1,
  createdAt: new Date(Date.UTC(2026, 0, 22 - index)).toISOString(),
}));

function pageResponse(url: string) {
  const params = new URL(url, 'http://localhost').searchParams;
  const query = params.get('query')?.toLowerCase() ?? '';
  const status = params.get('status') ?? '';
  const page = Number(params.get('page') ?? 1);
  const size = Number(params.get('pageSize') ?? 20);
  const matched = fixtureUsers.filter(
    (user) =>
      (!query || user.email.includes(query) || user.displayName.toLowerCase().includes(query)) &&
      (!status || user.status === status)
  );
  return {
    items: matched.slice((page - 1) * size, page * size),
    matched: matched.length,
    page,
    total: fixtureUsers.length,
    active: fixtureUsers.filter((user) => user.status === 'active').length,
    locked: 1,
    banned: 0,
  };
}

describe('UsersPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockImplementation(async (path: string) => {
      if (path.startsWith('/api/v1/identity/users/search?')) return pageResponse(path);
      if (path === '/api/v1/identity/users') {
        return {
          id: 'user-new',
          email: 'new@example.com',
          displayName: 'New User',
          status: 'pending',
          emailConfirmed: false,
          failedLoginCount: 0,
          rowVersion: 1,
          createdAt: new Date().toISOString(),
        };
      }
      if (path.endsWith('/confirm-email')) return {};
      throw new Error(`Unexpected user page request: ${path}`);
    });
  });

  it('creates a user from the admin modal and reloads the list', async () => {
    render(<UsersPage />);
    await screen.findByText('alice1@example.com');

    fireEvent.click(screen.getAllByRole('button', { name: 'Thêm người dùng' })[0]);

    const dialog = screen.getByRole('dialog', { name: 'Thêm người dùng mới' });
    fireEvent.change(within(dialog).getByLabelText('Địa chỉ email'), {
      target: { value: 'new@example.com' },
    });
    fireEvent.change(within(dialog).getByLabelText('Tên hiển thị (không bắt buộc)'), {
      target: { value: 'New User' },
    });
    fireEvent.change(within(dialog).getByLabelText('Mật khẩu tạm'), {
      target: { value: 'Temp!234' },
    });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Tạo người dùng' }));

    await waitFor(() => {
      expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/users', {
        method: 'POST',
        body: JSON.stringify({
          email: 'new@example.com',
          password: 'Temp!234',
          displayName: 'New User',
        }),
      });
    });
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Thêm người dùng mới' })).not.toBeInTheDocument();
    });
    expect(screen.getByText(/Đã tạo người dùng new@example\.com/)).toBeInTheDocument();
  });

  it('requests one page from the API and displays previous/next navigation', async () => {
    render(
      <ConfirmProvider>
        <UsersPage />
      </ConfirmProvider>
    );

    await screen.findByText('alice1@example.com');
    expect(
      apiFetch.mock.calls.some(([url]) => String(url).startsWith('/api/v1/identity/users/search?'))
    ).toBe(true);
    const usersTable = screen.getByRole('table', { name: 'Danh sách tài khoản người dùng' });
    expect(within(usersTable).getAllByRole('row')).toHaveLength(21);
    expect(within(usersTable).queryByText('bob@example.com')).not.toBeInTheDocument();
    expect(screen.getByText('Hiển thị 1–20 / 22 người dùng')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau (Sau)' }));

    await screen.findByText('bob@example.com');
    await waitFor(() => {
      expect(apiFetch.mock.calls.some(([url]) => String(url).includes('page=2&pageSize=20'))).toBe(
        true
      );
    });
  });

  it('debounces server search and status filtering without loading every account', { timeout: 60000 }, async () => {
    render(
      <ConfirmProvider>
        <UsersPage />
      </ConfirmProvider>
    );
    await screen.findByText('alice1@example.com');

    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm người dùng' }), {
      target: { value: 'bob' },
    });
    await screen.findByText('bob@example.com');
    expect(screen.getByText('Hiển thị 1–1 / 1 người dùng')).toBeInTheDocument();

    // Radix Select: mở combobox bằng bàn phím rồi chọn option (không dùng được
    // fireEvent.change như <select> native trong jsdom).
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Trạng thái' }),
      'Tạm khóa',
    );
    await screen.findByText('Không tìm thấy người dùng phù hợp');
    await waitFor(() => {
      expect(
        apiFetch.mock.calls.some(([url]) => String(url).includes('query=bob&sort=created'))
      ).toBe(true);
      expect(apiFetch.mock.calls.some(([url]) => String(url).includes('status=locked'))).toBe(true);
    });
    expect(apiFetch.mock.calls.some(([url]) => String(url) === '/api/v1/identity/users')).toBe(
      false
    );
  });

  it('keeps row actions inside the active Admin theme and preserves mobile field labels', async () => {
    render(
      <div className="admin-layout admin-theme-workspace">
        <UsersPage />
      </div>
    );
    await screen.findByText('alice1@example.com');
    expect(screen.getByRole('heading', { level: 1, name: 'Người dùng' })).toBeInTheDocument();
    const table = screen.getByRole('table', { name: 'Danh sách tài khoản người dùng' });
    const firstRow = within(table).getAllByRole('row')[1];
    expect(within(firstRow).getByText('alice1@example.com').closest('td')).toHaveAttribute(
      'data-label',
      'Người dùng'
    );
    fireEvent.click(within(firstRow).getByRole('button', { name: 'Thao tác với Alice 1' }));
    expect(screen.getByRole('menu').closest('.admin-theme-workspace')).toBeInTheDocument();
    const edit = screen.getByRole('menuitem', { name: 'Sửa' });
    expect(edit).toHaveFocus();
    fireEvent.keyDown(edit, { key: 'ArrowDown' });
    expect(screen.getByRole('menuitem', { name: 'Phân quyền' })).toHaveFocus();
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    const trigger = within(firstRow).getByRole('button', { name: 'Thao tác với Alice 1' });
    expect(trigger).toHaveFocus();
    fireEvent.click(trigger);
    fireEvent.click(screen.getByRole('menuitem', { name: 'Cấm' }));
    expect(screen.getByRole('dialog', { name: 'Cấm tài khoản' }).tagName).toBe('DIALOG');
    fireEvent.click(screen.getByRole('button', { name: 'Hủy' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows manual email activation only for unconfirmed users and calls the admin endpoint', async () => {
    render(
      <ConfirmProvider>
        <UsersPage />
      </ConfirmProvider>
    );
    await screen.findByText('alice2@example.com');

    const pendingRow = screen.getByText('alice2@example.com').closest('tr')!;
    fireEvent.click(within(pendingRow).getByRole('button', { name: 'Thao tác với Alice 2' }));
    fireEvent.click(screen.getByRole('menuitem', { name: 'Kích hoạt thủ công' }));

    expect(screen.getByRole('alertdialog', { name: 'Kích hoạt thủ công người dùng?' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Kích hoạt thủ công' }));
    await waitFor(() => {
      expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/users/user-2/confirm-email', {
        method: 'POST',
      });
    });

    const confirmedRow = screen.getByText('alice1@example.com').closest('tr')!;
    fireEvent.click(within(confirmedRow).getByRole('button', { name: 'Thao tác với Alice 1' }));
    expect(screen.queryByRole('menuitem', { name: 'Kích hoạt thủ công' })).not.toBeInTheDocument();
  });

  it('opens basic record details from existing data without an extra API request', async () => {
    render(<UsersPage />);
    await screen.findByText('alice1@example.com');
    const calls = apiFetch.mock.calls.length;
    fireEvent.click(screen.getByRole('button', { name: 'Xem chi tiết Alice 1' }));
    const dialog = screen.getByRole('dialog', { name: 'Chi tiết người dùng' });
    expect(within(dialog).getByText('alice1@example.com', { selector: 'dd' })).toBeInTheDocument();
    expect(within(dialog).getByText('Đăng nhập lỗi')).toBeInTheDocument();
    expect(within(dialog).getByText('Ngày tạo')).toBeInTheDocument();
    expect(apiFetch.mock.calls).toHaveLength(calls);
  });
});
