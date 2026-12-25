import React from 'react';
import { useLocation } from 'react-router-dom';
import { ErrorState } from './ErrorState';

type ErrorBoundaryProps = React.PropsWithChildren<{ resetKey?: string }>;

export class ErrorBoundary extends React.Component<ErrorBoundaryProps, { failed: boolean }> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  componentDidUpdate(previous: ErrorBoundaryProps) {
    // Chỉ xoá lỗi khi đổi trang; trang không lỗi thì giữ nguyên cây, không remount.
    if (this.state.failed && previous.resetKey !== this.props.resetKey) this.setState({ failed: false });
  }

  render() {
    if (this.state.failed) {
      return (
        <main className="page">
          <ErrorState title="Không thể hiển thị trang" onRetry={() => this.setState({ failed: false })} />
        </main>
      );
    }
    return this.props.children;
  }
}

/** Changing pages clears a failed page without exposing its exception. */
export function RouteErrorBoundary({ children }: React.PropsWithChildren) {
  const location = useLocation();
  // Chỉ đổi *trang* mới xoá lỗi. Key theo `location.key` khiến mỗi lần đổi query
  // (phân trang, bộ lọc, sort) tạo history entry mới → remount cả cây route, làm
  // trang catalog mất danh sách đã tải và chỉ còn đúng 1 trang.
  // Các trang /account/* dùng chung một khung (sidebar): giữ một key để đổi mục không
  // remount cả khung; resetKey vẫn xoá lỗi khi chuyển sang mục khác.
  const pathname = location.pathname;
  const key = pathname === '/account' || pathname.startsWith('/account/') ? '/account' : pathname;
  return <ErrorBoundary key={key} resetKey={pathname}>{children}</ErrorBoundary>;
}
