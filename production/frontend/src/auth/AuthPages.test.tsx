import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../shared/apiTypes';
import { AuthLoginPanel } from './AuthLoginPanel';
import { AuthRegisterPanel } from './AuthRegisterPanel';
import * as accountApi from './accountApi';

vi.mock('./accountApi', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./accountApi')>();
  return {
    ...actual,
    accountLogin: vi.fn(),
    verifyLoginMfa: vi.fn(),
    startSsoLogin: vi.fn(),
    registerAccount: vi.fn(),
  };
});

const mocked = vi.mocked(accountApi);

function renderLogin(redirect = '/admin') {
  return render(
    <MemoryRouter>
      <AuthLoginPanel redirect={redirect} onSwitchToRegister={vi.fn()} />
    </MemoryRouter>
  );
}

function fillCredentials(email: string, password: string) {
  fireEvent.change(screen.getByLabelText('Email'), { target: { value: email } });
  fireEvent.change(screen.getByLabelText('Mật khẩu'), { target: { value: password } });
}

describe('AuthLoginPanel (login states)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('shows a generic error when the credentials are rejected (no enumeration)', async () => {
    mocked.accountLogin.mockRejectedValue(
      new ApiError(401, 'Login failed.', { status: 401, code: 2011, message: 'Login failed.' })
    );
    renderLogin('/admin');

    fillCredentials('user@example.com', 'wrong-password');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Login failed.');
    expect(mocked.startSsoLogin).not.toHaveBeenCalled();
  });

  it('returns through the role-aware landing route when no page was requested', async () => {
    mocked.accountLogin.mockResolvedValue({});
    render(
      <MemoryRouter>
        <AuthLoginPanel onSwitchToRegister={vi.fn()} />
      </MemoryRouter>
    );

    fillCredentials('admin@example.com', 's3cret');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    await waitFor(() => expect(mocked.startSsoLogin).toHaveBeenCalledWith('/post-login'));
    expect(mocked.accountLogin).toHaveBeenCalledWith(expect.objectContaining({ continueUrl: '/post-login' }));
  });

  it('runs the SSO dance after a successful password login', async () => {
    mocked.accountLogin.mockResolvedValue({ continueUrl: '/admin' });
    renderLogin('/admin');

    fillCredentials('user@example.com', 's3cret');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    await waitFor(() => expect(mocked.startSsoLogin).toHaveBeenCalledTimes(1));
    expect(mocked.startSsoLogin).toHaveBeenCalledWith('/admin');
    expect(mocked.accountLogin).toHaveBeenCalledWith({
      email: 'user@example.com',
      password: 's3cret',
      continueUrl: '/admin',
    });
  });

  it('switches to the MFA step when the server answers 202 mfaRequired', async () => {
    mocked.accountLogin.mockResolvedValue({
      mfaRequired: true,
      challengeId: 'challenge-1',
      continueUrl: '/admin',
    });
    mocked.verifyLoginMfa.mockResolvedValue({ continueUrl: '/admin' });
    renderLogin('/admin');

    fillCredentials('user@example.com', 's3cret');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    const codeInput = await screen.findByLabelText('Mã xác thực hoặc mã khôi phục');
    expect(mocked.startSsoLogin).not.toHaveBeenCalled();

    fireEvent.change(codeInput, { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác thực' }));

    await waitFor(() => expect(mocked.startSsoLogin).toHaveBeenCalledTimes(1));
    expect(mocked.startSsoLogin).toHaveBeenCalledWith('/admin');
    expect(mocked.verifyLoginMfa).toHaveBeenCalledWith({
      challengeId: 'challenge-1',
      code: '123456',
    });
  });

  it('returns to the credentials step when the MFA code is wrong (challenge is single-use)', async () => {
    mocked.accountLogin.mockResolvedValue({
      mfaRequired: true,
      challengeId: 'challenge-1',
      continueUrl: '/admin',
    });
    mocked.verifyLoginMfa.mockRejectedValue(
      new ApiError(401, 'Login failed.', { status: 401, code: 2011, message: 'Login failed.' })
    );
    renderLogin('/admin');

    fillCredentials('user@example.com', 's3cret');
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    const codeInput = await screen.findByLabelText('Mã xác thực hoặc mã khôi phục');
    fireEvent.change(codeInput, { target: { value: '000000' } });
    fireEvent.click(screen.getByRole('button', { name: 'Xác thực' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('đăng nhập lại');
    expect(screen.getByRole('button', { name: 'Đăng nhập' })).toBeInTheDocument();
  });
});

describe('AuthRegisterPanel (register states)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  function renderRegister() {
    return render(<AuthRegisterPanel onSwitchToLogin={vi.fn()} />);
  }

  function fillValidForm() {
    fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'new@example.com' } });
    fireEvent.change(screen.getByLabelText('Mật khẩu'), { target: { value: 'Str0ng!Pass' } });
    fireEvent.change(screen.getByLabelText('Nhập lại mật khẩu'), {
      target: { value: 'Str0ng!Pass' },
    });
    fireEvent.click(screen.getByRole('checkbox'));
  }

  it('validates required fields and focuses the first invalid input', () => {
    renderRegister();
    fireEvent.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(screen.getByText('Vui lòng nhập email.')).toBeInTheDocument();
    expect(document.getElementById('register-email')).toHaveFocus();
    expect(mocked.registerAccount).not.toHaveBeenCalled();
  });

  it('shows the neutral check-your-inbox state on a successful (202-style) register', async () => {
    mocked.registerAccount.mockResolvedValue(undefined);
    renderRegister();

    fillValidForm();
    fireEvent.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByText(/Kiểm tra email của bạn/i)).toBeInTheDocument();
    expect(mocked.registerAccount).toHaveBeenCalledWith(
      expect.objectContaining({ email: 'new@example.com', termsVersion: expect.any(String) })
    );
  });

  it('surfaces neutral errors without claiming an email already exists', async () => {
    mocked.registerAccount.mockRejectedValue(
      new ApiError(400, 'Validation failed.', {
        status: 400,
        code: 1001,
        message: 'Validation failed.',
      })
    );
    renderRegister();

    fillValidForm();
    fireEvent.click(screen.getByRole('button', { name: 'Đăng ký' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Validation failed.');
  });
});
