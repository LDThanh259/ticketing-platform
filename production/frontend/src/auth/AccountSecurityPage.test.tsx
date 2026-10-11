import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../shared/apiTypes';
import { AccountSecurityPage } from './AccountSecurityPage';
import * as accountApi from './accountApi';
import { PENDING_MFA_ACTION_KEY } from './accountApi';

const logoutMock = vi.fn();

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
    mfaSetup: vi.fn(),
    mfaConfirm: vi.fn(),
    mfaDisable: vi.fn(),
    regenerateRecoveryCodes: vi.fn(),
  };
});

const mocked = vi.mocked(accountApi);

function renderSecurity() {
  return render(
    <MemoryRouter>
      <AccountSecurityPage />
    </MemoryRouter>
  );
}

describe('AccountSecurityPage (MFA management + step-up)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
  });

  it('routes a privileged MFA action through step-up when the API reports 403 + code 1003', async () => {
    mocked.mfaDisable.mockRejectedValue(
      new ApiError(403, '', {
        status: 403,
        code: 1003,
        message: 'Forbidden',
        detail: 'MFA verification required.',
      })
    );
    renderSecurity();

    fireEvent.click(screen.getByRole('button', { name: 'Tắt xác thực hai bước' }));

    expect(await screen.findByText(/cần phiên xác thực mạnh/i)).toBeInTheDocument();
    // pending action is remembered so it can be re-run after the MFA re-login
    expect(sessionStorage.getItem(PENDING_MFA_ACTION_KEY)).toBe('mfa-disable');

    fireEvent.click(
      screen.getByRole('button', { name: 'Đăng xuất và đăng nhập lại bằng mã xác thực' })
    );
    expect(logoutMock).toHaveBeenCalled();
  });

  it('re-runs a pending recovery-code action once the session is strong again', async () => {
    mocked.regenerateRecoveryCodes.mockResolvedValue({ recoveryCodes: ['AAAA-1111', 'BBBB-2222'] });
    sessionStorage.setItem(PENDING_MFA_ACTION_KEY, 'mfa-regenerate');

    renderSecurity();

    expect(await screen.findByText('AAAA-1111')).toBeInTheDocument();
    expect(mocked.regenerateRecoveryCodes).toHaveBeenCalledTimes(1);
    // consumed — must not run again on the next visit
    expect(sessionStorage.getItem(PENDING_MFA_ACTION_KEY)).toBeNull();
  });

  it('shows recovery codes once after enabling MFA via setup → confirm', async () => {
    mocked.mfaSetup.mockResolvedValue({
      sharedKey: 'JBSWY3DPEHPK3PXP',
      authenticatorUri:
        'otpauth://totp/Ticketing:alice@example.com?secret=JBSWY3DPEHPK3PXP&issuer=Ticketing&digits=6',
    });
    mocked.mfaConfirm.mockResolvedValue({ recoveryCodes: ['CODE-ONE', 'CODE-TWO'] });
    renderSecurity();

    fireEvent.click(screen.getByRole('button', { name: 'Thiết lập xác thực hai bước' }));

    const codeInput = await screen.findByLabelText('Mã xác thực từ ứng dụng');
    expect(screen.getByText('JBSWY3DPEHPK3PXP')).toBeInTheDocument();

    fireEvent.change(codeInput, { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận và bật' }));

    expect(await screen.findByText('CODE-ONE')).toBeInTheDocument();
    expect(mocked.mfaConfirm).toHaveBeenCalledWith('123456');
  });
});
