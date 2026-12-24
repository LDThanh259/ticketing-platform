import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import CatalogPage from '../catalog/CatalogPage';
import { PermissionGuard } from './PermissionGuard';

const mocks = vi.hoisted(() => ({
  getPublicEventsPaged: vi.fn(),
  auth: { isLoading: false, isAuthenticated: true, sessionError: null as unknown },
}));
vi.mock('./catalogApi', () => ({ catalogApi: { getPublicEventsPaged: mocks.getPublicEventsPaged } }));
vi.mock('./auth', () => ({ useAuth: () => ({
  ...mocks.auth, hasPermission: () => true, hasRole: () => true,
}) }));
vi.mock('../catalog/CatalogHero', () => ({ default: () => null }));

beforeEach(() => {
  vi.clearAllMocks();
  mocks.auth = { isLoading: false, isAuthenticated: true, sessionError: null };
});
afterEach(cleanup);

it('reuses loading, safe error/retry, and empty catalog states', async () => {
  let reject!: (error: Error) => void;
  mocks.getPublicEventsPaged.mockImplementationOnce(() => new Promise((_, fail) => { reject = fail; }));
  render(<MemoryRouter><CatalogPage /></MemoryRouter>);
  const status = screen.getByRole('status');
  expect(status).toBeEmptyDOMElement();
  await waitFor(() => expect(status).toHaveTextContent('Đang tải sự kiện'));
  reject(new Error('secret connection string'));
  expect(await screen.findByRole('alert')).toHaveTextContent('Không thể tải dữ liệu');
  expect(screen.queryByText(/secret/)).not.toBeInTheDocument();
  mocks.getPublicEventsPaged.mockResolvedValueOnce({
    items: [], totalCount: 0, pageNumber: 1, pageSize: 12, totalPages: 1, hasNext: false, hasPrevious: false,
  });
  fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
  expect(await screen.findByText('Chưa tìm thấy sự kiện phù hợp')).toBeInTheDocument();
  expect(mocks.getPublicEventsPaged).toHaveBeenCalledTimes(2);
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

it.each(['loading', 'guest', 'error'])('hides permission-guarded children during %s even if permission helpers return true', (phase) => {
  mocks.auth.isLoading = phase === 'loading';
  mocks.auth.isAuthenticated = phase !== 'guest';
  mocks.auth.sessionError = phase === 'error' ? new Error('offline') : null;
  render(<PermissionGuard permissionKey="identity.users.read.global"><button>Privileged action</button></PermissionGuard>);
  expect(screen.queryByRole('button')).not.toBeInTheDocument();
});
