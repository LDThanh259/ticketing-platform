import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { FeePoliciesPage } from './FeePoliciesPage';
const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
const policy = {
  id: 'fee-1',
  version: 1,
  status: 0,
  effectiveFrom: '2026-11-27T05:17:00Z',
  effectiveTo: null,
  feeType: 'FixedPerOrder',
  percentageRate: null,
  fixedPerOrderMinor: 0,
  minimumFeeMinor: null,
  maximumFeeMinor: null,
  vatEnabled: false,
  vatRate: 0,
  roundingMode: 'HalfUp',
  supportedCurrencies: ['VND'],
  feeBearer: 'Organizer',
  refundFeeRules: { OrganizerCancelled: true, SystemError: true, BuyerRequested: false },
  createdBy: 'admin',
  createdAt: '2026-11-27T05:00:00Z',
  publishedBy: null,
  publishedAt: null,
  changeNote: 'Local fixture',
};
beforeEach(() => {
  vi.clearAllMocks();
  apiFetch.mockImplementation((url: string) =>
    Promise.resolve(
      url.endsWith('/validate')
        ? { valid: true, errors: [] }
        : [policy, { ...policy, id: 'fee-0', status: 2, version: 0 }]
    )
  );
});

describe('Fee policy workspace', () => {
  it('protects a dirty draft when switching versions or creating another draft', async () => {
    render(<FeePoliciesPage />);
    await waitFor(() =>
      expect(screen.getByLabelText('Ghi chú thay đổi')).toHaveValue('Local fixture')
    );
    const note = screen.getByLabelText('Ghi chú thay đổi');
    fireEvent.change(note, { target: { value: 'Keep this draft' } });
    fireEvent.click(screen.getByRole('button', { name: /v0 · bản gốc/ }));
    const confirm = screen.getByRole('dialog', { name: 'Bỏ thay đổi chưa lưu?' });
    fireEvent.click(within(confirm).getByRole('button', { name: 'Tiếp tục soạn' }));
    expect(note).toHaveValue('Keep this draft');
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bản nháp' }));
    expect(screen.getByRole('dialog', { name: 'Bỏ thay đổi chưa lưu?' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Bỏ thay đổi' }));
    expect(screen.getByLabelText('Ghi chú thay đổi')).toHaveValue('');
  });

  it('requires confirmation after server validation before publishing a saved version', async () => {
    render(<FeePoliciesPage />);
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Kiểm tra chính sách' })).toBeEnabled()
    );
    fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra chính sách' }));
    await screen.findByText('Chính sách hợp lệ để xuất bản.');
    fireEvent.click(screen.getByRole('button', { name: 'Xuất bản' }));
    expect(apiFetch.mock.calls.filter(([url]) => String(url).endsWith('/publish'))).toHaveLength(0);
    const dialog = screen.getByRole('dialog', { name: 'Xuất bản chính sách phí?' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận xuất bản' }));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith('/api/admin/fee-policies/fee-1/publish', {
        method: 'POST',
      })
    );
  });

  it('shows publishing failures within the confirmation dialog', async () => {
    apiFetch.mockImplementation((url: string) =>
      url.endsWith('/publish')
        ? Promise.reject(new Error('Phiên bản đã thay đổi'))
        : Promise.resolve(url.endsWith('/validate') ? { valid: true, errors: [] } : [policy])
    );
    render(<FeePoliciesPage />);
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Kiểm tra chính sách' })).toBeEnabled()
    );
    fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra chính sách' }));
    await screen.findByText('Chính sách hợp lệ để xuất bản.');
    fireEvent.click(screen.getByRole('button', { name: 'Xuất bản' }));
    const dialog = screen.getByRole('dialog', { name: 'Xuất bản chính sách phí?' });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận xuất bản' }));
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Phiên bản đã thay đổi');
  });

  it('keeps published versions read only', async () => {
    render(<FeePoliciesPage />);
    fireEvent.click(await screen.findByRole('button', { name: /v0 · bản gốc/ }));
    expect(await screen.findByText('Chính sách phí v0')).toBeInTheDocument();
    expect(screen.queryByLabelText('Ghi chú thay đổi')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Xuất bản' })).not.toBeInTheDocument();
  });
});
