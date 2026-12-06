import { ApiError } from './apiTypes';
import type { UserSessionData } from './auth';

export function operationError(
  error: unknown,
  session?: Pick<UserSessionData, 'privilegedMfaRequired' | 'isMfa'> | null
): string {
  const messages: Record<string, string> = {
    order_has_payment_attempt:
      'Đơn đã có phiên thanh toán. Hãy đối soát phiên đó; không ghi nhận thêm tiền thủ công.',
    order_not_payable:
      'Đơn đã hết hạn hoặc không còn chờ thanh toán. Không thể xác nhận biên nhận cho đơn này.',
    receipt_amount_mismatch: 'Số tiền hoặc loại tiền thực nhận không khớp tổng đơn.',
    receipt_already_used: 'Mã biên nhận này đã được dùng. Kiểm tra giao dịch trước khi thử lại.',
    payment_attempt_or_receipt_conflict:
      'Đơn hoặc biên nhận vừa được xử lý ở nơi khác. Hãy tải lại.',
    inventory_or_order_changed:
      'Chỗ giữ hoặc trạng thái đơn đã thay đổi. Hãy tải lại trước khi xử lý.',
    order_not_issuable:
      'Đơn chưa đủ điều kiện phát hành vé. Chỉ đơn đã thanh toán hợp lệ mới được phát hành.',
    payment_provider_query_unavailable: 'Không có cổng đối soát phù hợp cho giao dịch này.',
    payment_provider_query_failed:
      'Chưa liên lạc được với cổng thanh toán. Chưa có xác nhận thanh toán mới.',
    invalid_manual_receipt: 'Cần nhập đúng hình thức, mã biên nhận, số tiền và lý do xác nhận.',
    provider_reference_mismatch:
      'Mã giao dịch do cổng trả về không khớp. Chưa ghi nhận thanh toán.',
    event_payout_preview_changed:
      'Khoản chi trả đã thay đổi sau khi xem: có đơn mới, hoàn tiền hoặc cập nhật ở nơi khác. Hãy tải lại và kiểm tra số tiền trước khi xác nhận.',
    event_payout_currency_mismatch:
      'Đơn hàng có loại tiền không khớp sự kiện. Cần đối chiếu dữ liệu trước khi chi trả.',
    event_payout_unsettled_orders:
      'Sự kiện còn đơn đang hoàn tiền hoặc chưa hoàn tất đối soát thanh toán. Chưa thể chi trả cả nhóm.',
    event_payout_unknown_amount:
      'Có đơn chưa xác định khoản phải trả hoặc trạng thái chi trả. Cần hoàn tất đối soát dữ liệu trước.',
    event_payout_negative_order:
      'Có khoản phải trả âm cần xử lý bù trừ riêng trước khi chi trả theo sự kiện.',
    no_positive_payout_amount: 'Nhóm đơn không có khoản tiền dương để chi trả.',
    payout_reference_required: 'Vui lòng nhập mã giao dịch chi trả, tối đa 200 ký tự.',
    payout_preview_required: 'Hãy tải lại khoản chi trả để xác nhận đúng số đơn và tổng tiền.',
    '2012': 'Thành viên vừa thay đổi ở nơi khác. Hãy tải lại danh sách rồi thử lại.',
    '2013': 'Không thể thực hiện vì tổ chức phải còn ít nhất một owner hợp lệ.',
    '2014': 'Bạn không thể tự tạm đình chỉ hoặc rời khỏi tổ chức.',
    '2015': 'Vai trò hệ thống chỉ được quản lý bởi seed catalog. Hãy tạo vai trò tùy chỉnh.',
    '2016': 'Tổ chức hiện đã có owner hợp lệ. Không thể thay thế owner.',
  };
  if (error instanceof ApiError && error.status === 403) {
    if (session && session.privilegedMfaRequired !== false && session.isMfa !== true)
      return 'Bạn thiếu quyền hoặc cần xác thực hai bước. Vào Tài khoản → Bảo mật rồi đăng nhập lại bằng MFA.';
    return 'Bạn không có quyền thực hiện thao tác này. Hãy kiểm tra quyền tài khoản hoặc phạm vi tổ chức.';
  }
  if (typeof error === 'string') return messages[error] ?? 'Không thực hiện được yêu cầu.';
  return error instanceof ApiError && error.problem?.error
    ? (messages[error.problem.error] ?? error.message)
    : error instanceof Error
      ? error.message
      : 'Không thực hiện được yêu cầu.';
}
