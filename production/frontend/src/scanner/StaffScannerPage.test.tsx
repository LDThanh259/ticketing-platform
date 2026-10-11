import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { StaffScannerPage } from './StaffScannerPage';

const SHOW = '11111111-1111-4111-8111-111111111111';
const GATE = '22222222-2222-4222-8222-222222222222';
const TOKEN = 'header.payload.signature';
const SCOPE = {
  assignmentId: 'assignment-1', showId: SHOW, gateId: GATE, gateCode: 'A', gateName: 'Cổng A',
};

const raw = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const problem = (status: number, errorCode: string, extra: Record<string, unknown> = {}) =>
  raw({ error: 'Conflict', errorCode, ...extra }, status);

const fetchMock = vi.fn();
beforeEach(() => {
  document.cookie = 'XSRF-TOKEN=test-csrf; path=/';
  vi.stubGlobal('fetch', fetchMock);
  vi.stubGlobal('crypto', { ...globalThis.crypto, randomUUID: () => 'key-fixed-for-test' });
  fetchMock.mockReset();
  fetchMock.mockResolvedValueOnce(raw({ items: [SCOPE] }));
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

const postCalls = () => fetchMock.mock.calls
  .map((call) => ({ url: String(call[0]), init: call[1] as RequestInit | undefined }))
  .filter((call) => call.url.endsWith('/api/admission/check-ins'));

const idempotencyKeyOf = (call: { init?: RequestInit }) =>
  new Headers(call.init?.headers).get('Idempotency-Key');

async function enterManualToken(token = TOKEN) {
  const cameraButton = await screen.findByRole('button', { name: 'Mở camera quét vé' });
  await waitFor(() => expect((cameraButton as HTMLButtonElement).disabled).toBe(false));
  fireEvent.click(screen.getByText(/Không mở được camera/));
  const field = await screen.findByLabelText('Nội dung mã QR');
  fireEvent.change(field, { target: { value: token } });
  fireEvent.click(screen.getByRole('button', { name: 'Gửi mã để kiểm tra' }));
}

describe('StaffScannerPage', () => {
  it('loads the assigned scope and displays the server accepted result', async () => {
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-1', showId: SHOW, gateId: GATE, seatLabel: 'B-3', sectionId: 'section-1',
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await enterManualToken();

    expect(await screen.findByText('Vào cổng')).toBeTruthy();
    expect(screen.getByText('Ghế: B-3')).toBeTruthy();
    const [call] = postCalls();
    expect(JSON.parse(String(call.init?.body))).toEqual({ showId: SHOW, gateId: GATE, qrToken: TOKEN });
  });

  it('does not infer GA from a null seat snapshot', async () => {
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-1', showId: SHOW, gateId: GATE, seatLabel: null, sectionId: null,
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText('Ghế: Không gán ghế')).toBeTruthy();
    expect(screen.queryByText(/GA/i)).toBeNull();
  });

  it('reports an already-used ticket from the API', async () => {
    fetchMock.mockResolvedValueOnce(problem(409, 'TICKET_ALREADY_USED', {
      firstCheckedInAt: '2026-10-01T09:55:00Z',
    }));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText('Vé này đã được quét trước đó.')).toBeTruthy();
    expect(screen.queryByText('Vào cổng')).toBeNull();
  });

  it.each([
    [409, 'TICKET_REVOKED', 'Vé đã bị thu hồi.'],
    [422, 'WRONG_SHOW', 'Vé không thuộc suất diễn đang quét.'],
    [422, 'INVALID_TOKEN', 'Mã vé không hợp lệ.'],
    [422, 'EXPIRED_TOKEN', 'Mã vé đã hết hạn. Vui lòng liên hệ quầy vé.'],
    [403, 'CHECKIN_FORBIDDEN', 'Bạn chưa được phân công quét vé ở cổng này.'],
  ])('shows the API result for %s/%s', async (status, errorCode, message) => {
    fetchMock.mockResolvedValueOnce(problem(status as number, errorCode as string));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText(message as string)).toBeTruthy();
  });

  it('keeps a network failure unconfirmed instead of accepted or denied', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText('Chưa xác nhận')).toBeTruthy();
    expect(screen.queryByText('Vào cổng')).toBeNull();
  });

  it('keeps server failures unconfirmed and retryable', async () => {
    fetchMock.mockResolvedValueOnce(raw({ message: 'boom' }, 500));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText('Chưa xác nhận')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Thử lại lượt quét' })).toBeTruthy();
  });

  it('treats missing QR keys as a server configuration failure', async () => {
    fetchMock.mockResolvedValueOnce(raw({ errorCode: 'QR_KEYS_UNAVAILABLE' }, 503));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText(/dịch vụ xác minh vé đang không sẵn sàng/i)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Thử lại lượt quét' })).toBeNull();
  });

  it('does not check a ticket after the staff session expires', async () => {
    fetchMock.mockResolvedValueOnce(raw({ message: 'unauthorized' }, 401));
    render(<StaffScannerPage />);
    await enterManualToken();
    expect(await screen.findByText('Hết phiên nhân viên')).toBeTruthy();
    expect(screen.queryByText('Từ chối vào cổng')).toBeNull();
    expect(screen.queryByText('Vào cổng')).toBeNull();
  });

  it('retries a timed-out scan with the same idempotency key', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    render(<StaffScannerPage />);
    await enterManualToken();
    await screen.findByText('Chưa xác nhận');

    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-1', showId: SHOW, gateId: GATE, seatLabel: 'A-1',
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại lượt quét' }));
    await screen.findByText('Vào cổng');

    const keys = postCalls().map(idempotencyKeyOf);
    expect(keys).toHaveLength(2);
    expect(keys[1]).toBe(keys[0]);
  });

  it('does not call check-in when no assigned scope exists', async () => {
    fetchMock.mockReset();
    fetchMock.mockResolvedValueOnce(raw({ items: [] }));
    render(<StaffScannerPage />);
    expect(await screen.findByText(/chưa có phân công check-in/i)).toBeTruthy();
    expect(postCalls()).toHaveLength(0);
  });

  it('does not print the QR token to the console', async () => {
    const log = vi.spyOn(console, 'log').mockImplementation(() => {});
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    fetchMock.mockResolvedValueOnce(raw({
      ticketId: 'ticket-1', showId: SHOW, gateId: GATE, seatLabel: null,
      checkedInAt: '2026-10-01T10:00:00Z', result: 'accepted',
    }));
    render(<StaffScannerPage />);
    await enterManualToken();
    await screen.findByText('Vào cổng');

    const printed = [...log.mock.calls, ...warn.mock.calls].map((args) => String(args[0] ?? '')).join('\n');
    expect(printed).not.toContain(TOKEN);
    log.mockRestore();
    warn.mockRestore();
  });
});
