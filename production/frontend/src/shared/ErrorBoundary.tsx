import React from 'react';
import { useLocation } from 'react-router-dom';
import { ErrorState } from './ErrorState';

export class ErrorBoundary extends React.Component<React.PropsWithChildren, { failed: boolean }> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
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
  return <ErrorBoundary key={location.pathname}>{children}</ErrorBoundary>;
}
