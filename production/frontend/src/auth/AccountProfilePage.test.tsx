import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '../components/ui/Toast';
import { AccountLanguageProvider } from './AccountSettingsContext';
import { AccountProfilePage } from './AccountProfilePage';
import * as accountApi from './accountApi';

vi.mock('../shared/auth', () => ({
  useAuth: () => ({
    session: { subject: '11111111-1111-1111-1111-111111111111', userName: 'alice' },
    isAuthenticated: true,
  }),
}));

vi.mock('./accountApi', async (importOriginal) => {
  const actual = await importOriginal<typeof import('./accountApi')>();
  return { ...actual, getAccountProfile: vi.fn(), updateAccountProfile: vi.fn() };
});

const mocked = vi.mocked(accountApi);

function renderProfile() {
  window.localStorage.setItem('ticketbox.account.locale', 'vi');
  return render(
    <MemoryRouter initialEntries={['/account/profile']}>
      <AccountLanguageProvider>
        <ToastProvider>
          <AccountProfilePage />
        </ToastProvider>
      </AccountLanguageProvider>
    </MemoryRouter>
  );
}

describe('AccountProfilePage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.localStorage.clear();
    vi.mocked(mocked.getAccountProfile).mockResolvedValue({
      displayName: 'Alice',
      email: 'alice@example.com',
      rowVersion: 1,
    });
  });

  it('shows the sticky save bar only while the profile is dirty and cancels edits', async () => {
    renderProfile();
    const name = await screen.findByLabelText('Tên hiển thị');

    expect(screen.queryByRole('button', { name: 'Lưu thay đổi' })).not.toBeInTheDocument();
    expect(screen.getAllByDisplayValue('alice@example.com')).toHaveLength(1);

    fireEvent.change(name, { target: { value: 'Alice Nguyen' } });
    expect(screen.getByRole('button', { name: 'Lưu thay đổi' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Hủy thay đổi' }));

    expect(name).toHaveValue('Alice');
    expect(screen.queryByRole('button', { name: 'Lưu thay đổi' })).not.toBeInTheDocument();
  });

  it('validates the display name and saves through the existing profile API', async () => {
    vi.mocked(mocked.updateAccountProfile).mockResolvedValue({
      displayName: 'Alice Nguyen',
      email: 'alice@example.com',
      rowVersion: 2,
    });
    renderProfile();
    const name = await screen.findByLabelText('Tên hiển thị');
    const profileUpdated = vi.fn();
    window.addEventListener('ticketing:account-profile-updated', profileUpdated);

    fireEvent.change(name, { target: { value: 'A' } });
    expect(screen.getByRole('button', { name: 'Lưu thay đổi' })).toBeDisabled();

    fireEvent.change(name, { target: { value: 'Alice Nguyen' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));

    await waitFor(() =>
      expect(mocked.updateAccountProfile).toHaveBeenCalledWith({
        displayName: 'Alice Nguyen',
        rowVersion: 1,
      })
    );
    expect(await screen.findByText('Đã cập nhật hồ sơ.')).toBeInTheDocument();
    expect(profileUpdated).toHaveBeenCalledWith(
      expect.objectContaining({ detail: { displayName: 'Alice Nguyen' } })
    );
    expect(screen.queryByRole('button', { name: 'Lưu thay đổi' })).not.toBeInTheDocument();
    window.removeEventListener('ticketing:account-profile-updated', profileUpdated);
  });

  it('uses Vietnamese in embedded Admin without overwriting the account language preference', async () => {
    window.localStorage.setItem('ticketbox.account.locale', 'en');
    render(
      <MemoryRouter initialEntries={['/admin/profile']}>
        <AccountLanguageProvider fixedLocale="vi">
          <ToastProvider>
            <AccountProfilePage embedded />
          </ToastProvider>
        </AccountLanguageProvider>
      </MemoryRouter>
    );
    const name = await screen.findByDisplayValue('Alice');
    expect(screen.getByRole('heading', { level: 1, name: 'Hồ sơ quản trị' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lưu thay đổi' })).toBeDisabled();
    expect(window.localStorage.getItem('ticketbox.account.locale')).toBe('en');
    fireEvent.change(name, { target: { value: 'Alice Nguyen' } });
    expect(screen.getByRole('button', { name: 'Lưu thay đổi' })).toBeEnabled();
    expect(mocked.updateAccountProfile).not.toHaveBeenCalled();
  });
});
