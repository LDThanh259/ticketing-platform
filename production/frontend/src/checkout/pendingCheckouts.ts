import type { PendingCheckoutView } from '../shared/bookingApi';
import { checkoutStorage } from './checkoutStorage';
import { holdRemainingMs } from './checkoutFlow';

// =====================================================================================
// Logic thuần của mục "Đơn đang chờ" trong tài khoản.
//
// Tiếp tục một lượt đang chờ KHÔNG gọi API nào: CheckoutPage đã biết tự khôi phục từ
// con trỏ trong sessionStorage (hold → bước Thông tin, hold + đơn → bước Thanh toán).
// Ở đây chỉ ghi đúng con trỏ đó rồi đưa buyer về /checkout/{holdId}.
// =====================================================================================

/** Ms còn lại theo đồng hồ server; 0 khi server đã báo hết hạn. */
export function pendingRemainingMs(
  item: PendingCheckoutView,
  serverTime: string,
  loadedAt: number,
  now: number,
): number {
  if (item.status === 'Expired') return 0;
  return holdRemainingMs(item.expiresAt, serverTime, loadedAt, now);
}

/** Còn tiếp tục được không: chưa hết hạn và có đủ id để khôi phục checkout. */
export function canResume(item: PendingCheckoutView, remainingMs: number): boolean {
  return remainingMs > 0 && Boolean(item.holdId && item.showId);
}

/**
 * Ghi con trỏ checkout rồi trả đường dẫn cần mở. Đơn chờ thanh toán ghi thêm con trỏ đơn
 * để CheckoutPage bỏ qua form thông tin và mở thẳng bước chọn thanh toán. Hold chưa có
 * đơn thì xóa con trỏ đơn cũ, tránh khôi phục nhầm một đơn của lượt mua khác.
 */
export function prepareResume(item: PendingCheckoutView): string {
  checkoutStorage.rememberHold({
    holdId: item.holdId,
    showId: item.showId ?? '',
    eventId: item.eventId ?? '',
  });
  if (item.orderId) checkoutStorage.rememberOrder({ orderId: item.orderId, holdId: item.holdId });
  else checkoutStorage.forgetOrder();
  return `/checkout/${encodeURIComponent(item.holdId)}`;
}

/** Nhãn trạng thái hiển thị. Hết giờ trên client cũng coi là hết hạn dù server chưa sweep. */
export function pendingStatusLabel(item: PendingCheckoutView, remainingMs: number): string {
  if (remainingMs <= 0 || item.status === 'Expired') return 'Đã hết hạn';
  return item.stage === 'Payment' ? 'Chờ thanh toán' : 'Đang giữ chỗ';
}

/** Bước còn thiếu, đúng tên bước trên thanh tiến trình của checkout. */
export function pendingStepLabel(item: PendingCheckoutView, remainingMs: number): string {
  if (remainingMs <= 0 || item.status === 'Expired') return 'Vé đã được mở bán lại';
  return item.stage === 'Payment' ? 'Còn bước Thanh toán' : 'Còn bước Thông tin nhận vé';
}

export function pendingActionLabel(item: PendingCheckoutView): string {
  return item.stage === 'Payment' ? 'Tiếp tục thanh toán' : 'Điền thông tin';
}

/** Mô tả ngắn cho trình đọc màn hình, đổi theo phút chứ không theo giây. */
export function remainingSpoken(remainingMs: number): string {
  const minutes = Math.ceil(remainingMs / 60_000);
  if (remainingMs <= 0) return 'Đã hết thời gian giữ chỗ';
  return minutes <= 1 ? 'Còn dưới 1 phút giữ chỗ' : `Còn khoảng ${minutes} phút giữ chỗ`;
}
