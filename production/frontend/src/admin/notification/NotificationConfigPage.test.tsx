import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotificationConfigPage } from './NotificationConfigPage';
import { ConfirmProvider } from '../../components/ui/ConfirmDialog';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../../shared/apiClient.v2', () => ({ apiFetch }));

const hasPermission = vi.hoisted(() => vi.fn(() => true));
vi.mock('../../shared/auth', () => ({ useAuth: () => ({ hasPermission }) }));

const orgHeaders = vi.hoisted(() => vi.fn(() => ({}) as Record<string, string>));
vi.mock('../../shared/organizationContext', () => ({ organizationHeaders: orgHeaders }));

function renderPage() {
  return render(
    <ConfirmProvider>
      <NotificationConfigPage />
    </ConfirmProvider>
  );
}

const KEYS = {
  groups: [
    {
      group: 'event',
      keys: [
        {
          key: 'booking.succeeded',
          displayName: 'Booking thành công',
          group: 1,
          variables: ['BookingCode', 'EventName'],
        },
        {
          key: 'booking.failed',
          displayName: 'Booking thất bại',
          group: 1,
          variables: ['BookingCode', 'Reason'],
        },
      ],
    },
    {
      group: 'system',
      keys: [
        {
          key: 'ChangePasswordSuccess',
          displayName: 'Đổi mật khẩu thành công',
          group: 0,
          variables: ['Username'],
        },
      ],
    },
  ],
  capabilities: { canManageSystem: true, canManageEventDefaults: true, canManageEvent: true },
};

function configResponse(overrides: Record<string, unknown> = {}) {
  return {
    key: 'booking.succeeded',
    displayName: 'Booking thành công',
    group: 1,
    scope: 1,
    eventId: null,
    canManage: true,
    variables: ['BookingCode', 'EventName'],
    config: {
      enabled: true,
      language: 'vi',
      pushEnabled: true,
      emailEnabled: true,
      smsEnabled: false,
      pushTitle: 'Thành công {{BookingCode}}',
      pushContent: '',
      pushImageUrl: '',
      emailSubject: '',
      emailHtmlContent: '',
      emailInlineImageUrl: '',
      smsTextContent: '',
      variables: ['BookingCode', 'EventName'],
      version: 2,
      updatedAt: '2026-10-04T00:00:00Z',
    },
    effectiveSource: 'eventDefault',
    inheritedFrom: null,
    effectiveSuppressed: false,
    preview: { pushTitle: 'Thành công ABC12345', pushContent: '' },
    ...overrides,
  };
}

describe('NotificationConfigPage', () => {
  beforeEach(() => {
    apiFetch.mockReset();
    hasPermission.mockReset();
    hasPermission.mockReturnValue(true);
    orgHeaders.mockReset();
    orgHeaders.mockReturnValue({});
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events')
        return Promise.resolve([{ eventId: 'event-1', title: 'Hội chẩy 2026' }]);
      if (path.startsWith('/api/notification-config/config?'))
        return Promise.resolve(configResponse());
      return Promise.resolve(undefined);
    });
  });

  it('liệt kê key hệ thống và sự kiện trên cùng màn cấu hình', async () => {
    renderPage();

    expect(await screen.findByRole('group', { name: 'Thông báo sự kiện' })).toBeInTheDocument();
    expect(screen.getByRole('group', { name: 'Thông báo hệ thống' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /Booking thành công/ })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /Booking thất bại/ })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /Đổi mật khẩu thành công/ })).toBeInTheDocument();
  });

  it('nêu rõ đang kế thừa template mặc định khi chưa có cấu hình riêng', async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events')
        return Promise.resolve([{ eventId: 'event-1', title: 'Hội chẩy 2026' }]);
      if (path.startsWith('/api/notification-config/config?'))
        return Promise.resolve(configResponse({ config: null, inheritedFrom: 'eventDefault' }));
      return Promise.resolve(undefined);
    });

    renderPage();

    expect(await screen.findByText(/đang kế thừa/i)).toBeInTheDocument();
    expect(screen.getByText('Mặc định hệ thống')).toBeInTheDocument();
  });

  it('chặn lưu khi dùng biến chưa khai báo, báo lỗi tại chỗ và ở bảng tổng', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'Xin chào {{KhongTonTai}}' } });

    // Lỗi tại chỗ: ô nhập tự báo qua aria-describedby, không chỉ nhờ màu viền.
    await waitFor(() => expect(title).toHaveAttribute('aria-invalid', 'true'));
    const inline = document.getElementById('ntfc-pushTitle-error');
    expect(inline).not.toBeNull();
    expect(inline!.textContent).toMatch(/biến chưa khai báo/i);
    expect(title.getAttribute('aria-describedby')).toBe('ntfc-pushTitle-error');

    // Bảng tổng liên kết tới đúng ô đó.
    const summary = document.getElementById('ntfc-issues');
    expect(summary).not.toBeNull();
    expect(summary!.querySelector('a')?.getAttribute('href')).toBe('#ntfc-pushTitle');

    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();
  });

  it('lưu cấu hình theo đúng key và phạm vi đang chọn', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    // Chờ config nạp xong (preview chỉ có khi response đã về) rồi mới gõ — gõ lúc
    // đang tải sẽ bị loadConfig xoá mất, và test sẽ chập chờn tuỳ tải máy.
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'Booking {{BookingCode}}' } });

    await waitFor(() => expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình/ }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/notification-config/config',
        expect.objectContaining({ method: 'PUT' })
      )
    );

    const put = apiFetch.mock.calls.find(
      (call) => (call[1] as RequestInit | undefined)?.method === 'PUT'
    );
    const body = JSON.parse((put![1] as RequestInit).body as string);
    expect(body.key).toBe('booking.succeeded');
    // Key đầu tiên là key SỰ KIỆN nên phạm vi hợp lệ đầu tiên là EventDefault —
    // phạm vi hệ thống không được hiện cho key này.
    expect(body.scope).toBe(1);
    expect(body.pushTitle).toBe('Booking {{BookingCode}}');
  });

  it('nút lưu bị khoá và biểu mẫu ở trạng thái chỉ đọc khi thiếu quyền', async () => {
    hasPermission.mockReturnValue(false);
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys')
        return Promise.resolve({
          ...KEYS,
          capabilities: {
            canManageSystem: false,
            canManageEventDefaults: false,
            canManageEvent: true,
          },
        });
      if (path === '/api/notification-config/events')
        return Promise.resolve([{ eventId: 'event-1', title: 'Hội chẩy 2026' }]);
      return Promise.resolve(configResponse({ canManage: false, scope: 2, eventId: 'event-1' }));
    });

    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });

    expect(await screen.findByText(/chỉ có quyền xem cấu hình/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();
  });

  it('gắn X-Organization-Id vào MỌI lần gọi API cấu hình', async () => {
    // P1: apiFetch chỉ tự gắn header tổ chức cho /api/v1/session. Thiếu header thì
    // backend từ chối mọi quyền org-scoped và cả trang cấu hình trả 403.
    orgHeaders.mockReturnValue({ 'X-Organization-Id': 'org-77' });

    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });

    await waitFor(() => expect(apiFetch).toHaveBeenCalled());
    const configCalls = apiFetch.mock.calls.filter((call) =>
      String(call[0]).startsWith('/api/notification-config')
    );
    expect(configCalls.length).toBeGreaterThan(0);

    for (const call of configCalls) {
      const headers = new Headers((call[1] as RequestInit | undefined)?.headers);
      expect(headers.get('X-Organization-Id')).toBe('org-77');
    }
  });

  it('không ghi đè header tổ chức đã được truyền tường minh', async () => {
    orgHeaders.mockReturnValue({ 'X-Organization-Id': 'org-77' });
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events')
        return Promise.resolve([{ eventId: 'event-1', title: 'Hội chẩy 2026' }]);
      return Promise.resolve(configResponse());
    });

    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await screen.findByText('Thành công ABC12345');
    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'Booking {{BookingCode}}' } });
    await waitFor(() => expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: /Lưu cấu hình/ }));

    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith(
        '/api/notification-config/config',
        expect.objectContaining({ method: 'PUT' })
      )
    );
    const put = apiFetch.mock.calls.find(
      (call) => (call[1] as RequestInit | undefined)?.method === 'PUT'
    );
    const headers = new Headers((put?.[1] as RequestInit).headers);
    // PUT đi qua configFetch nên cũng phải có header, không chỉ GET.
    expect(headers.get('X-Organization-Id')).toBe('org-77');
  });

  it('chỉ hiện phạm vi hợp lệ với nhóm của key đang chọn', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });

    // Mặc định chọn key sự kiện đầu tiên → không có nút phạm vi hệ thống.
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Mặc định sự kiện' })).toBeInTheDocument()
    );
    expect(screen.getByRole('button', { name: 'Riêng sự kiện' })).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Loại thông báo'), {
      target: { value: 'ChangePasswordSuccess' },
    });
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Hệ thống' })).toBeInTheDocument()
    );
    expect(screen.queryByRole('button', { name: 'Mặc định sự kiện' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Riêng sự kiện' })).toBeNull();
  });

  it('ẩn key sự kiện nếu người gọi chỉ có quyền hệ thống', async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys')
        return Promise.resolve({
          ...KEYS,
          capabilities: {
            canManageSystem: true,
            canManageEventDefaults: false,
            canManageEvent: false,
          },
        });
      if (path === '/api/notification-config/events') return Promise.resolve([]);
      return Promise.resolve(
        configResponse({
          key: 'ChangePasswordSuccess',
          displayName: 'Đổi mật khẩu thành công',
          group: 0,
          scope: 0,
        })
      );
    });

    renderPage();
    expect(await screen.findAllByRole('option', { name: /Đổi mật khẩu thành công/ })).toHaveLength(
      1
    );

    expect(screen.queryByText('Booking thành công')).toBeNull();
    expect(screen.queryByText('Booking thất bại')).toBeNull();
    expect(screen.getByRole('button', { name: 'Hệ thống' })).toBeInTheDocument();
  });

  it('bỏ qua phản hồi tải cấu hình đã lỗi thời', async () => {
    // Chuyển key nhanh: yêu cầu của key CŨ có thể về sau yêu cầu của key MỚI. Nếu không
    // có chốt thứ tự, nội dung của key cũ sẽ ghi đè lên key đang chọn.
    const pending: { key: string; resolve: (v: unknown) => void }[] = [];

    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events')
        return Promise.resolve([{ eventId: 'event-1', title: 'Hội chẩy 2026' }]);
      if (path.startsWith('/api/notification-config/config?')) {
        const key = new URLSearchParams(path.split('?')[1]).get('key') ?? '';
        return new Promise((resolve) => pending.push({ key, resolve }));
      }
      return Promise.resolve(undefined);
    });

    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await waitFor(() => expect(pending).toHaveLength(1));

    // Chuyển sang key sự kiện khác trước khi yêu cầu đầu kịp về.
    fireEvent.change(screen.getByLabelText('Loại thông báo'), {
      target: { value: 'booking.failed' },
    });
    await waitFor(() => expect(pending).toHaveLength(2));
    expect(pending.map((p) => p.key)).toEqual(['booking.succeeded', 'booking.failed']);

    // Yêu cầu MỚI về trước.
    pending[1].resolve(
      configResponse({
        key: 'booking.failed',
        displayName: 'Booking thất bại',
        preview: { pushTitle: 'NỘI DUNG RIÊNG MỚI', pushContent: '' },
      })
    );
    await screen.findByText('NỘI DUNG RIÊNG MỚI');

    // Yêu cầu CŨ về sau — phải bị bỏ qua, không ghi đè lên key đang chọn.
    pending[0].resolve(
      configResponse({
        preview: { pushTitle: 'NỘI DUNG CŨ SỰ KIỆN', pushContent: '' },
      })
    );
    await act(async () => {
      await Promise.resolve();
    });

    expect(screen.getByText('NỘI DUNG RIÊNG MỚI')).toBeInTheDocument();
    expect(screen.queryByText('NỘI DUNG CŨ SỰ KIỆN')).toBeNull();
  });

  it('khoá lưu khi phạm vi riêng sự kiện mà chưa chọn được sự kiện', async () => {
    // Tổ chức chưa có sự kiện nào: quyền phạm vi riêng sự kiện là đủ để mở phạm vi đó,
    // nhưng không có eventId để ghi — backend sẽ từ chối.
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys')
        return Promise.resolve({
          ...KEYS,
          capabilities: {
            canManageSystem: false,
            canManageEventDefaults: false,
            canManageEvent: true,
          },
        });
      if (path === '/api/notification-config/events') return Promise.resolve([]);
      return Promise.resolve(configResponse({ scope: 2, eventId: null, canManage: true }));
    });

    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });

    expect(await screen.findByText(/chưa chọn được sự kiện nào/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();

    // Không có config nào được tải cho phạm vi chưa có event.
    const configCalls = apiFetch.mock.calls.filter((c) =>
      String(c[0]).startsWith('/api/notification-config/config?')
    );
    expect(configCalls.every((c) => !String(c[0]).includes('eventId='))).toBe(true);
  });

  it('hỏi trước khi đổi key khi còn bản nháp chưa lưu, và giữ bản nháp nếu từ chối', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'BẢN NHÁP CHƯA LƯU' } });

    // Từ chối đổi key.
    fireEvent.change(screen.getByLabelText('Loại thông báo'), {
      target: { value: 'booking.failed' },
    });

    expect(
      await screen.findByRole('alertdialog', { name: 'Bỏ bản nháp chưa lưu?' })
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục chỉnh sửa' }));
    // Vẫn ở key cũ và bản nháp còn nguyên — không mất, không tải lại.
    expect(title).toHaveValue('BẢN NHÁP CHƯA LƯU');
    expect(screen.getByText('Thành công ABC12345')).toBeInTheDocument();
  });

  it('chuyển key và nạp cấu hình mới khi người dùng đồng ý bỏ bản nháp', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'BẢN NHÁP CHƯA LƯU' } });

    fireEvent.change(screen.getByLabelText('Loại thông báo'), {
      target: { value: 'booking.failed' },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'Bỏ thay đổi' }));
    await waitFor(() => {
      const requested = apiFetch.mock.calls
        .map((c) => String(c[0]))
        .filter((p) => p.startsWith('/api/notification-config/config?'));
      expect(requested.some((p) => p.includes('key=booking.failed'))).toBe(true);
    });
    // Bản nháp cũ đã được thay bằng cấu hình của key mới (pushTitle trong mock).
    await waitFor(() =>
      expect(screen.getByLabelText('Tiêu đề push')).toHaveValue('Thành công {{BookingCode}}')
    );
  });

  it('không hỏi khi chưa sửa gì', async () => {
    renderPage();
    await screen.findAllByRole('option', { name: /Booking thành công/ });
    await screen.findByText('Thành công ABC12345');

    fireEvent.change(screen.getByLabelText('Loại thông báo'), {
      target: { value: 'booking.failed' },
    });
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    await waitFor(() => {
      const requested = apiFetch.mock.calls
        .map((c) => String(c[0]))
        .filter((p) => p.startsWith('/api/notification-config/config?'));
      expect(requested.some((p) => p.includes('key=booking.failed'))).toBe(true);
    });
  });
});
