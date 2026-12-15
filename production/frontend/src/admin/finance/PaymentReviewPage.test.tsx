import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../../shared/apiTypes';
import { chooseArcSelectOption } from '../../test/selectRadix';
import { PaymentReviewPage } from './PaymentReviewPage';

const { apiFetch, auth } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  auth: { isMfa: true, privilegedMfaRequired: true, permissions: new Set<string>() },
}));
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({ hasPermission: (key: string) => auth.permissions.has(key), session: auth }),
}));
const item = {
  exceptionId: 'exception-1',
  paymentAttemptId: 'attempt-1',
  orderId: 'order-1',
  type: 'PaymentRequiresManualReview',
  status: 'Pending',
  reason: null,
  amountMinor: 450000,
  actualAmountMinor: null,
  actualCurrency: null,
  provider: 'PayPal',
  providerEventKey: null,
  currency: 'VND',
  providerReference: 'provider-ref',
  providerRefundReference: null,
  requiresManualReview: true,
  paymentAttemptRequiresManualReview: true,
  paymentStatus: 'Paid',
  reconciliationAttempts: 0,
  reconciliationNote: null,
  manualReviewAcknowledgedAt: null,
  manualReviewAcknowledgedBy: null,
  createdAt: '2026-11-27T06:55:00Z',
};
const response = (items = [item], total = items.length) => ({
  items,
  total,
  page: 1,
  pageSize: 25,
});
beforeEach(() => {
  vi.clearAllMocks();
  auth.isMfa = true;
  auth.privilegedMfaRequired = true;
  auth.permissions = new Set([
    'financial.payments.review.global',
    'financial.payments.refund.global',
  ]);
  apiFetch.mockResolvedValue(response());
});

describe('Payment review', () => {
  it('distinguishes the default empty queue from a filtered empty result', { timeout: 60000 }, async () => {
    apiFetch.mockResolvedValue(response([]));
    render(<PaymentReviewPage />);
    await screen.findByText('Không có khoản thanh toán cần rà soát');
    expect(screen.queryByRole('button', { name: 'Xóa bộ lọc' })).not.toBeInTheDocument();
    expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();
    // Radix Select: chọn option “Sai lệch số tiền” (= AmountMismatch) bằng bàn phím.
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại ngoại lệ' }),
      'Sai lệch số tiền',
    );
    await screen.findByText('Không có kết quả phù hợp');
    fireEvent.click(screen.getByRole('button', { name: 'Xóa bộ lọc' }));
    await screen.findByText('Không có khoản thanh toán cần rà soát');
    expect(screen.queryByRole('button', { name: 'Xóa bộ lọc' })).not.toBeInTheDocument();
  });

  it('sends only supported API filters and resets pagination when they change', { timeout: 60000 }, async () => {
    apiFetch.mockResolvedValue(response([item], 50));
    render(<PaymentReviewPage />);
    await screen.findByText('Đơn order-1');
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau (Sau)' }));
    await waitFor(() =>
      expect(apiFetch.mock.calls.some(([url]) => String(url).includes('page=2'))).toBe(true)
    );
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại ngoại lệ' }),
      'Sai lệch số tiền',
    );
    await waitFor(() =>
      expect(
        apiFetch.mock.calls.some(
          ([url]) => String(url).includes('page=1') && String(url).includes('type=AmountMismatch')
        )
      ).toBe(true)
    );
    expect(screen.getByText('50 khoản thanh toán · Trang 1/2')).toBeInTheDocument();
  });

  it('shows an API failure without claiming the queue is empty', async () => {
    apiFetch.mockRejectedValue(new ApiError(500, 'Máy chủ không phản hồi'));
    render(<PaymentReviewPage />);
    expect(await screen.findByRole('alert', { name: '' })).toHaveTextContent(
      'Máy chủ không phản hồi'
    );
    expect(screen.queryByText('Không có khoản thanh toán cần rà soát')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Thử lại' })).toBeInTheDocument();
  });

  it('requires permission and MFA before exposing operations', async () => {
    auth.isMfa = false;
    const { rerender } = render(<PaymentReviewPage />);
    await screen.findByText('Đơn order-1');
    expect(screen.getByRole('status')).toHaveTextContent('MFA');
    expect(screen.queryByRole('button', { name: /Đối soát lại/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Yêu cầu hoàn toàn bộ/ })).not.toBeInTheDocument();
    auth.isMfa = true;
    auth.permissions.clear();
    rerender(<PaymentReviewPage />);
    expect(screen.queryByRole('button', { name: /Đối soát lại/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Đã tiếp nhận, ngừng/ })).not.toBeInTheDocument();
  });

  it('locks operation submissions immediately until the request finishes', async () => {
    let finish: (value: unknown) => void = () => {};
    apiFetch.mockImplementation((_url: string, options?: { method?: string }) =>
      options?.method === 'POST'
        ? new Promise((resolve) => {
            finish = resolve;
          })
        : Promise.resolve(response())
    );
    render(<PaymentReviewPage />);
    const reconcile = await screen.findByRole('button', {
      name: 'Đối soát lại với cổng thanh toán',
    });
    fireEvent.click(reconcile);
    fireEvent.click(reconcile);
    expect(apiFetch.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1);
    expect(screen.getByRole('button', { name: /Đã tiếp nhận, ngừng/ })).toBeDisabled();
    await act(async () => finish({ outcome: 'Settled', providerStatus: 'Paid' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Provider xác nhận thanh toán thành công'
    );
  });

  it('keeps acknowledgement separate from settlement and sends its supported payload', async () => {
    apiFetch.mockImplementation((_url: string, options?: { method?: string }) =>
      Promise.resolve(options?.method === 'POST' ? {} : response())
    );
    render(<PaymentReviewPage />);
    fireEvent.click(
      await screen.findByRole('button', { name: 'Đã tiếp nhận, ngừng nhắc mục này' })
    );
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/admin/payment-exceptions/exception-1/acknowledgement',
        {
          method: 'POST',
          body: JSON.stringify({ acknowledged: true }),
        }
      )
    );
    expect(await screen.findByRole('status')).toHaveTextContent('Payment vẫn chờ đối soát');
  });

  it('retains full refund reason, override evidence and idempotency key', async () => {
    apiFetch.mockImplementation((_url: string, options?: { method?: string }) =>
      Promise.resolve(options?.method === 'POST' ? { requiresManualReview: true } : response())
    );
    render(<PaymentReviewPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Yêu cầu hoàn toàn bộ' }));
    fireEvent.change(screen.getByLabelText('Lý do xử lý'), {
      target: { value: 'Đã kiểm tra với khách' },
    });
    fireEvent.click(screen.getByRole('checkbox', { name: /Cho phép hoàn dù vé đã check-in/ }));
    expect(screen.getByRole('button', { name: 'Xác nhận yêu cầu hoàn' })).toBeDisabled();
    fireEvent.change(screen.getByLabelText('Lý do ghi đè check-in'), {
      target: { value: 'Phê duyệt ngoại lệ' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận yêu cầu hoàn' }));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/admin/payments/attempt-1/refunds',
        expect.objectContaining({
          method: 'POST',
          headers: { 'Idempotency-Key': expect.any(String) },
          body: JSON.stringify({
            reason: 'Đã kiểm tra với khách',
            refundReason: 'SystemError',
            overrideCheckedIn: true,
            overrideReason: 'Phê duyệt ngoại lệ',
          }),
        })
      )
    );
    expect(await screen.findByRole('status')).toHaveTextContent('vẫn cần rà soát thủ công');
  });

  it('permits operations when privileged MFA policy is explicitly disabled', async () => {
    auth.isMfa = false;
    auth.privilegedMfaRequired = false;
    render(<PaymentReviewPage />);
    expect(
      await screen.findByRole('button', { name: 'Đối soát lại với cổng thanh toán' })
    ).toBeEnabled();
    expect(
      screen.queryByText('Cần xác thực MFA trước khi đối soát, tiếp nhận hoặc hoàn tiền.')
    ).not.toBeInTheDocument();
  });

  it('ignores a late response for the previous filter', { timeout: 60000 }, async () => {
    let finishOld: (value: unknown) => void = () => {};
    apiFetch
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            finishOld = resolve;
          })
      )
      .mockResolvedValue(response([]));
    render(<PaymentReviewPage />);
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Trạng thái' }),
      'Đã xử lý',
    );
    await screen.findByText('Không có kết quả phù hợp');
    await act(async () => finishOld(response()));
    expect(screen.queryByText('Đơn order-1')).not.toBeInTheDocument();
  });
});
