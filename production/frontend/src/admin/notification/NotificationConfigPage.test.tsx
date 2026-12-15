import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotificationConfigPage } from './NotificationConfigPage';
import { ConfirmProvider } from '../../components/ui/ConfirmDialog';
import { chooseArcSelectOption } from '../../test/selectRadix';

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

    expect(await screen.findByText('Thông báo sự kiện')).toBeInTheDocument();
    expect(screen.getByText('Thông báo hệ thống')).toBeInTheDocument();
    expect(screen.getByText('Booking thành công')).toBeInTheDocument();
    expect(screen.getByText('Booking thất bại')).toBeInTheDocument();
    expect(screen.getByText('Đổi mật khẩu thành công')).toBeInTheDocument();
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
    await screen.findAllByText('Booking thành công');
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
    await screen.findAllByText('Booking thành công');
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
    await screen.findAllByText('Booking thành công');

    expect(await screen.findByText(/chỉ có quyền xem cấu hình/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();
  });

  it('gắn X-Organization-Id vào MỌI lần gọi API cấu hình', async () => {
    // P1: apiFetch chỉ tự gắn header tổ chức cho /api/v1/session. Thiếu header thì
    // backend từ chối mọi quyền org-scoped và cả trang cấu hình trả 403.
    orgHeaders.mockReturnValue({ 'X-Organization-Id': 'org-77' });

    renderPage();
    await screen.findAllByText('Booking thành công');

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
    await screen.findAllByText('Booking thành công');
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

  it('chỉ hiện phạm vi hợp lệ với nhóm của key đang chọn', { timeout: 60000 }, async () => {
    renderPage();
    await screen.findAllByText('Booking thành công');

    // Mặc định chọn key sự kiện đầu tiên → không có nút phạm vi hệ thống.
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Mặc định sự kiện' })).toBeInTheDocument()
    );
    expect(screen.getByRole('button', { name: 'Riêng sự kiện' })).toBeInTheDocument();

    // Radix Select: chọn key hệ thống bằng bàn phím (nhãn phẳng, không optgroup).
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Hệ thống · Đổi mật khẩu thành công · ChangePasswordSuccess',
    );
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Hệ thống' })).toBeInTheDocument()
    );
    expect(screen.queryByRole('button', { name: 'Mặc định sự kiện' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Riêng sự kiện' })).toBeNull();
  });

  it('ẩn key sự kiện nếu người gọi chỉ có quyền hệ thống', { timeout: 60000 }, async () => {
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
    // Radix Select chỉ mount option khi mở menu — chờ danh mục tải xong, mở bằng
    // bàn phím rồi kiểm tra.
    const keySelect = await screen.findByRole('combobox', { name: 'Loại thông báo' });
    keySelect.focus();
    fireEvent.keyDown(keySelect, { key: 'ArrowDown' });
    expect(
      await screen.findAllByRole('option', {
        name: 'Hệ thống · Đổi mật khẩu thành công · ChangePasswordSuccess',
      })
    ).toHaveLength(1);
    // Đóng menu để phần còn lại của trang không còn bị aria-hidden với truy vấn role.
    fireEvent.keyDown(keySelect, { key: 'Escape' });

    expect(screen.queryByText('Booking thành công')).toBeNull();
    expect(screen.queryByText('Booking thất bại')).toBeNull();
    expect(screen.getByRole('button', { name: 'Hệ thống' })).toBeInTheDocument();
  });

  it('bỏ qua phản hồi tải cấu hình đã lỗi thời', { timeout: 60000 }, async () => {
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
    await screen.findAllByText('Booking thành công');
    await waitFor(() => expect(pending).toHaveLength(1));

    // Chuyển sang key sự kiện khác trước khi yêu cầu đầu kịp về.
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Sự kiện · Booking thất bại · booking.failed',
    );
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
    await screen.findAllByText('Booking thành công');

    expect(await screen.findByText(/chưa chọn được sự kiện nào/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();

    // Không có config nào được tải cho phạm vi chưa có event.
    const configCalls = apiFetch.mock.calls.filter((c) =>
      String(c[0]).startsWith('/api/notification-config/config?')
    );
    expect(configCalls.every((c) => !String(c[0]).includes('eventId='))).toBe(true);
  });

  it('hỏi trước khi đổi key khi còn bản nháp chưa lưu, và giữ bản nháp nếu từ chối', { timeout: 60000 }, async () => {
    renderPage();
    await screen.findAllByText('Booking thành công');
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'BẢN NHÁP CHƯA LƯU' } });

    // Từ chối đổi key.
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Sự kiện · Booking thất bại · booking.failed',
    );

    expect(
      await screen.findByRole('alertdialog', { name: 'Bỏ bản nháp chưa lưu?' })
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục chỉnh sửa' }));
    // Vẫn ở key cũ và bản nháp còn nguyên — không mất, không tải lại.
    expect(title).toHaveValue('BẢN NHÁP CHƯA LƯU');
    expect(screen.getByText('Thành công ABC12345')).toBeInTheDocument();
  });

  it('chuyển key và nạp cấu hình mới khi người dùng đồng ý bỏ bản nháp', { timeout: 60000 }, async () => {
    renderPage();
    await screen.findAllByText('Booking thành công');
    await screen.findByText('Thành công ABC12345');

    const title = await screen.findByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'BẢN NHÁP CHƯA LƯU' } });

    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Sự kiện · Booking thất bại · booking.failed',
    );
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

  it('không hỏi khi chưa sửa gì', { timeout: 60000 }, async () => {
    renderPage();
    await screen.findAllByText('Booking thành công');
    await screen.findByText('Thành công ABC12345');

    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Sự kiện · Booking thất bại · booking.failed',
    );
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    await waitFor(() => {
      const requested = apiFetch.mock.calls
        .map((c) => String(c[0]))
        .filter((p) => p.startsWith('/api/notification-config/config?'));
      expect(requested.some((p) => p.includes('key=booking.failed'))).toBe(true);
    });
  });
  it('xem trước bản nháp cục bộ không lưu/gửi và giữ kết quả máy chủ đã lưu riêng', async () => {
    renderPage();
    await screen.findByText('Thành công ABC12345');
    const callsBeforeEdit = apiFetch.mock.calls.length;
    const title = screen.getByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'Mới {{BookingCode}}' } });
    const preview = document.querySelector('.ntfc-live-preview') as HTMLElement;
    expect(within(preview).getByText('Mới BK-MINHHOA')).toBeInTheDocument();
    expect(screen.getByText('Dữ liệu minh họa')).toBeInTheDocument();
    expect(screen.getByText('Thành công ABC12345')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('tab', { name: 'Xem trước' }));
    fireEvent.click(screen.getByRole('tab', { name: 'Soạn thảo' }));
    expect(title).toHaveValue('Mới {{BookingCode}}');
    expect(apiFetch).toHaveBeenCalledTimes(callsBeforeEdit);
  });

  it('chèn biến metadata tại con trỏ và thay thế vùng chọn', async () => {
    renderPage();
    await screen.findByText('Thành công ABC12345');
    const title = screen.getByLabelText('Tiêu đề push') as HTMLInputElement;
    fireEvent.change(title, { target: { value: 'Xin chào bạn' } });
    title.focus();
    title.setSelectionRange(4, 8);
    fireEvent.select(title);
    fireEvent.click(screen.getByRole('button', { name: '{{EventName}}' }));
    expect(title).toHaveValue('Xin {{EventName}} bạn');
    await waitFor(() => expect(title.selectionStart).toBe(17));
    expect(title).toHaveFocus();
  });

  it('đổi kênh bằng bàn phím giữ các nội dung draft và iframe email sandbox/CSP', async () => {
    renderPage();
    await screen.findByText('Thành công ABC12345');
    fireEvent.change(screen.getByLabelText('Tiêu đề push'), { target: { value: 'Draft push' } });
    fireEvent.keyDown(screen.getByRole('tab', { name: 'Push' }), { key: 'ArrowRight' });
    expect(screen.getByRole('tab', { name: 'Email' })).toHaveAttribute('aria-selected', 'true');
    const subject = screen.getByLabelText('Tiêu đề email');
    fireEvent.change(subject, { target: { value: 'Draft email' } });
    fireEvent.change(screen.getByLabelText('Nội dung email (HTML)'), {
      target: { value: '<script>alert(1)</script><p>{{EventName}}</p>' },
    });
    const iframe = screen.getByTitle('Email bản nháp · Dữ liệu minh họa');
    expect(iframe).toHaveAttribute('sandbox', '');
    expect(iframe).toHaveAttribute('referrerpolicy', 'no-referrer');
    expect(iframe.getAttribute('srcdoc')).toContain("default-src 'none'");
    expect(iframe.getAttribute('srcdoc')).toContain('Đêm nhạc mùa hè');
    fireEvent.click(screen.getByRole('tab', { name: 'Push' }));
    expect(screen.getByLabelText('Tiêu đề push')).toHaveValue('Draft push');
    fireEvent.click(screen.getByRole('tab', { name: 'Email' }));
    expect(subject).toHaveValue('Draft email');
    expect(
      apiFetch.mock.calls.every(
        (call) => !['PUT', 'POST'].includes((call[1] as RequestInit)?.method ?? 'GET')
      )
    ).toBe(true);
  });

  it('danh sách biến theo metadata của loại được chọn và không cố định biến minh họa', { timeout: 60000 }, async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events') return Promise.resolve([]);
      return Promise.resolve(
        configResponse(
          path.includes('booking.failed')
            ? {
                key: 'booking.failed',
                variables: ['Reason', 'CustomVariable'],
              }
            : {}
        )
      );
    });
    renderPage();
    await screen.findByRole('button', { name: '{{EventName}}' });
    await chooseArcSelectOption(
      screen.getByRole('combobox', { name: 'Loại thông báo' }),
      'Sự kiện · Booking thất bại · booking.failed',
    );
    expect(await screen.findByRole('button', { name: '{{CustomVariable}}' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '{{EventName}}' })).toBeNull();
    expect(screen.getByText('Minh họa CustomVariable')).toBeInTheDocument();
  });

  it('không cho chèn biến khi cấu hình chỉ đọc', async () => {
    apiFetch.mockImplementation((path: string) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events') return Promise.resolve([]);
      return Promise.resolve(configResponse({ canManage: false }));
    });
    renderPage();
    const insert = await screen.findByRole('button', { name: '{{BookingCode}}' });
    expect(insert).toBeDisabled();
    expect(screen.getByLabelText('Tiêu đề push')).toBeDisabled();
    expect(screen.getByRole('button', { name: /Lưu cấu hình/ })).toBeDisabled();
  });
  it('giữ bản nháp khi máy chủ trả xung đột và không gửi lặp khi đang lưu', async () => {
    let rejectSave: (error: Error) => void = () => undefined;
    apiFetch.mockImplementation((path: string, options?: RequestInit) => {
      if (path === '/api/notification-config/keys') return Promise.resolve(KEYS);
      if (path === '/api/notification-config/events') return Promise.resolve([]);
      if (options?.method === 'PUT')
        return new Promise((_resolve, reject) => {
          rejectSave = reject;
        });
      return Promise.resolve(configResponse());
    });
    renderPage();
    await screen.findByText('Thành công ABC12345');
    const title = screen.getByLabelText('Tiêu đề push');
    fireEvent.change(title, { target: { value: 'Bản nháp cần giữ' } });
    const save = screen.getByRole('button', { name: 'Lưu cấu hình' });
    fireEvent.click(save);
    fireEvent.click(save);
    expect(
      apiFetch.mock.calls.filter((call) => (call[1] as RequestInit)?.method === 'PUT')
    ).toHaveLength(1);
    expect(screen.getByRole('combobox', { name: 'Loại thông báo' })).toBeDisabled();
    await act(async () =>
      rejectSave(new Error('Cấu hình đã thay đổi. Hãy tải lại trước khi lưu.'))
    );
    expect(
      await screen.findByText('Cấu hình đã thay đổi. Hãy tải lại trước khi lưu.')
    ).toBeInTheDocument();
    expect(title).toHaveValue('Bản nháp cần giữ');
    expect(screen.getByRole('button', { name: 'Lưu cấu hình' })).toBeEnabled();
  });

  it('thử lại danh mục khi tải metadata thất bại', async () => {
    apiFetch.mockRejectedValueOnce(new Error('Không tải được metadata'));
    renderPage();
    expect(await screen.findByText('Không tải được metadata')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByLabelText('Tiêu đề push')).toBeEnabled();
  });
});
