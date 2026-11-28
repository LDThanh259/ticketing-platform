import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { PermissionsPage } from './PermissionsPage';

const apiFetch = vi.hoisted(() => vi.fn());

vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));

describe('PermissionsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiFetch.mockResolvedValue([
      {
        id: 'p-1',
        key: 'identity.users.read.global',
        module: 'identity',
        scope: 'global',
        description: 'Read users',
        createdAt: '2026-01-01T00:00:00Z',
        isBuiltIn: true,
      },
      {
        id: 'p-2',
        key: 'catalog.events.approve.global',
        module: 'catalog',
        scope: 'global',
        description: 'Approve events',
        createdAt: '2026-01-01T00:00:00Z',
      },
    ]);
  });

  it('renders permissions in a searchable list with scope', async () => {
    render(<PermissionsPage />);

    expect(await screen.findByText('identity.users.read.global')).toBeInTheDocument();
    expect(screen.getAllByText('catalog.events.approve.global').length).toBeGreaterThan(0);
    expect(screen.getAllByText('Toàn hệ thống').length).toBeGreaterThan(0);
    expect(screen.getByRole('table')).toBeInTheDocument();
  });

  it('filters the tree by permission key', async () => {
    render(<PermissionsPage />);

    await screen.findByText('identity.users.read.global');
    fireEvent.change(screen.getByLabelText('Tìm quyền'), { target: { value: 'catalog.events' } });

    await waitFor(() =>
      expect(screen.queryByText('identity.users.read.global')).not.toBeInTheDocument()
    );
    expect(screen.getAllByText('catalog.events.approve.global').length).toBeGreaterThan(0);
  });

  it('keeps seed permissions read-only and opens an edit form for custom permissions', async () => {
    render(<PermissionsPage />);

    await screen.findByText('identity.users.read.global');
    expect(
      screen.queryByRole('button', { name: 'Sửa quyền identity.users.read.global' })
    ).not.toBeInTheDocument();
    fireEvent.click(screen.getAllByRole('button', { name: /Chi tiết/ })[0]);
    fireEvent.click(screen.getByRole('button', { name: 'Sửa' }));

    const key = screen.getByRole('textbox', { name: 'Mã quyền' });
    fireEvent.change(key, { target: { value: 'catalog.events.review.global' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/v1/identity/permissions/p-2',
        expect.objectContaining({
          method: 'PUT',
          body: JSON.stringify({
            key: 'catalog.events.review.global',
            module: 'catalog',
            scope: 'global',
            description: 'Approve events',
          }),
        })
      )
    );
  });

  it('requires confirmation and calls DELETE for an unused custom permission', async () => {
    render(<PermissionsPage />);

    await screen.findByText('catalog.events.approve.global');
    fireEvent.click(screen.getAllByRole('button', { name: /Chi tiết/ })[0]);
    fireEvent.click(screen.getByRole('button', { name: 'Xóa' }));
    expect(screen.getByRole('dialog', { name: 'Xóa quyền tùy chỉnh?' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xóa quyền' }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith('/api/v1/identity/permissions/p-2', {
        method: 'DELETE',
      })
    );
  });

  it('shows API errors and leaves a permission in the catalog when deletion fails', async () => {
    render(<PermissionsPage />);

    await screen.findByText('catalog.events.approve.global');
    fireEvent.click(screen.getAllByRole('button', { name: /Chi tiết/ })[0]);
    fireEvent.click(screen.getByRole('button', { name: 'Xóa' }));
    apiFetch.mockRejectedValueOnce(new Error('Permission is still assigned.'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa quyền' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Permission is still assigned.');
    expect(screen.getAllByText('catalog.events.approve.global').length).toBeGreaterThan(0);
  });
});
