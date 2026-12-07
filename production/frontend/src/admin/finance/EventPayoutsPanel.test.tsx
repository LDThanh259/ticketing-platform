import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { EventPayoutsPanel } from './EventPayoutsPanel';
const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
vi.mock('../../shared/auth', () => ({ useAuth: () => ({ session: { isMfa: true } }) }));
const summary = {
  eventId: 'event-1',
  title: 'Concert',
  currency: 'VND',
  version: 'version-1',
  totalOrders: 2,
  outstandingAmountMinor: 900000,
  confirmedAmountMinor: 0,
  unknownOrderCount: 0,
  groups: [{ status: 'PayoutScheduled', orderCount: 2, amountMinor: 900000, canTransition: true }],
  orders: { total: 0, page: 1, pageSize: 25, items: [] },
};
beforeEach(() => {
  vi.clearAllMocks();
  apiFetch.mockImplementation((url: string, options?: { method?: string }) =>
    Promise.resolve(
      options?.method === 'POST'
        ? { orderCount: 2, amountMinor: 900000, currency: 'VND' }
        : url.includes('/payout?')
          ? summary
          : { items: [], total: 0 }
    )
  );
});

describe('Event payout confirmation', () => {
  it('preserves preview evidence and required payout reference in the native confirmation dialog', async () => {
    render(
      <MemoryRouter initialEntries={['/admin/payouts?scope=event&eventId=event-1']}>
        <EventPayoutsPanel onBusyChange={() => {}} />
      </MemoryRouter>
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận đã chi trả' }));
    const dialog = screen.getByRole('dialog', { name: 'Xác nhận đã chi trả' });
    expect(within(dialog).getByRole('button', { name: 'Xác nhận đã chi trả' })).toBeDisabled();
    fireEvent.change(within(dialog).getByRole('textbox', { name: /Mã giao dịch/ }), {
      target: { value: 'BANK-001' },
    });
    fireEvent.click(within(dialog).getByRole('checkbox'));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận đã chi trả' }));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith('/api/admin/financial/events/event-1/payout/confirm', {
        method: 'POST',
        body: JSON.stringify({
          expectedVersion: 'version-1',
          expectedOrderCount: 2,
          expectedAmountMinor: 900000,
          referenceId: 'BANK-001',
        }),
      })
    );
  });

  it('cancels the confirmation without sending an operation', async () => {
    render(
      <MemoryRouter initialEntries={['/admin/payouts?scope=event&eventId=event-1']}>
        <EventPayoutsPanel onBusyChange={() => {}} />
      </MemoryRouter>
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận đã chi trả' }));
    fireEvent.click(screen.getByRole('button', { name: 'Hủy thao tác' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(apiFetch.mock.calls.some(([, options]) => options?.method === 'POST')).toBe(false);
  });
});
