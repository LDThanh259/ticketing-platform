/**
 * Nhãn tiếng Việt cho trạng thái đơn (`OrderStatus` của backend, dạng chuỗi enum).
 * Một chỗ dùng chung để Đơn hàng, Báo cáo và Tài chính không hiện chữ thô như "Paid".
 */
export const ORDER_STATUS_LABELS: Record<string, string> = {
  PendingPayment: 'Chờ thanh toán',
  Paid: 'Đã thanh toán',
  Expired: 'Hết hạn',
  LateSuccessRefundPending: 'Tiền đến muộn, chờ hoàn',
  RefundPending: 'Chờ hoàn tiền',
  Refunded: 'Đã hoàn tiền',
};

export function orderStatusLabel(value: string | null | undefined): string {
  if (!value) return 'Chưa có dữ liệu';
  return ORDER_STATUS_LABELS[value] ?? `Không nhận diện (${value})`;
}

/** Đơn đã thu tiền (kể cả đang/đã hoàn) — cùng tập trạng thái backend dùng cho doanh thu. */
export function orderWasPaid(value: string | null | undefined): boolean {
  return value === 'Paid' || value === 'RefundPending' || value === 'Refunded';
}
