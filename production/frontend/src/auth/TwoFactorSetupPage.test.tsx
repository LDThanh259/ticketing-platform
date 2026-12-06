import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../components/ui/Toast';
import { AccountLanguageProvider } from './AccountSettingsContext';
import { TwoFactorSetupPage } from './TwoFactorSetupPage';
import * as accountApi from './accountApi';

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    session: { subject: '11111111-1111-1111-1111-111111111111' },
    isAuthenticated: true,
  }),
}));

vi.mock('./accountApi', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./accountApi')>();
  return { ...actual, getMfaStatus: vi.fn(), mfaSetup: vi.fn(), mfaConfirm: vi.fn() };
});

const mocked = vi.mocked(accountApi);

function renderSetup() {
  window.localStorage.setItem('ticketbox.account.locale', 'vi');
  return render(
    <MemoryRouter initialEntries={['/account/security/two-factor/setup']}>
      <AccountLanguageProvider>
        <ToastProvider><TwoFactorSetupPage /></ToastProvider>
      </AccountLanguageProvider>
    </MemoryRouter>
  );
}

describe('TwoFactorSetupPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.localStorage.clear();
    vi.mocked(mocked.getMfaStatus).mockResolvedValue({ enabled: false });
    vi.mocked(mocked.mfaSetup).mockResolvedValue({
      sharedKey: 'JBSWY3DPEHPK3PXP',
      authenticatorUri: 'otpauth://totp/Ticketbox:alice@example.com?secret=JBSWY3DPEHPK3PXP&issuer=Ticketbox&digits=6',
    });
  });

  it('keeps recovery codes open until acknowledged and completes the three-step wizard', async () => {
    vi.mocked(mocked.mfaConfirm).mockResolvedValue({ recoveryCodes: ['CODE-ONE', 'CODE-TWO'] });
    renderSetup();

    await screen.findByRole('heading', { name: 'Cài ứng dụng xác thực' });
    fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục' }));
    expect(await screen.findByText('JBSWY3DPEHPK3PXP')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Mã xác thực 6 số'), { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận mã' }));

    expect(await screen.findByText('CODE-ONE')).toBeInTheDocument();
    const back = screen.getByRole('link', { name: 'Quay lại bảo mật' });
    fireEvent.click(back);
    expect(screen.getByText('Hãy xác nhận đã lưu mã khôi phục trước khi đóng.')).toBeInTheDocument();
    expect(screen.getByText('CODE-ONE')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Hoàn tất' })).toBeDisabled();

    fireEvent.click(screen.getByRole('checkbox', { name: 'Tôi đã lưu mã này' }));
    fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất' }));
    expect(await screen.findByText('Đã bật xác thực hai bước. Đăng xuất rồi đăng nhập lại bằng mã xác thực để cập nhật phiên.')).toBeInTheDocument();
    await waitFor(() => expect(mocked.mfaConfirm).toHaveBeenCalledWith('123456'));
  });
});
