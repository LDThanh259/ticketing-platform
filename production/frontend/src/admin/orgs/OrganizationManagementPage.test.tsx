import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { OrganizationManagementPage } from './OrganizationManagementPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({ useAuth: () => ({ hasPermission: (key: string) => key === 'identity.organizations.manage.global' }) }));

describe('OrganizationManagementPage', () => {
  it('loads full organization DTOs and creates with selected owner', async () => {
    const org = { id: 'org-1', legalName: 'Acme Ltd', displayName: 'Acme', status: 'active', version: 1, slug: 'acme' };
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path.endsWith('owner-candidates')) return Promise.resolve([{ id: 'user-1', displayName: 'Owner', status: 'active' }]);
      if (path === '/api/v1/identity/organizations' && !options) return Promise.resolve([org]);
      if (path === '/api/v1/identity/organizations' && options?.method === 'POST') return Promise.resolve(org);
      return Promise.resolve(undefined);
    });
    render(<OrganizationManagementPage />);
    expect(await screen.findByText('Acme Ltd')).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: 'Tạo tổ chức' })[0]);
    fireEvent.change(screen.getByLabelText('Tên pháp lý'), { target: { value: 'New Ltd' } });
    fireEvent.change(screen.getByLabelText('Tên hiển thị'), { target: { value: 'New' } });
    fireEvent.change(screen.getByLabelText(/Slug/), { target: { value: 'new' } });
    fireEvent.change(screen.getByLabelText('Người sở hữu'), { target: { value: 'user-1' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Tạo tổ chức' })[1]);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/organizations', expect.objectContaining({ method: 'POST', body: expect.stringContaining('user-1') })));
  });

  it('opens the create form in a modal instead of an inline panel', async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path.endsWith('owner-candidates')) return Promise.resolve([{ id: 'user-1', displayName: 'Owner', status: 'active' }]);
      return Promise.resolve([]);
    });
    render(<OrganizationManagementPage />);
    await screen.findByText('Danh sách tổ chức');

    // Không còn panel form nằm cuối trang.
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Tên pháp lý')).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Tạo tổ chức' }));

    const dialog = screen.getByRole('dialog');
    expect(within(dialog).getByLabelText('Tên pháp lý')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Tên hiển thị')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Người sở hữu')).toBeInTheDocument();
  });

  it('renders API errors', async () => {
    apiFetch.mockRejectedValue(new Error('Slug already exists.'));
    render(<OrganizationManagementPage />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Slug already exists.');
  });
});
