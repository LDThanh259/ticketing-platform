import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OutboxPage } from './OutboxPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));
const quarantined = {
  id: 'outbox-1',
  eventType: 'booking.paid',
  aggregateType: 'order',
  aggregateId: 'order-1',
  attempts: 8,
  quarantinedAt: '2026-12-01T10:00:00Z',
  quarantineReason: 'Cổng email không phản hồi',
  lastError: null,
};
function readResponse(url: string) {
  return url.includes('/backlog') ? { backlog: 47 } : { items: [quarantined] };
}
const postCalls = () => apiFetch.mock.calls.filter(([, options]) => options?.method === 'POST');
async function openConfirmation(name: 'Xử lý lại' | 'Bỏ qua có lý do' = 'Xử lý lại') {
  fireEvent.click(await screen.findByRole('button', { name }));
  return screen.getByRole('dialog', {
    name: name === 'Xử lý lại' ? 'Xác nhận xử lý lại sự kiện' : 'Xác nhận bỏ qua sự kiện',
  });
}
function completeConfirmation(dialog: HTMLElement) {
  fireEvent.change(within(dialog).getByRole('textbox', { name: 'Lý do và căn cứ phê duyệt' }), {
    target: { value: '  Đã đối chiếu nguyên nhân và phê duyệt  ' },
  });
  fireEvent.click(within(dialog).getByRole('checkbox'));
}

beforeEach(() => {
  apiFetch.mockReset();
  apiFetch.mockImplementation((url: string, options?: { method?: string }) =>
    Promise.resolve(options?.method === 'POST' ? {} : readResponse(url))
  );
});

describe('Outbox confirmation', () => {
  it('focuses the safe Cancel action and opens or cancels without posting', async () => {
    vi.spyOn(HTMLDialogElement.prototype, 'showModal').mockImplementation(function (
      this: HTMLDialogElement
    ) {
      this.open = true;
      this.querySelector<HTMLElement>('[autofocus]')?.focus();
    });
    render(<OutboxPage />);
    const dialog = await openConfirmation();
    expect(dialog.tagName).toBe('DIALOG');
    expect(within(dialog).getByRole('button', { name: 'Hủy' })).toHaveFocus();
    expect(postCalls()).toHaveLength(0);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Hủy' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(postCalls()).toHaveLength(0);
  });

  it.each(['Xử lý lại', 'Bỏ qua có lý do'] as const)(
    'retains reason and confirmation before %s and preserves the original payload',
    async (name) => {
      render(<OutboxPage />);
      const dialog = await openConfirmation(name);
      const confirm = within(dialog).getByRole('button', { name: 'Xác nhận' });
      expect(confirm).toBeDisabled();
      fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: '   ' } });
      fireEvent.click(within(dialog).getByRole('checkbox'));
      expect(confirm).toBeDisabled();
      fireEvent.change(within(dialog).getByRole('textbox'), {
        target: { value: '  Đã kiểm tra và được phê duyệt  ' },
      });
      expect(confirm).toBeEnabled();
      fireEvent.click(confirm);
      await waitFor(() =>
        expect(apiFetch).toHaveBeenCalledWith(
          `/api/v1/outbox/quarantine/outbox-1/${name === 'Xử lý lại' ? 'replay' : 'dismiss'}`,
          {
            method: 'POST',
            body: JSON.stringify({ reason: 'Đã kiểm tra và được phê duyệt' }),
          }
        )
      );
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    }
  );

  it('locks duplicate submissions immediately until the operation completes', async () => {
    let finish: (value: unknown) => void = () => {};
    apiFetch.mockImplementation((url: string, options?: { method?: string }) =>
      options?.method === 'POST'
        ? new Promise((resolve) => {
            finish = resolve;
          })
        : Promise.resolve(readResponse(url))
    );
    render(<OutboxPage />);
    const dialog = await openConfirmation();
    completeConfirmation(dialog);
    const form = within(dialog).getByRole('textbox').closest('form')!;
    act(() => {
      fireEvent.submit(form);
      fireEvent.submit(form);
    });
    expect(postCalls()).toHaveLength(1);
    expect(within(dialog).getByRole('button', { name: 'Đang xử lý…' })).toBeDisabled();
    await act(async () => finish({}));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });

  it('keeps a failed operation and its draft evidence inside the open dialog', async () => {
    apiFetch.mockImplementation((url: string, options?: { method?: string }) =>
      options?.method === 'POST'
        ? Promise.reject(new Error('Sự kiện vừa được xử lý ở nơi khác'))
        : Promise.resolve(readResponse(url))
    );
    render(<OutboxPage />);
    const dialog = await openConfirmation('Bỏ qua có lý do');
    completeConfirmation(dialog);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xác nhận' }));
    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Sự kiện vừa được xử lý ở nơi khác'
    );
    expect(within(dialog).getByRole('textbox')).toHaveValue(
      '  Đã đối chiếu nguyên nhân và phê duyệt  '
    );
    expect(within(dialog).getByRole('checkbox')).toBeChecked();
    expect(within(dialog).getByRole('button', { name: 'Xác nhận' })).toBeEnabled();
  });
});
