import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuditLogsPage } from './AuditLogsPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
const row = {
  id: 'audit-1',
  actorUserId: 'operator-1',
  action: 'user.lock',
  targetType: 'user',
  targetId: 'user-1',
  metadataJson: '{"reason":"Policy review"}',
  ipAddress: '192.0.2.5',
  userAgent: 'Test browser',
  createdAt: '2026-12-01T10:00:00Z',
};
const response = (items = [row]) => ({
  items,
  totalCount: 45,
  pageNumber: 1,
  pageSize: 15,
  totalPages: 3,
  hasNext: true,
  hasPrevious: false,
});
function latestQuery() {
  return new URL(
    String(apiFetch.mock.calls[apiFetch.mock.calls.length - 1]?.[0]),
    'http://localhost'
  ).searchParams;
}
beforeEach(() => {
  apiFetch.mockReset();
  apiFetch.mockResolvedValue(response());
});

describe('Audit workspace', () => {
  it('only applies drafted filters on submit and resets the page on submit or clear', async () => {
    render(<AuditLogsPage />);
    await screen.findByText('user.lock');
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau (Sau)' }));
    await waitFor(() => expect(latestQuery().get('page')).toBe('2'));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Lọc nhật ký' })).toBeEnabled());
    const beforeTyping = apiFetch.mock.calls.length;
    fireEvent.change(screen.getByRole('textbox', { name: 'Loại thao tác' }), {
      target: { value: '  role.assign  ' },
    });
    fireEvent.change(screen.getByRole('textbox', { name: 'Loại đối tượng' }), {
      target: { value: '  role  ' },
    });
    expect(apiFetch).toHaveBeenCalledTimes(beforeTyping);
    fireEvent.click(screen.getByRole('button', { name: 'Lọc nhật ký' }));
    await waitFor(() => {
      expect(latestQuery().get('page')).toBe('1');
      expect(latestQuery().get('action')).toBe('role.assign');
      expect(latestQuery().get('targetType')).toBe('role');
    });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Lọc nhật ký' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau (Sau)' }));
    await waitFor(() => expect(latestQuery().get('page')).toBe('2'));
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    await waitFor(() => {
      expect(latestQuery().get('page')).toBe('1');
      expect(latestQuery().has('action')).toBe(false);
      expect(latestQuery().has('targetType')).toBe(false);
    });
    expect(screen.getByRole('textbox', { name: 'Loại thao tác' })).toHaveValue('');
    expect(screen.getByRole('textbox', { name: 'Loại đối tượng' })).toHaveValue('');
  });

  it('opens complete details from row data without another request', async () => {
    render(<AuditLogsPage />);
    const table = await screen.findByRole('table', { name: 'Nhật ký hệ thống' });
    fireEvent.click(within(table).getByRole('button', { name: 'Chi tiết' }));
    const dialog = screen.getByRole('dialog', { name: 'Chi tiết nhật ký' });
    expect(within(dialog).getByText('192.0.2.5')).toBeInTheDocument();
    expect(within(dialog).getByText('Test browser')).toBeInTheDocument();
    expect(within(dialog).getByText('{"reason":"Policy review"}')).toBeInTheDocument();
    expect(apiFetch).toHaveBeenCalledTimes(1);
  });

  it('ignores a late response after a newer refresh finishes', async () => {
    let finishOld: (value: unknown) => void = () => {};
    apiFetch
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            finishOld = resolve;
          })
      )
      .mockResolvedValue(response([{ ...row, id: 'audit-new', action: 'role.assign' }]));
    render(<AuditLogsPage />);
    fireEvent.click(screen.getByRole('button', { name: 'Làm mới' }));
    await screen.findByText('role.assign');
    await act(async () => finishOld(response()));
    expect(screen.queryByText('user.lock')).not.toBeInTheDocument();
    expect(screen.getByText('role.assign')).toBeInTheDocument();
  });
});
