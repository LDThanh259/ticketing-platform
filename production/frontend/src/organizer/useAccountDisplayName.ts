import { useEffect, useState } from 'react';
import { getAccountProfile, type AccountProfile } from '../auth/accountApi';
import { useAuth } from '../shared/auth';

/**
 * Tên hiển thị của tài khoản đang đăng nhập.
 *
 * Thứ tự nguồn: `GET /api/v1/account/profile` → `session.userName` → `session.email` →
 * nhãn "Tài khoản".
 *
 * <p><b>Không bao giờ hiển thị `session.subject`.</b> `subject` là user id nội bộ (UUID), đưa
 * lên UI sẽ khiến người dùng thấy một chuỗi kỹ thuật ở vị trí tên của chính họ — đúng lỗi mà
 * nhãn "Tài khoản" ở cuối chuỗi fallback sinh ra để tránh.</p>
 */
export const ACCOUNT_FALLBACK_LABEL = 'Tài khoản';

function isUuid(value: string): boolean {
  return /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(value);
}

let cachedIdentity = '';
let cachedName = '';
let profileLoaded = false;
let profileRequest: Promise<string> | null = null;

function profileName(identity: string): Promise<string> {
  if (identity !== cachedIdentity) {
    cachedIdentity = identity;
    cachedName = '';
    profileLoaded = false;
    profileRequest = null;
  }
  if (profileLoaded) return Promise.resolve(cachedName);
  if (!profileRequest) {
    const requestedIdentity = identity;
    const request = getAccountProfile()
      .then((profile) => {
        const name = profile.displayName?.trim() ?? '';
        if (cachedIdentity === requestedIdentity) {
          cachedName = name;
          profileLoaded = true;
        }
        return name;
      })
      .catch(() => {
        if (cachedIdentity === requestedIdentity) profileLoaded = true;
        return '';
      })
      .finally(() => {
        if (profileRequest === request) profileRequest = null;
      });
    profileRequest = request;
  }
  return profileRequest;
}

function updateCachedProfile(event: Event) {
  const profile = (event as CustomEvent<AccountProfile>).detail;
  if (profile && cachedIdentity) {
    cachedName = profile.displayName?.trim() ?? '';
    profileLoaded = true;
  }
}

export function useAccountDisplayName(): string {
  const { session } = useAuth();
  const identity = session?.subject ?? session?.email ?? session?.userName ?? '';
  const [displayName, setDisplayName] = useState<{ identity: string; name: string }>(() => ({
    identity,
    name: identity === cachedIdentity ? cachedName : '',
  }));

  useEffect(() => {
    if (!session?.authenticated) {
      setDisplayName({ identity, name: '' });
      cachedIdentity = '';
      cachedName = '';
      profileLoaded = false;
      profileRequest = null;
      return;
    }
    let active = true;
    void profileName(identity).then((name) => {
      if (active) setDisplayName({ identity, name });
    });
    const onProfileUpdated = (event: Event) => {
      updateCachedProfile(event);
      if (active) setDisplayName({ identity, name: cachedName });
    };
    window.addEventListener('ticketing:account-profile-updated', onProfileUpdated);
    return () => {
      active = false;
      window.removeEventListener('ticketing:account-profile-updated', onProfileUpdated);
    };
  }, [session?.authenticated, identity]);

  return (
    (displayName.identity === identity ? displayName.name : '') ||
    (session?.userName?.trim() && !isUuid(session.userName.trim())
      ? session.userName.trim()
      : '') ||
    session?.email?.trim() ||
    ACCOUNT_FALLBACK_LABEL
  );
}
