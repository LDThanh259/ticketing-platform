import { useEffect, useState } from 'react';
import { getAccountProfile } from '../auth/accountApi';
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

export function useAccountDisplayName(): string {
  const { session } = useAuth();
  const [displayName, setDisplayName] = useState<string>('');

  useEffect(() => {
    if (!session?.authenticated) {
      setDisplayName('');
      return;
    }
    let active = true;
    void getAccountProfile()
      .then((profile) => {
        if (active) setDisplayName(profile?.displayName?.trim() ?? '');
      })
      .catch(() => {
        // Hồ sơ không tải được (mạng/403) không phải lý do để hiện id kỹ thuật — để rỗng
        // và rơi xuống session.userName / nhãn "Tài khoản".
        if (active) setDisplayName('');
      });
    return () => { active = false; };
  }, [session?.authenticated]);

  return (
    displayName ||
    session?.userName?.trim() ||
    session?.email?.trim() ||
    ACCOUNT_FALLBACK_LABEL
  );
}