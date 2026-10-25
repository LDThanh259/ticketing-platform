import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrgMembersPage } from './OrgMembersPage';

const apiFetch = vi.hoisted(() => vi.fn());
const confirm = vi.hoisted(() => vi.fn(() => Promise.resolve(true)));
const hasPermission = vi.hoisted(() => vi.fn(() => true));
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({ useAuth: () => ({ hasPermission }) }));
vi.mock('../../components/ui/ConfirmDialog', () => ({ useConfirm: () => confirm }));

describe('OrgMembersPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    confirm.mockResolvedValue(true);
    hasPermission.mockReturnValue(true);
  });

  it('shows every system user and lets an admin re-add a former member', async () => {
    const org = { id: 'org-1', displayName: 'Organizer One', status: 'active' };
    const users = [
      {
        id: 'user-1',
        displayName: 'Current Member',
        email: 'current@example.test',
        status: 'active',
      },
      {
        id: 'user-2',
        displayName: 'Former Member',
        email: 'former@example.test',
        status: 'active',
      },
    ];
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([org]);
      if (path === '/api/v1/identity/users') return Promise.resolve(users);
      if (path === '/api/v1/orgs/org-1/members' && options?.method === 'POST') {
        return Promise.resolve({ userId: 'user-2', status: 'active', rowVersion: 2 });
      }
      if (path === '/api/v1/orgs/org-1/members') {
        return Promise.resolve([
          { userId: 'user-1', status: 'active', rowVersion: 3 },
          { userId: 'user-2', status: 'left', rowVersion: 2 },
        ]);
      }
      return Promise.resolve([]);
    });

    render(<OrgMembersPage />);

    expect(await screen.findByText('Danh sách tất cả user (2)')).toBeInTheDocument();
    const userSelect = screen.getByLabelText('Người dùng') as HTMLSelectElement;
    await waitFor(() => expect(userSelect).toBeEnabled());
    const currentMemberOption = Array.from(userSelect.options).find(
      (option) => option.value === 'user-1'
    );
    const formerMemberOption = Array.from(userSelect.options).find(
      (option) => option.value === 'user-2'
    );
    expect(currentMemberOption).toBeDisabled();
    expect(formerMemberOption).not.toBeDisabled();

    fireEvent.change(userSelect, { target: { value: 'user-2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Thêm vào tổ chức' }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/v1/orgs/org-1/members',
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ userId: 'user-2', status: 'active' }),
        })
      )
    );
    expect(await screen.findByRole('status')).toHaveTextContent('Đã thêm người dùng vào tổ chức.');
  });

  it('lets a global admin remove a current member from the selected organization', async () => {
    const org = { id: 'org-1', displayName: 'Organizer One', status: 'active' };
    const users = [
      {
        id: 'user-1',
        displayName: 'Current Member',
        email: 'current@example.test',
        status: 'active',
      },
    ];
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === '/api/v1/identity/organizations') return Promise.resolve([org]);
      if (path === '/api/v1/identity/users') return Promise.resolve(users);
      if (
        path === '/api/v1/orgs/org-1/members/user-1?rowVersion=3' &&
        options?.method === 'DELETE'
      ) {
        return Promise.resolve(undefined);
      }
      if (path === '/api/v1/orgs/org-1/members') {
        return Promise.resolve([{ userId: 'user-1', status: 'active', rowVersion: 3 }]);
      }
      return Promise.resolve([]);
    });

    render(<OrgMembersPage />);

    fireEvent.click(await screen.findByRole('button', { name: 'Gỡ khỏi tổ chức' }));

    await waitFor(() =>
      expect(confirm).toHaveBeenCalledWith(
        expect.objectContaining({
          confirmLabel: 'Gỡ khỏi tổ chức',
          tone: 'danger',
        })
      )
    );
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith('/api/v1/orgs/org-1/members/user-1?rowVersion=3', {
        method: 'DELETE',
      })
    );
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Đã gỡ Current Member khỏi tổ chức.'
    );
    expect(screen.getByText('Đã rời')).toBeInTheDocument();
  });

  it('does not show removal controls to an organizer without global organization management', async () => {
    hasPermission.mockReturnValue(false);
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/v1/identity/organizations') {
        return Promise.resolve([{ id: 'org-1', displayName: 'Organizer One', status: 'active' }]);
      }
      if (path === '/api/v1/identity/users') {
        return Promise.resolve([{ id: 'user-1', displayName: 'Current Member', status: 'active' }]);
      }
      if (path === '/api/v1/orgs/org-1/members') {
        return Promise.resolve([{ userId: 'user-1', status: 'active', rowVersion: 3 }]);
      }
      return Promise.resolve([]);
    });

    render(<OrgMembersPage />);

    expect(await screen.findByText('Danh sách tất cả user (1)')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Gỡ khỏi tổ chức' })).not.toBeInTheDocument();
  });
});
