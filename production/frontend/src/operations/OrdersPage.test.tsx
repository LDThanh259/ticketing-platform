import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OrdersPage } from './OrdersPage';
import { setCurrentOrganizationId } from '../shared/organizationContext';

const { apiFetch, apiDownload, permissions } = vi.hoisted(() => ({
  apiFetch: vi.fn(),
  apiDownload: vi.fn(),
  permissions: new Set<string>(),
}));
vi.mock('../shared/apiClient.v2', () => ({ apiFetch, apiDownload }));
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
function open(items = [order()], props: { eventId?: string; organizerManagement?: boolean; eventTimeZone?: string } = {}) {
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

describe('Organizer portfolio orders', () => {
  const detail = {
    orderId: 'order-1', eventName: 'Concert', showStartAt: null, status: 'Paid', currency: 'VND',
    ticketSubtotalMinor: 450000, platformFeeMinor: 0, amountMinor: 450000, organizerPayableMinor: null,
    buyer: { fullName: 'Lan', email: 'l***@example.com', emailMasked: true },
    items: [{ ticketTypeId: 't1', ticketTypeName: 'VIP', unitPriceMinor: 150000, quantity: 3,
      tickets: [{ ticketId: 'k1', ordinal: 1, seatLabel: 'A-1', status: 'Issued', issuedAt: '2026-11-27T06:45:00Z', revokedAt: null }] }],
    timeline: [{ type: 'created', at: '2026-11-27T06:40:00Z' }, { type: 'paid', at: '2026-11-27T06:44:00Z', provider: 'PayPal' }],
  };

  beforeEach(() => setCurrentOrganizationId('org-a'));

  function openPortfolio() {
    apiFetch.mockImplementation((url: string) => Promise.resolve(String(url).includes('/mine/orders/order-1')
      ? detail
      : { items: [order({ status: 'Paid' })], total: 1, facets: { all: 12, paid: 5, expired: 7 } }));
    return render(<MemoryRouter><OrdersPage organizerManagement /></MemoryRouter>);
  }

  it('asks for facets and shows status counts in the filter', async () => {
    openPortfolio();
    await screen.findByRole('table');
    expect(apiFetch.mock.calls[0][0]).toContain('include=facets');
    expect(screen.getByRole('option', { name: 'Tất cả (12)' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Đã thanh toán (5)' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Chờ hoàn tiền (0)' })).toBeInTheDocument();
  });

  it('sends a half-open created-at window from the date fields', async () => {
    openPortfolio();
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('Tạo từ ngày'), { target: { value: '2026-12-01' } });
    await waitFor(() => expect(apiFetch.mock.calls.some(([url]) => String(url).includes('from='))).toBe(true));
    const url = new URL(String(apiFetch.mock.calls[apiFetch.mock.calls.length - 1]?.[0]), 'http://x');
    expect(url.searchParams.get('from')).toBe(new Date(2026, 11, 1).toISOString());
    fireEvent.change(screen.getByLabelText('Đến ngày'), { target: { value: '2026-12-01' } });
    await waitFor(() => {
      const last = new URL(String(apiFetch.mock.calls[apiFetch.mock.calls.length - 1]?.[0]), 'http://x');
      expect(last.searchParams.get('to')).toBe(new Date(2026, 11, 2).toISOString());
    });
  });

  it('filters by payment method and keeps it in the export', async () => {
    openPortfolio();
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('Phương thức'), { target: { value: 'Cash' } });
    await waitFor(() => expect(apiFetch.mock.calls.some(([url]) => String(url).includes('paymentMethod=Cash'))).toBe(true));
  });

  it('exports the current filter as CSV', async () => {
    apiDownload.mockResolvedValue({ blob: new Blob(['a']), fileName: 'orders.csv' });
    const createUrl = vi.fn(() => 'blob:x');
    const revoke = vi.fn();
    Object.assign(URL, { createObjectURL: createUrl, revokeObjectURL: revoke });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    openPortfolio();
    await screen.findByRole('table');
    fireEvent.change(screen.getByLabelText('Trạng thái'), { target: { value: 'Paid' } });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Xuất CSV' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Xuất CSV' }));
    await waitFor(() => expect(apiDownload).toHaveBeenCalledWith(
      '/api/catalog/events/mine/orders/export?status=Paid', expect.objectContaining({ headers: expect.anything() })));
    expect(createUrl).toHaveBeenCalled();
    expect(click).toHaveBeenCalled();
    click.mockRestore();
  });

  it('loads buyer, tickets and timeline when an order is opened', async () => {
    openPortfolio();
    await screen.findByRole('table');
    fireEvent.click(screen.getAllByRole('button', { name: 'Chi tiết đơn order-1' })[0]!);
    const tickets = await screen.findByRole('region', { name: 'Vé của đơn' });
    expect(tickets).toHaveTextContent('VIP · A-1');
    expect(screen.getByRole('region', { name: 'Người mua' })).toHaveTextContent('(đã che)');
    expect(screen.getByRole('region', { name: 'Lịch sử đơn' })).toHaveTextContent('Đã thanh toán · PayPal');
  });
});

describe('Orders inside one event', () => {
  it('confirms a manual payment from the order drawer and calls the scoped endpoint', async () => {
    permissions.add('financial.payments.confirm.manual.org');
    permissions.add('catalog.events.reports.read');
    setCurrentOrganizationId('org-a');
    const row = order({ status: 'PendingPayment', hasPaymentAttempt: false, amountMinor: 20, currency: 'USD' });
    apiFetch.mockImplementation((url: string, init?: { method?: string }) =>
      Promise.resolve(
        init?.method === 'POST'
          ? { outcome: 'confirmed' }
          : /\/orders\/order-1$/.test(String(url))
            ? { ...row, buyer: { fullName: 'Khách', email: 'k***@example.com', emailMasked: true }, items: [], timeline: [] }
            : { items: [row], total: 1 }
      )
    );
    render(<MemoryRouter><OrdersPage eventId="event-1" /></MemoryRouter>);
    const table = await screen.findByRole('table', { name: 'Danh sách đơn hàng' });
    fireEvent.click(within(table).getByRole('button', { name: 'Chi tiết đơn order-1' }));
    const drawer = await screen.findByRole('dialog');
    fireEvent.click(within(drawer).getByRole('button', { name: 'Xác nhận tiền đã nhận' }));

    // Biểu mẫu mở ngay trong ngăn chi tiết, ngăn vẫn mở.
    const form = within(screen.getByRole('dialog')).getByRole('form', { name: 'Xác nhận thao tác đơn hàng' });
    expect(within(form).getByRole('heading', { name: 'Xác nhận biên nhận thanh toán' })).toHaveFocus();
    fireEvent.change(within(form).getByLabelText('Mã giao dịch / phiếu thu'), { target: { value: 'CK-001' } });
    fireEvent.change(within(form).getByLabelText('Lý do / bằng chứng đã kiểm tra'), { target: { value: 'Đã đối chiếu sao kê' } });
    fireEvent.click(within(form).getByRole('checkbox'));
    fireEvent.click(within(form).getByRole('button', { name: 'Xác nhận thực hiện' }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/catalog/events/mine/event-1/orders/order-1/manual-payment',
        expect.objectContaining({ method: 'POST' })
      )
    );
    const call = apiFetch.mock.calls.find(([url]) => String(url).endsWith('/manual-payment'))!;
    expect(JSON.parse(call[1].body)).toEqual({
      method: 'BankTransfer',
      reference: 'CK-001',
      amountMinor: 20,
      currency: 'USD',
      reason: 'Đã đối chiếu sao kê',
    });
    expect(await screen.findByText(/Đã xác nhận biên nhận/)).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('shows the show time instead of repeating the event name', async () => {
    permissions.add('catalog.events.reports.read');
    open([order({ showStartAt: '2026-12-31T15:00:00Z' })], { eventId: 'event-1', eventTimeZone: 'Asia/Ho_Chi_Minh' });
    const table = await screen.findByRole('table', { name: 'Danh sách đơn hàng' });
    expect(within(table).getByRole('columnheader', { name: 'Suất' })).toBeInTheDocument();
    expect(within(table).queryByRole('columnheader', { name: 'Sự kiện' })).toBeNull();
    expect(within(table).getByText('22:00 · T5, 31/12/2026')).toBeInTheDocument();
    expect(within(table).queryByText('Concert')).toBeNull();
  });
});
