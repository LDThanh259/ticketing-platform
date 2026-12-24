import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrdersPage } from './OrdersPage';

const { apiFetch, permissions } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  permissions: new Set<string>(),
}));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    hasPermission: (key: string) => permissions.has(key),
    session: { isMfa: true },
  }),
}));
vi.mock('../organizer/EventWorkspace', () => ({ default: () => null }));
vi.mock('../organizer/OrganizerLayout', () => ({ default: () => null, ORGANIZER_NAV_ROUTES: {} }));
const order = (patch: Record<string, unknown> = {}) => ({
  orderId: 'order-1',
  eventName: 'Concert',
  status: 'Expired',
  amountMinor: 450000,
  currency: 'VND',
  expiresAt: '2026-11-27T06:55:00Z',
  createdAt: '2026-11-27T06:40:00Z',
  paidAt: null,
  showStartAt: null,
  ticketQuantity: 3,
  issuedTickets: 1,
  paymentProvider: 'PayPal',
  paymentStatus: 'Paid',
  hasPaymentAttempt: true,
  ...patch,
});
function open(items = [order()], props: { eventId?: string; organizerManagement?: boolean } = {}) {
  apiFetch.mockResolvedValue({ items, total: items.length });
  return render(
    <MemoryRouter>
      <div className="admin-theme-workspace">
        <OrdersPage {...props} />
      </div>
    </MemoryRouter>
  );
}

beforeEach(() => {
  vi.clearAllMocks();
  permissions.clear();
});

describe('Admin orders', () => {
  it('keeps expired order, captured payment and issued ticket quantity independent', async () => {
    open();
    const table = await screen.findByRole('table', { name: 'Danh sách đơn hàng' });
    await within(table).findByText('Hết hạn');
    expect(within(table).getByText('Đã thu tiền')).toBeInTheDocument();
    expect(within(table).getByText('Đã phát hành 1/3')).toBeInTheDocument();
  });

  it('uses payment attempt evidence for no-session and handles missing and unknown statuses', async () => {
    open([
      order({
        orderId: 'none',
        hasPaymentAttempt: false,
        paymentProvider: 'PayPal',
        paymentStatus: 'Paid',
      }),
      order({
        orderId: 'missing',
        hasPaymentAttempt: true,
        paymentProvider: null,
        paymentStatus: null,
      }),
      order({ orderId: 'unknown', status: 'FutureState', paymentStatus: 'FuturePayment' }),
    ]);
    const table = await screen.findByRole('table');
    await within(table).findByText('Chưa tạo phiên');
    expect(within(table).getByText('Chưa có dữ liệu')).toBeInTheDocument();
    expect(within(table).getByText('Không nhận diện (FutureState)')).toBeInTheDocument();
    expect(within(table).getByText('Không nhận diện (FuturePayment)')).toBeInTheDocument();
  });

  it('opens basic details from the existing row without another API request', async () => {
    open();
    const table = await screen.findByRole('table');
    fireEvent.click(await within(table).findByRole('button', { name: 'Chi tiết đơn order-1' }));
    const dialog = screen.getByRole('dialog', { name: 'Chi tiết đơn #order-1' });
    expect(within(dialog).getByText('1 / 3')).toBeInTheDocument();
    expect(within(dialog).getByText('Đã thu tiền')).toBeInTheDocument();
    expect(apiFetch).toHaveBeenCalledTimes(1);
  });

  it('keeps operating actions behind the order detail and supports safe cancellation', async () => {
    permissions.add('ticketing.tickets.issue.global');
    open([order({ status: 'Paid' })]);
    const table = await screen.findByRole('table');
    fireEvent.click(await within(table).findByRole('button', { name: 'Chi tiết đơn order-1' }));
    fireEvent.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Phát hành vé còn thiếu' })
    );
    const confirmation = screen.getByRole('dialog', { name: 'Phát hành vé cho đơn đã thanh toán' });
    expect(within(confirmation).getByRole('button', { name: 'Xác nhận thực hiện' })).toBeDisabled();
    fireEvent.click(within(confirmation).getByRole('button', { name: 'Hủy' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(apiFetch.mock.calls.some(([, options]) => options?.method === 'POST')).toBe(false);
  });

  it('shows an operating failure inside the still-open confirmation dialog', async () => {
    permissions.add('ticketing.tickets.issue.global');
    open([order({ status: 'Paid' })]);
    apiFetch.mockImplementation((_url: string, options?: { method?: string }) =>
      options?.method === 'POST'
        ? Promise.reject(new Error('Không thể phát hành vé'))
        : Promise.resolve({ items: [order({ status: 'Paid' })], total: 1 })
    );
    const table = await screen.findByRole('table');
    fireEvent.click(await within(table).findByRole('button', { name: 'Chi tiết đơn order-1' }));
    fireEvent.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Phát hành vé còn thiếu' })
    );
    const dialog = screen.getByRole('dialog', { name: 'Phát hành vé cho đơn đã thanh toán' });
    fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Đã đối chiếu' } });
    fireEvent.click(within(dialog).getByRole('checkbox'));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận thực hiện' }));
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Không thể phát hành vé');
  });

  it('retains manual confirmation eligibility and the organizer scoped endpoint', async () => {
    permissions.add('financial.payments.confirm.manual.org');
    open([order({ status: 'PendingPayment', hasPaymentAttempt: false })], { eventId: 'event-1' });
    await screen.findByRole('button', { name: 'Xác nhận tiền đã nhận' });
    expect(apiFetch.mock.calls[0][0]).toMatch(/^\/api\/catalog\/events\/mine\/event-1\/orders\?/);
    // V2: organizer có bảng trên desktop (ẩn dưới md), thẻ có thao tác trên mobile.
    expect(screen.getByRole('table')).toBeInTheDocument();
  });

  it('resets the result page when a server status filter changes', async () => {
    open();
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('Trạng thái'), { target: { value: 'Paid' } });
    await waitFor(() =>
      expect(apiFetch.mock.calls.some(([url]) => String(url).includes('status=Paid&page=1'))).toBe(
        true
      )
    );
  });
});
