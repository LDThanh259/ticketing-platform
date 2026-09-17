interface ErrorStateProps {
  title?: string;
  message?: string;
  onRetry?: () => void;
}

/** Only pass safe, user-facing copy here, never server/exception messages. */
export function ErrorState({
  title = 'Không thể tải dữ liệu',
  message = 'Đã xảy ra lỗi. Vui lòng thử lại.',
  onRetry,
}: ErrorStateProps) {
  return (
    <div className="empty-state" role="alert">
      <strong>{title}</strong>
      <p>{message}</p>
      {onRetry && <button type="button" className="btn btn-secondary" onClick={onRetry}>Thử lại</button>}
    </div>
  );
}
