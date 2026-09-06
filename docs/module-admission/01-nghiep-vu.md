# Admission — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Nhân viên soát vé theo suất diễn được phân công

**Mục tiêu:** Xác minh và ghi nhận vào cổng đúng một lần.

**Phụ thuộc:** Đề xuất: Ticketing, Identity và PostgreSQL; báo cáo đọc check-in.

**Rủi ro chi phối:** Chưa có kiểm tra QR và giao dịch chống quét lặp.

**Kết luận production-ready:** Chưa. Nhóm này còn 2 chức năng P0 và 3 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [ADMISSION-001](#ADMISSION-001) | Xác minh QR trước check-in | P0 | CHƯA TRIỂN KHAI |
| [ADMISSION-002](#ADMISSION-002) | Check-in vé atomic chống quét lặp | P0 | CHƯA TRIỂN KHAI |
| [ADMISSION-003](#ADMISSION-003) | Thống kê vào cổng | P1 | CHƯA TRIỂN KHAI |

<a id="ADMISSION-001"></a>
## ADMISSION-001 — Xác minh QR trước check-in

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò nhân viên soát vé theo suất diễn được phân công, tôi cần xác minh qr trước check-in để xác minh và ghi nhận vào cổng đúng một lần.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực staff được gán đúng show.
2. Parse token giới hạn chiều dài.
3. Xác minh signature/kid/version/expiry.
4. Đọc ticket và so show/status.
5. Trả Valid hoặc reason; không đổi trạng thái.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có QR verification và scope phân công show.

**Dữ liệu vào**

showId uuid; qrToken string1..4096; staff từ session.

**Dữ liệu ra**

200 {valid:boolean,ticketId?:uuid,reason:Valid|InvalidToken|WrongShow|Expired|Revoked|AlreadyUsed};401/403/429.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<TicketValidationResult> ValidateTicketAsync(Guid showId, string qrToken, Guid staffId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="ADMISSION-002"></a>
## ADMISSION-002 — Check-in vé atomic chống quét lặp

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò nhân viên soát vé theo suất diễn được phân công, tôi cần check-in vé atomic chống quét lặp để xác minh và ghi nhận vào cổng đúng một lần.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh token và quyền như validate.
2. Bắt đầu transaction.
3. Conditional update ticket Issued của đúng show sang CheckedIn.
4. Ghi checkin unique TicketId với staff/gate/time.
5. Nếu affected0 phân loại AlreadyUsed/Revoked.
6. Commit và trả Accepted.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có check-in endpoint/database; không có chống nhiều scanner.

**Dữ liệu vào**

showId UUID; qrToken1..4096; gateId1..64; Idempotency-Key1..255.

**Dữ liệu ra**

200 {result:'Accepted',checkInId,ticketId,checkedInAt};409 {reason:'AlreadyUsed'|'Revoked'};400/401/403.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<CheckInResult> CheckInAsync(Guid showId, string qrToken, string gateId, Guid staffId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="ADMISSION-003"></a>
## ADMISSION-003 — Thống kê vào cổng

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò nhân viên soát vé theo suất diễn được phân công, tôi cần thống kê vào cổng để xác minh và ghi nhận vào cổng đúng một lần.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực organizer/show scope.
2. Đếm checkin đã commit theo show/gate/time.
3. Trả total/checkedIn/remaining với thời điểm thống kê.
4. Không coi dữ liệu scan client là lượt vào.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có aggregate/report checkin production.

**Dữ liệu vào**

showId uuid; from/to UTC optional hợp lệ.

**Dữ liệu ra**

200 {showId,issued,checkedIn,remaining,byGate,asOf};401/403/404.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<CheckInStats> GetCheckInStatsAsync(Guid showId, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
