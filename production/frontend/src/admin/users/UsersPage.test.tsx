import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ConfirmProvider } from '../../components/ui/ConfirmDialog';
import { UsersPage } from './UsersPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({ ApiError: class ApiError extends Error {} }));

const fixtureUsers = Array.from({ length: 22 }, (_, index) => ({
  id: `user-${index + 1}`,
  email: index === 21 ? 'bob@example.com' : `alice${index + 1}@example.com`,
  displayName: index === 21 ? 'Bob' : `Alice ${index + 1}`,
  status: index === 0 ? 'locked' : 'active',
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
      throw new Error(`Unexpected user page request: ${path}`);
    });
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

  it('debounces server search and status filtering without loading every account', async () => {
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

    fireEvent.change(screen.getByLabelText('Trạng thái'), { target: { value: 'locked' } });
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
});
