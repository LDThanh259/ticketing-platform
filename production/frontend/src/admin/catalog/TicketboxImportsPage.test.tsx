import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiFetch } from '../../shared/apiClient.v2';
import TicketboxImportsPage from './TicketboxImportsPage';
import { chooseArcSelectOption } from '../../test/selectRadix';

vi.mock('../../shared/apiClient.v2', () => ({ apiFetch: vi.fn() }));
const request = vi.mocked(apiFetch);
const event = {
  eventId: 'abc',
  sourceId: '26948',
  datasetId: 'batch',
  title: 'Loạn Triều',
  sourceStatus: 'complete',
  eventStatus: 2,
  shows: 1,
  ticketTypes: 1,
};
const row = {
  eventId: 'abc',
  sourceId: '26948',
  ticketName: 'VIP',
  issues: ['missing_bucket'],
  capacity: 50,
};
const report = {
  items: [event],
  inventory: [row],
  page: 1,
  pageSize: 10,
  batches: [{ datasetId: 'batch', count: 11 }],
  totals: { total: 11, partial: 0, unverified: 0, published: 11 },
};

function open() {
  render(
    <MemoryRouter initialEntries={['/admin/imports']}>
      <TicketboxImportsPage />
    </MemoryRouter>
  );
}

describe('Ticketbox import dashboard', () => {
  beforeEach(() => {
    request.mockReset();
    request.mockResolvedValue(report);
  });

  it('separates completed imports from inventory issues and opens the existing review page', async () => {
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Xem Loạn Triều' }));
    const dialog = within(screen.getByRole('dialog'));
    expect(dialog.getByText('Đã nhập')).toBeInTheDocument();
    expect(dialog.getByText('Thiếu quỹ vé')).toBeInTheDocument();
    expect(dialog.getByRole('link', { name: 'Mở sự kiện' })).toHaveAttribute(
      'href',
      '/admin/event-review?eventId=abc'
    );
    expect(request).toHaveBeenCalledOnce();
    expect(request.mock.calls[0][1]).not.toHaveProperty('method');
  });

  it.each([
    { inventory: null },
    { inventory: [] },
    { inventory: [{ ...row, sourceId: 'other', issues: [] }] },
    { inventory: [{ ...row, eventId: 'other', issues: [] }] },
  ])('does not mark missing or unrelated inventory as healthy (%#)', async ({ inventory }) => {
    request.mockResolvedValue({ ...report, inventory });
    open();
    expect(await screen.findByText('Thiếu dữ liệu')).toBeInTheDocument();
    expect(screen.queryByText('Khớp tồn kho')).not.toBeInTheDocument();
  });

  it('uses server pagination and resets page when filters change', { timeout: 60000 }, async () => {
    open();
    fireEvent.click(await screen.findByRole('button', { name: /Trang sau/ }));
    await waitFor(() => expect(request.mock.lastCall?.[0]).toContain('page=2'));
    // Radix Select: chọn bằng bàn phím (fireEvent.change không đổi được giá trị).
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Đợt nhập' }),
      'batch (11)',
    );
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Trạng thái' }),
      'Đã xuất bản',
    );
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: '26948' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tìm sự kiện' }));
    await waitFor(() =>
      expect(request.mock.lastCall?.[0]).toBe(
        '/api/catalog/imports/dashboard?page=1&datasetId=batch&status=published&search=26948'
      )
    );
    fireEvent.click(screen.getByText('Xóa lọc'));
    await waitFor(() =>
      expect(request.mock.lastCall?.[0]).toBe('/api/catalog/imports/dashboard?page=1')
    );
  });

  it('does not audit a partial draft', async () => {
    request.mockResolvedValue({
      ...report,
      items: [{ ...event, sourceStatus: 'partial', eventStatus: 0 }],
    });
    open();
    fireEvent.click(await screen.findByRole('button', { name: 'Xem Loạn Triều' }));
    expect(within(screen.getByRole('dialog')).getByText(/checkpoint/)).toBeInTheDocument();
    expect(screen.queryByText('1 dòng lỗi')).not.toBeInTheDocument();
  });

  it('clears old results on errors and lets the operator retry', async () => {
    request
      .mockResolvedValueOnce({ ...report, inventory: [{ ...row, issues: [] }] })
      .mockRejectedValueOnce(new Error('unavailable'))
      .mockResolvedValueOnce({ ...report, items: [] });
    open();
    await screen.findByText('Khớp tồn kho');
    fireEvent.click(screen.getByText('Làm mới'));
    await screen.findByRole('alert');
    expect(screen.queryByText('Khớp tồn kho')).not.toBeInTheDocument();
    fireEvent.click(screen.getByText('Thử lại'));
    expect(await screen.findByText('Chưa có sự kiện Ticketbox')).toBeInTheDocument();
  });
});
