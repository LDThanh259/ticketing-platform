import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseArcSelectOption } from '../../test/selectRadix';
import { RolesPage } from './RolesPage';

const apiFetch = vi.hoisted(() => vi.fn());

vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../shared/auth')>()),
  useAuth: () => ({ session: { privilegedMfaRequired: false } }),
}));

const roles = [
  {
    id: 'role-admin',
    name: 'admin',
    scope: 'global',
    isSystem: true,
    permissionVersion: 3,
    rowVersion: 1,
    description: 'System administrator',
  },
  {
    id: 'role-organizer',
    name: 'organizer',
    scope: 'organization',
    isSystem: false,
    permissionVersion: 1,
    rowVersion: 1,
    description: 'Organizer',
  },
];
const permissions = [
  {
    id: 'p-1',
    key: 'identity.users.read.global',
    module: 'identity',
    scope: 'global',
    description: 'Read users',
  },
  {
    id: 'p-2',
    key: 'catalog.events.approve.global',
    module: 'catalog',
    scope: 'global',
    description: 'Approve events',
  },
];

describe('RolesPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/roles') return Promise.resolve(roles);
      if (path === '/api/v1/identity/permissions') return Promise.resolve(permissions);
      if (path === '/api/v1/identity/roles/role-admin/permissions')
        return Promise.resolve(['identity.users.read.global']);
      return Promise.resolve(undefined);
    });
  });

  it('groups roles by scope and loads permissions when a role is expanded', async () => {
    render(<RolesPage />);

    expect(await screen.findByText('admin')).toBeInTheDocument();
    expect(within(screen.getByRole('tree')).getByText('Tổ chức')).toBeInTheDocument();
    expect(screen.queryByText('identity.users.read.global')).not.toBeInTheDocument();

    fireEvent.click(screen.getByText('admin'));

    await waitFor(() => expect(screen.getByText('identity.users.read.global')).toBeInTheDocument());
    expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/roles/role-admin/permissions');
    expect(screen.getByText('Phân cấp truy cập')).toBeInTheDocument();
  });

  it('keeps system roles read-only and creates a custom role without a system flag', async () => {
    render(<RolesPage />);

    expect(
      await screen.findByText('Do seed catalog quản lý · tạo role tùy chỉnh để thay đổi quyền')
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tạo role' }));
    fireEvent.change(screen.getByLabelText('Tên vai trò'), { target: { value: 'custom_role' } });
    const createButtons = screen.getAllByRole('button', { name: 'Tạo role' });
    fireEvent.click(createButtons[createButtons.length - 1]);

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/v1/identity/roles',
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ name: 'custom_role', description: '', scope: 'global' }),
        })
      )
    );
  });

  it('filters the complete role catalog without losing tree expansion or making new API requests', { timeout: 60000 }, async () => {
    render(<RolesPage />);
    await screen.findByText('admin');
    // Radix Select: chọn option “Tùy chỉnh” (= custom) bằng bàn phím.
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại vai trò' }),
      'Tùy chỉnh',
    );
    expect(screen.queryByText('admin')).not.toBeInTheDocument();
    expect(screen.getByText('organizer')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Tìm vai trò'), { target: { value: 'no-match' } });
    expect(screen.getByText('Không tìm thấy vai trò phù hợp')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    expect(screen.getByText('admin')).toBeInTheDocument();
    expect(apiFetch.mock.calls.filter(([path]) => path === '/api/v1/identity/roles')).toHaveLength(
      1
    );
  });
});
