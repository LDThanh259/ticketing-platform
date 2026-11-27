import { render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AccountLanguageProvider, useAccountLanguage } from './AccountSettingsContext';
import { AccountSettingsLayout } from './AccountSettingsLayout';

function ProfileContent() {
  const { locale, messages } = useAccountLanguage();
  return <h1 lang={locale}>{messages.profile.title}</h1>;
}

describe('AccountSettingsLayout language', () => {
  afterEach(() => vi.restoreAllMocks());

  it.each([null, 'en', 'vi'])('uses Vietnamese with saved locale %s and an English browser', (savedLocale) => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('en-US');
    if (savedLocale === null) localStorage.removeItem('ticketbox.account.locale');
    else localStorage.setItem('ticketbox.account.locale', savedLocale);

    const { container } = render(
      <MemoryRouter initialEntries={['/account/profile']}>
        <AccountLanguageProvider>
          <Routes>
            <Route path="/account" element={<AccountSettingsLayout />}>
              <Route path="profile" element={<ProfileContent />} />
            </Route>
          </Routes>
        </AccountLanguageProvider>
      </MemoryRouter>
    );

    expect(screen.getByRole('heading', { name: 'Hồ sơ cá nhân' })).toHaveAttribute('lang', 'vi');
    expect(screen.getByRole('navigation', { name: 'Cài đặt tài khoản' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Bảo mật' })).toHaveAttribute('href', '/account/security');
    expect(container.querySelector('.account-settings-language')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Tiếng Việt|English/ })).not.toBeInTheDocument();
    expect(localStorage.getItem('ticketbox.account.locale')).toBe(savedLocale);
  });
});
