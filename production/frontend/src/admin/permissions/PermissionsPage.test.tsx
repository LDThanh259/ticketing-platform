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

  it('renders permissions as module and scope tree nodes', async () => {
    render(<PermissionsPage />);

    expect(await screen.findByText('identity.users.read.global')).toBeInTheDocument();
    expect(screen.getByText('catalog.events.approve.global')).toBeInTheDocument();
    expect(screen.getAllByText('global').length).toBeGreaterThan(0);
    expect(screen.getByRole('tree')).toHaveAttribute('aria-label', 'Cây permission');
  });

  it('filters the tree by permission key', async () => {
    render(<PermissionsPage />);

    await screen.findByText('identity.users.read.global');
    fireEvent.change(screen.getByLabelText('Tìm permission'), { target: { value: 'catalog.events' } });

    await waitFor(() => expect(screen.queryByText('identity.users.read.global')).not.toBeInTheDocument());
    expect(screen.getByText('catalog.events.approve.global')).toBeInTheDocument();
  });
});
