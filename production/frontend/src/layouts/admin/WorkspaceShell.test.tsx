import { fireEvent, render, renderHook, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { WorkspaceNavigation, WorkspaceShell } from './WorkspaceShell';
import { useAdminTheme } from './index';
import { adminRoutes } from '../../routes';

const access = vi.hoisted(() => ({ permissions: ['users.read'], roles: [] as string[] }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({
    session: { authStrength: 'oidc', isMfa: true },
    logout: vi.fn(),
    rateLimited: { isRateLimited: false },
    hasPermission: (key: string) => access.permissions.includes(key),
    hasRole: (role: string) => access.roles.includes(role),
  }),
}));
vi.mock('../../organizer/useAccountDisplayName', () => ({
  useAccountDisplayName: () => 'Quản trị thử nghiệm',
}));
vi.mock('../../routes', () => ({
  ADMIN_NAV_GROUPS: ['Tổng quan', 'Tài chính', 'Danh tính', 'Thông báo', 'Hệ thống'],
  adminRoutes: [
    {
      name: 'Tổng quan',
      path: 'dashboard',
      group: 'Tổng quan',
      icon: 'grid',
      permissionKey: 'catalog.read',
    },
    {
      name: 'Đơn hàng',
      path: 'orders',
      group: 'Tài chính',
      icon: 'table',
      permissionKey: 'orders.read',
    },
    {
      name: 'Người dùng',
      path: 'users',
      group: 'Danh tính',
      icon: 'users',
      permissionKey: 'users.read',
    },
    { name: 'Hệ thống', path: 'outbox', group: 'Hệ thống', icon: 'audit', roleName: 'admin' },
  ],
}));

beforeEach(() => {
  access.permissions = ['users.read'];
  access.roles = [];
  vi.unstubAllEnvs();
});

describe('Workspace admin shell', () => {
  it('filters navigation using existing permission/role rules and keeps direct URLs active', () => {
    render(
      <MemoryRouter initialEntries={['/admin/users']}>
        <Routes>
          <Route path="/admin" element={<WorkspaceShell />}>
            <Route path="users" element={<h1>Người dùng</h1>} />
          </Route>
        </Routes>
      </MemoryRouter>
    );
    const nav = screen.getAllByRole('navigation', { name: 'Quản trị' })[0];
    expect(within(nav).getByRole('link', { name: 'Người dùng' })).toHaveAttribute(
      'aria-current',
      'page'
    );
    expect(within(nav).queryByRole('link', { name: 'Tổng quan' })).not.toBeInTheDocument();
    expect(within(nav).queryByRole('link', { name: 'Hệ thống' })).not.toBeInTheDocument();
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1);
    expect(document.title).toBe('Người dùng · Ticketbox');
  });

  it('opens only the current mobile group and gives groups independent native disclosures', () => {
    render(
      <MemoryRouter>
        <WorkspaceNavigation routes={adminRoutes} activePath="users" mobile />
      </MemoryRouter>
    );
    const identity = screen.getByText('Danh tính').closest('details');
    const finance = screen.getByText('Tài chính').closest('details');
    expect(identity).toHaveAttribute('open');
    expect(finance).not.toHaveAttribute('open');
    fireEvent.click(screen.getByText('Tài chính'));
    expect(finance).toHaveAttribute('open');
    expect(identity).toHaveAttribute('open');
    fireEvent.click(screen.getByText('Danh tính'));
    expect(identity).not.toHaveAttribute('open');
    expect(finance).toHaveAttribute('open');
  });

  it('uses native cancellation for the mobile drawer and updates the trigger state', () => {
    render(
      <MemoryRouter>
        <WorkspaceShell />
      </MemoryRouter>
    );
    const button = screen.getByRole('button', { name: 'Mở menu' });
    fireEvent.click(button);
    expect(button).toHaveAttribute('aria-expanded', 'true');
    const drawer = screen.getByRole('dialog', { name: 'Điều hướng quản trị' });
    expect(drawer).toHaveAttribute('open');
    fireEvent(drawer, new Event('cancel', { cancelable: true }));
    expect(button).toHaveAttribute('aria-expanded', 'false');
    expect(drawer).not.toHaveAttribute('open');
  });

  it('searches only permitted route names and handles Ctrl K', () => {
    render(
      <MemoryRouter>
        <WorkspaceShell />
      </MemoryRouter>
    );
    fireEvent.keyDown(window, { key: 'k', ctrlKey: true });
    const search = screen.getByRole('dialog', { name: 'Tìm trang quản trị' });
    expect(within(search).getByRole('link', { name: /Người dùng/ })).toBeInTheDocument();
    expect(within(search).queryByRole('link', { name: /Đơn hàng/ })).not.toBeInTheDocument();
  });
});

describe('Admin theme fallback', () => {
  it('uses workspace by default', () => {
    vi.stubEnv('VITE_ADMIN_THEME', '');
    expect(renderHook(useAdminTheme).result.current).toBe('workspace');
  });
  it.each(['legacy', 'tbx', 'workspace'] as const)('keeps the saved %s switch', (theme) => {
    localStorage.setItem('admin-theme', theme);
    expect(renderHook(useAdminTheme).result.current).toBe(theme);
  });
  it('honors the workspace environment flag', () => {
    vi.stubEnv('VITE_ADMIN_THEME', 'workspace');
    expect(renderHook(useAdminTheme).result.current).toBe('workspace');
  });
});
