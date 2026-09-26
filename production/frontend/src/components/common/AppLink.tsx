import type { AnchorHTMLAttributes, ReactNode } from 'react';
import { Link, useInRouterContext } from 'react-router-dom';

export interface AppLinkProps extends Omit<AnchorHTMLAttributes<HTMLAnchorElement>, 'href'> {
  to: string;
  children: ReactNode;
}

/**
 * Liên kết điều hướng nội bộ.
 *
 * `Link` của react-router cần một Router ở trên; các trang admin được mount
 * trực tiếp trong test (không bọc MemoryRouter) sẽ văng lỗi. Khi không có
 * Router, lùi về `<a href>` — hành vi vẫn đúng, chỉ mất chuyển trang không
 * tải lại. Đây là điều kiện hiển thị, không liên quan tới request nào.
 */
export function AppLink({ to, children, ...rest }: AppLinkProps) {
  const inRouter = useInRouterContext();
  if (inRouter) {
    return (
      <Link to={to} {...rest}>
        {children}
      </Link>
    );
  }
  return (
    <a href={to} {...rest}>
      {children}
    </a>
  );
}
