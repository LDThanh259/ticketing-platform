import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../shared/apiTypes';
import { ToastProvider } from '../components/ui/Toast';
import { AccountSecurityPage } from './AccountSecurityPage';
import { AccountLanguageProvider } from './AccountSettingsContext';
import * as accountApi from './accountApi';
import { PENDING_MFA_ACTION_KEY } from './accountApi';

const { logoutMock } = vi.hoisted(() => ({ logoutMock: vi.fn() }));

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    session: { subject: '11111111-1111-1111-1111-111111111111', userName: 'alice' },
    isAuthenticated: true,
    logout: logoutMock,
  }),
}));

vi.mock('./accountApi', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./accountApi')>();
  return {
    ...actual,
    changePassword: vi.fn(),
    getMfaStatus: vi.fn(),
    mfaDisable: vi.fn(),
    regenerateRecoveryCodes: vi.fn(),
  };
});

const mocked = vi.mocked(accountApi);

function renderSecurity(entry = '/account/security') {
  window.localStorage.setItem('ticketbox.account.locale', 'vi');
  return render(
    <MemoryRouter initialEntries={[entry]}>
      <AccountLanguageProvider>
        <ToastProvider><AccountSecurityPage /></ToastProvider>
      </AccountLanguageProvider>
    </MemoryRouter>
  );
}

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function showModal() { this.setAttribute('open', ''); };
  HTMLDialogElement.prototype.close = function close() { this.removeAttribute('open'); };
});

describe('AccountSecurityPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    window.localStorage.clear();
    vi.mocked(mocked.getMfaStatus).mockResolvedValue({ enabled: false });
  });

  it('opens the password drawer from a deep link and enables submit only when every rule passes', async () => {
    vi.mocked(mocked.changePassword).mockResolvedValue();
    renderSecurity('/account/security?panel=password');

    expect(await screen.findByRole('dialog', { name: 'Đổi mật khẩu' })).toBeInTheDocument();
    const submit = screen.getByRole('button', { name: 'Cập nhật mật khẩu' });
    expect(submit).toBeDisabled();

    fireEvent.change(screen.getByLabelText('Mật khẩu hiện tại'), { target: { value: 'OldPass!1' } });
    fireEvent.change(screen.getByLabelText('Mật khẩu mới'), { target: { value: 'abc123!x' } });
    fireEvent.change(screen.getByLabelText('Nhập lại mật khẩu mới'), { target: { value: 'abc123!y' } });
    expect(submit).toBeDisabled();
    expect(screen.getByText('Mật khẩu nhập lại không khớp.')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Nhập lại mật khẩu mới'), { target: { value: 'abc123!x' } });
    expect(submit).toBeEnabled();
    fireEvent.click(screen.getAllByRole('button', { name: 'Hiện mật khẩu' })[0]);
    expect(screen.getByLabelText('Mật khẩu hiện tại')).toHaveAttribute('type', 'text');
    fireEvent.click(submit);
    await waitFor(() => expect(mocked.changePassword).toHaveBeenCalledWith({
      userId: '11111111-1111-1111-1111-111111111111',
      currentPassword: 'OldPass!1',
      newPassword: 'abc123!x',
    }));
  });

  it('blocks closing the recovery codes drawer until the user confirms they saved the codes', async () => {
    vi.mocked(mocked.getMfaStatus).mockResolvedValue({ enabled: true });
    vi.mocked(mocked.regenerateRecoveryCodes).mockResolvedValue({ recoveryCodes: ['AAAA-1111', 'BBBB-2222'] });
    renderSecurity('/account/security?panel=2fa-manage');

    const dialog = await screen.findByRole('dialog', { name: 'Quản lý xác thực hai bước' });
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo mã khôi phục mới' }));
    fireEvent.click(screen.getByRole('button', { name: 'Tạo mã mới' }));
    expect(await screen.findByText('AAAA-1111')).toBeInTheDocument();

    fireEvent.click(dialog);
    expect(screen.getByText('Hãy xác nhận đã lưu mã khôi phục trước khi đóng.')).toBeInTheDocument();
    expect(screen.getByText('AAAA-1111')).toBeInTheDocument();

    const cancelEvent = new Event('cancel', { bubbles: true, cancelable: true });
    dialog.dispatchEvent(cancelEvent);
    expect(cancelEvent.defaultPrevented).toBe(true);
    expect(screen.getByRole('dialog', { name: 'Quản lý xác thực hai bước' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('checkbox', { name: 'Tôi đã lưu mã này' }));
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất' }));
    await waitFor(() => expect(screen.queryByText('AAAA-1111')).not.toBeInTheDocument());
  });

  it('uses the existing strong-session step-up flow for privileged MFA actions', async () => {
    vi.mocked(mocked.getMfaStatus).mockResolvedValue({ enabled: true });
    vi.mocked(mocked.regenerateRecoveryCodes).mockRejectedValue(
      new ApiError(403, '', { status: 403, code: 1003, message: 'Forbidden', detail: 'MFA verification required.' })
    );
    renderSecurity('/account/security?panel=2fa-manage');

    await screen.findByText('Đang bật');
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo mã khôi phục mới' }));
    fireEvent.click(screen.getByRole('button', { name: 'Tạo mã mới' }));

    expect(await screen.findByText(/phiên xác thực mạnh/i)).toBeInTheDocument();
    expect(sessionStorage.getItem(PENDING_MFA_ACTION_KEY)).toBe('mfa-regenerate');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập lại bằng mã xác thực' }));
    expect(logoutMock).toHaveBeenCalled();
  });

  it('requires a separate confirmation before disabling two-factor authentication', async () => {
    vi.mocked(mocked.getMfaStatus).mockResolvedValue({ enabled: true });
    vi.mocked(mocked.mfaDisable).mockResolvedValue();
    renderSecurity('/account/security?panel=2fa-manage');

    const disable = await screen.findByRole('button', { name: 'Tắt xác thực hai bước' });
    fireEvent.click(disable);
    expect(screen.getByRole('alertdialog', { name: 'Tắt xác thực hai bước?' })).toBeInTheDocument();
    expect(screen.getByText(/mất lớp bảo vệ bổ sung/i)).toBeInTheDocument();
    expect(mocked.mfaDisable).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận tắt' }));
    await waitFor(() => expect(mocked.mfaDisable).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('Đã tắt xác thực hai bước.')).toBeInTheDocument();
  });
});
