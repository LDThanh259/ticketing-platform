import { describe, expect, it } from 'vitest';
import { ApiError } from './apiTypes';
import { operationError } from './operationErrors';

describe('operationError authorization guidance', () => {
  const forbidden = new ApiError(403, 'Forbidden');

  it('does not recommend MFA when privileged MFA is explicitly optional', () => {
    const message = operationError(forbidden, { privilegedMfaRequired: false, isMfa: false });
    expect(message).toContain('quyền tài khoản hoặc phạm vi tổ chức');
    expect(message).not.toContain('MFA');
  });

  it('offers MFA guidance for a password-only session when required', () => {
    expect(operationError(forbidden, { privilegedMfaRequired: true, isMfa: false }))
      .toContain('đăng nhập lại bằng MFA');
  });

  it('keeps unknown-policy and already strong-session permission failures neutral', () => {
    expect(operationError(forbidden)).not.toContain('MFA');
    expect(operationError(forbidden, { privilegedMfaRequired: true, isMfa: true })).not.toContain('MFA');
  });
});
