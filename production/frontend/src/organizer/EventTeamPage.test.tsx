import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { PropsWithChildren } from 'react';
import EventTeamPage from './EventTeamPage';

const state = vi.hoisted(() => ({ permissions: [] as string[], apiFetch: vi.fn() }));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch: state.apiFetch }));
vi.mock('../shared/auth', () => ({ useAuth: () => ({ hasPermission: (key: string) => state.permissions.includes(key) }) }));
vi.mock('../shared/organizationContext', () => ({ getCurrentOrganizationId: () => 'org-1' }));
vi.mock('../components/ui/ConfirmDialog', () => ({ useConfirm: () => vi.fn(async () => true) }));
vi.mock('./OrganizerLayout', () => ({ default: ({ children }: PropsWithChildren) => <>{children}</> }));

const member = { userId: 'user-1', email: 'member@example.test', displayName: 'Member', status: 'active', rowVersion: 1 };

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/my-events/members']}>
      <EventTeamPage />
    </MemoryRouter>
  );
}

describe('EventTeamPage membership controls', () => {
  beforeEach(() => {
    state.permissions = [];
    state.apiFetch.mockReset();
    state.apiFetch.mockImplementation((path: string) =>
      Promise.resolve(path.endsWith('/members') ? [member] : [])
    );
  });

  it('shows global status controls to a global manager', async () => {
    state.permissions = ['identity.organizations.manage.global'];
    renderPage();

    expect(await screen.findByText(/member@example\.test/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Rời tổ chức' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tạm ngừng' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Quản lý vai trò và quyền' })).not.toBeInTheDocument();
  });

  it('shows org-scoped controls without any transition involving left', async () => {
    state.permissions = ['identity.roles.manage.org'];
    renderPage();

    expect(await screen.findByText(/member@example\.test/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Tạm ngừng' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Rời tổ chức' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Quản lý vai trò và quyền' })).toBeInTheDocument();
  });

  it('hides reactivation from an org-scoped manager for a left member', async () => {
    state.permissions = ['identity.roles.manage.org'];
    state.apiFetch.mockImplementation((path: string) =>
      Promise.resolve(path.endsWith('/members') ? [{ ...member, status: 'left' }] : [])
    );
    renderPage();

    expect(await screen.findByText(/member@example\.test/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Kích hoạt' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Quản lý vai trò và quyền' })).toBeDisabled();
  });

  it('shows the backend conflict message when a status change is rejected', async () => {
    state.permissions = ['identity.organizations.manage.global'];
    state.apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (options?.method === 'PATCH') return Promise.reject(new Error('Tổ chức phải còn ít nhất một owner đang hoạt động.'));
      return Promise.resolve(path.endsWith('/members') ? [member] : []);
    });
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Rời tổ chức' }));
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Tổ chức phải còn ít nhất một owner đang hoạt động.');
    await waitFor(() => expect(state.apiFetch).toHaveBeenCalledWith(
      '/api/v1/orgs/org-1/members/user-1',
      expect.objectContaining({ method: 'PATCH' })
    ));
  });
});
