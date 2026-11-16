import { render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useAccountDisplayName, ACCOUNT_FALLBACK_LABEL } from './useAccountDisplayName';

const { getAccountProfile } = vi.hoisted(() => ({ getAccountProfile: vi.fn() }));

vi.mock('../auth/accountApi', () => ({ getAccountProfile }));
vi.mock('../shared/auth', () => ({ useAuth: () => ({ session: mockSession }) }));

let mockSession: {
  authenticated: boolean;
  subject?: string;
  userName?: string | null;
  email?: string | null;
} = { authenticated: true };

/** Đây là lý do hook này tồn tại: `subject` là user id, không bao giờ được hiện làm tên. */
const SUBJECT_UUID = '8f3b1c2d-4e5a-6b7c-8d9e-0a1b2c3d4e5f';
const OFFLINE_USER_UUID = '9f3b1c2d-4e5a-6b7c-8d9e-0a1b2c3d4e5f';

function Probe() {
  return <span data-testid="name">{useAccountDisplayName()}</span>;
}

describe('useAccountDisplayName', () => {
  beforeEach(() => {
    getAccountProfile.mockReset();
    mockSession = { authenticated: true };
  });

  it('prefers the profile display name', async () => {
    mockSession.subject = SUBJECT_UUID;
    mockSession.userName = 'an.nguyen@example.com';
    getAccountProfile.mockResolvedValue({ displayName: 'An Nguyễn', email: '', rowVersion: 0 });

    render(<Probe />);
    await waitFor(() => expect(screen.getByTestId('name')).toHaveTextContent('An Nguyễn'));
  });

  it('falls back to session.userName when the profile cannot be loaded', async () => {
    mockSession.subject = OFFLINE_USER_UUID;
    mockSession.userName = 'an.nguyen@example.com';
    getAccountProfile.mockRejectedValue(new Error('offline'));

    render(<Probe />);
    await waitFor(() => expect(screen.getByTestId('name')).toHaveTextContent('an.nguyen@example.com'));
  });

  it('falls back to the email when there is no user name', async () => {
    mockSession.email = 'binh.tran@example.com';
    getAccountProfile.mockResolvedValue({ displayName: '   ', email: '', rowVersion: 0 });

    render(<Probe />);
    await waitFor(() => expect(screen.getByTestId('name')).toHaveTextContent('binh.tran@example.com'));
  });

  it('never renders the internal subject as a user name', async () => {
    mockSession = { authenticated: true, subject: SUBJECT_UUID };
    getAccountProfile.mockRejectedValue(new Error('offline'));

    render(<Probe />);
    await waitFor(() => expect(screen.getByTestId('name')).toHaveTextContent(ACCOUNT_FALLBACK_LABEL));
    expect(screen.getByTestId('name').textContent).not.toContain(SUBJECT_UUID);
  });
});
