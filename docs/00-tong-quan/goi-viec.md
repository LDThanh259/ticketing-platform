# Gói công việc theo chức năng

> Một gói cho mỗi chức năng trong [báo cáo tổng hợp](bao-cao-ra-soat-tong-hop.md). Độ phức tạp tương đối: S ≤ 1 ngày kỹ sư, M 2–3 ngày, L 4–7 ngày, XL cần tách lát dọc hoặc nhiều module; đây là ước lượng sơ bộ, chưa phải cam kết lịch.

## Prerequisite — OPENAPI-BASEPATH-001

- **Trạng thái:** Chưa triển khai; prerequisite riêng trước khi regenerate client hoặc triển khai API Admission.
- **Phạm vi:** Đối chiếu từng path/server của `docs/api/openapi.yaml` với route thực tế. Giữ `servers: /api/v1` cho các operation thực sự mount dưới `/api/v1`; các operation root `/api/...` phải override `servers: /` theo pattern Booking/Payment. Quyết định và danh sách mismatch hiện tại nằm trong [report readiness Phase 9](../reports/2026-09-30-phase-9-admission-readiness.md).
- **Hoàn thành khi:** spec route mapping được review đối chiếu runtime; `check:api` pass và các call site bị ảnh hưởng được cập nhật có chủ đích. Không regenerate `api.generated.ts` trước gate này.

<a id="wp-admission-001"></a>
## WP-ADMISSION-001 — Xác minh QR trước check-in

- **Module:** Admission.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-admission/01-nghiep-vu.md#ADMISSION-001), [kỹ thuật](../module-admission/02-ky-thuat.md#ADMISSION-001), [triển khai](../module-admission/03-trien-khai.md#ADMISSION-001).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo online validation; QR không hợp lệ trả reason nhưng không lộ PII; giới hạn 4096 ký tự token và rate limit đề xuất120/phút/staff.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào ADMISSION-001.

<a id="wp-admission-002"></a>
## WP-ADMISSION-002 — Check-in vé atomic chống quét lặp

- **Module:** Admission.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-admission/01-nghiep-vu.md#ADMISSION-002), [kỹ thuật](../module-admission/02-ky-thuat.md#ADMISSION-002), [triển khai](../module-admission/03-trien-khai.md#ADMISSION-002).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Unique checkin ticketId, atomic state change; key idempotency riêng lần quét; request lặp cùng key trả cùng result, key khác đã dùng báo AlreadyUsed; test100scanner chỉ1Accepted.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào ADMISSION-002.

<a id="wp-booking-001"></a>
## WP-BOOKING-001 — Tạo hold cho ghế và GA

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-001), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-001), [triển khai](../module-booking/03-trien-khai.md#BOOKING-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Validate từng quantity trước cộng bằng checked arithmetic; resolve đủ tất cả bucket; đếm vé theo hạng gồm seats+GA; kiểm tra saleStart/saleEnd và show/event đang bán. Giữ chữ ký HandleAsync; thêm test giỏ rỗng, bucket lạ, min>1, hai hạng với max khác nhau và rollback partial.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-001.

<a id="wp-booking-002"></a>
## WP-BOOKING-002 — Replay và xung đột idempotency hold

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-002), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-002), [triển khai](../module-booking/03-trien-khai.md#BOOKING-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Lưu response snapshot gồm HoldId và HoldExpiresAt khi complete hoặc đọc holds; server tự tạo fingerprint SHA-256 từ payload chuẩn; kiểm tra retention trước replay; reject retry expired hold bằng 409; test replay sau đổi Catalog và sau hold expiry.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-002.

<a id="wp-booking-003"></a>
## WP-BOOKING-003 — API tạo hold công khai

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-003), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-003), [triển khai](../module-booking/03-trien-khai.md#BOOKING-003).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo POST /api/booking/holds; giữ server fingerprint, chống CSRF cho cookie, quota đề xuất 20 request/phút/actor; trả 409 nếu tồn kho không đủ; không mở guest checkout trước có actor guest bền vững.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-003.

<a id="wp-booking-006"></a>
## WP-BOOKING-006 — Checkout và tạo order từ hold

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-006), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-006), [triển khai](../module-booking/03-trien-khai.md#BOOKING-006).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo handler với server pricing; giá đổi yêu cầu khách xác nhận lại trước tạo; thêm buyer fields, acceptance version/time và price snapshot; định nghĩa tiền VND integer đồng, không dùng decimal fraction. Lưu idempotency response atomic.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-006.

<a id="wp-booking-008"></a>
## WP-BOOKING-008 — Xác nhận hold nội bộ

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-008), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-008), [triển khai](../module-booking/03-trien-khai.md#BOOKING-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Không dùng endpoint này như bằng chứng đã thanh toán; khóa hold khi đọc, kiểm tra chính xác số inventory còn thuộc hold; hoàn thiện GA conversion trong cùng transaction; audit bền vững, test confirm/expiry và confirm/confirm. Kiểm chứng hai policy rate limit thực sự cùng có hiệu lực.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-008.

<a id="wp-catalog-002"></a>
## WP-CATALOG-002 — Sửa địa điểm

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-002), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-002), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Truyền actor từ ICurrentUserContext tới handler; kiểm tra quyền quản lý venue phía server; tenant khác nhận 404, không đổi bất kỳ trường nào.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-002.

<a id="wp-catalog-004"></a>
## WP-CATALOG-004 — Tạo hạng vé

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-004), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-004), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Kiểm tra event.Status==Draft trước thêm; xác minh section thuộc venue và show; MVP seated dùng một TicketType cho mỗi section/show hoặc mapping seat subset rõ ràng. Test Published bị409 và không provision trùng ghế.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-004.

<a id="wp-catalog-009"></a>
## WP-CATALOG-009 — Liệt kê sự kiện công khai

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-009), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-009), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Tách PublicEventDto theo whitelist trường hiển thị; không trả thông tin ngân hàng, thông tin nội bộ; thêm kiểm thử JSON public không chứa các trường này.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-009.

<a id="wp-catalog-010"></a>
## WP-CATALOG-010 — Xem sự kiện công khai

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-010), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-010), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Tách PublicEventDto theo whitelist trường hiển thị; không trả thông tin ngân hàng, thông tin nội bộ; thêm kiểm thử JSON public không chứa các trường này.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-010.

<a id="wp-catalog-015"></a>
## WP-CATALOG-015 — Gửi duyệt và tự động publish

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-015), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-015), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-015).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Enlist CatalogDbContext và outbox INSERT vào một connection/transaction; rollback cả trạng thái lẫn message khi một bước lỗi; thử kill tiến trình giữa hai bước. Bổ sung approve/reject cho policy yêu cầu review.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-015.

<a id="wp-catalog-017"></a>
## WP-CATALOG-017 — Duyệt hoặc từ chối event thủ công

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-017), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-017), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-017).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Thêm review API, expectedVersion, reason bắt buộc khi reject; organizer không tự approve khi policy Required; không tin AutoApprove từ request.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-017.

<a id="wp-frontend-004"></a>
## WP-FRONTEND-004 — Chi tiết sự kiện và rich text

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-004), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-004), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Sanitize HTML theo allowlist tại backend khi ghi và khi đọc dữ liệu cũ; loại script/event attributes/javascript URL/iframe không tin cậy; giới hạn URL protocol. Test stored XSS gửi qua API trực tiếp, không chỉ Tiptap.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-004.

<a id="wp-identity-042"></a>
## WP-IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-042), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-042), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-042).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Thêm policy mapping verified acr/amr và Keycloak realm policy; không tin claim do client gửi; chứng minh tài khoản admin không MFA bị từ chối.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-042.

<a id="wp-identity-mig"></a>
## WP-IDENTITY-MIG — Migration Keycloak sang ASP.NET Identity + OpenIddict

- **Module:** Identity + Frontend + Operations.
- **Ưu tiên / độ phức tạp:** P0 / XL, bắt buộc chia task.
- **Phạm vi:** [kiến trúc](../module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md), [16 work packages](../module-identity/05-migration-work-packages.md), [runbook](../module-identity/06-migration-deployment-runbook.md), [prompt/bàn giao agent](../module-identity/07-migration-agent-prompts-and-handoff.md).
- **Kết quả cần đạt:** Custom register/login/reset-password/TOTP UI; OpenIddict issuer/JWKS/token; giữ BFF session/RBAC/user ID; import + forced reset; canary/rollback; hết runtime dependency Keycloak sau grace window.
- **Công việc:** Thực hiện tuần tự `IDENTITY-MIG-001..016` theo dependency graph; mỗi ID là một branch/agent/report riêng, không giao toàn bộ WP cho một agent.
- **Hoàn thành khi:** chỉ sau `IDENTITY-MIG-016`; production single issuer OpenIddict, regression/security/reconciliation pass, rollback đã diễn tập và Keycloak secret/runtime đã thu hồi theo retention.

<a id="wp-inventory-005"></a>
## WP-INVENTORY-005 — Chốt bán inventory

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-005), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-005), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Bổ sung chuyển counter GA atomic; xác minh mọi unit còn thuộc hold và HoldExpiresAt>dbNow; thiếu unit rollback. Không lấy allocation đã Released để bán lần nữa; test confirm GA, replay và expiry đồng thời.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-005.

<a id="wp-inventory-006"></a>
## WP-INVENTORY-006 — Provision ghế khi event publish

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-006), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-006), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chỉ bắt unique violation 23505 đúng index dự kiến; cancellation và DB errors propagate; kiểm tra đủ seat và ticketType của winner trước ghi inbox.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-006.

<a id="wp-inventory-008"></a>
## WP-INVENTORY-008 — Tiếp nhận catalog.event.published

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-008), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-008), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Missing section/capacity không hợp lệ phải quarantine/retry và báo trạng thái provisioning lỗi; lưu lỗi theo event/ticketType; không công bố sale ready trước kiểm đủ inventory.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-008.

<a id="wp-mapdefinition-002"></a>
## WP-MAPDEFINITION-002 — Lưu sơ đồ venue

- **Module:** MapDefinition.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-mapdefinition/01-nghiep-vu.md#MAPDEFINITION-002), [kỹ thuật](../module-mapdefinition/02-ky-thuat.md#MAPDEFINITION-002), [triển khai](../module-mapdefinition/03-trien-khai.md#MAPDEFINITION-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Kiểm tra quyền trên venue trước truy vấn ghi; reject sửa map đã gắn show published bằng 409; tạo version mới khi thay đổi; validate nhãn hàng trùng và kiểm thử stable ID.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MAPDEFINITION-002.

<a id="wp-mapdefinition-004"></a>
## WP-MAPDEFINITION-004 — Version sơ đồ bất biến cho published show

- **Module:** MapDefinition.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-mapdefinition/01-nghiep-vu.md#MAPDEFINITION-004), [kỹ thuật](../module-mapdefinition/02-ky-thuat.md#MAPDEFINITION-004), [triển khai](../module-mapdefinition/03-trien-khai.md#MAPDEFINITION-004).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Thêm MapVersion và Show.MapVersionId; published version read-only; migrate show hiện có bằng snapshot có kiểm chứng seat IDs, không xóa/reassign inventory đang giữ hoặc sold.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MAPDEFINITION-004.

<a id="wp-media-001"></a>
## WP-MEDIA-001 — Upload trực tiếp

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-001), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-001), [triển khai](../module-media/03-trien-khai.md#MEDIA-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-001.

<a id="wp-media-002"></a>
## WP-MEDIA-002 — Tạo yêu cầu upload có URL

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-002), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-002), [triển khai](../module-media/03-trien-khai.md#MEDIA-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-002.

<a id="wp-media-004"></a>
## WP-MEDIA-004 — Xem chi tiết asset

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-004), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-004), [triển khai](../module-media/03-trien-khai.md#MEDIA-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-004.

<a id="wp-media-005"></a>
## WP-MEDIA-005 — Tải asset

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-005), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-005), [triển khai](../module-media/03-trien-khai.md#MEDIA-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-005.

<a id="wp-media-006"></a>
## WP-MEDIA-006 — Xóa asset

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-006), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-006), [triển khai](../module-media/03-trien-khai.md#MEDIA-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-006.

<a id="wp-media-007"></a>
## WP-MEDIA-007 — Ghi object theo storage key

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-007), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-007), [triển khai](../module-media/03-trien-khai.md#MEDIA-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Canonicalize đường dẫn rồi kiểm tra nằm trong root với separator boundary; từ chối absolute/parent traversal và đường qua symlink; bỏ key tùy ý khỏi API công khai, dùng upload session owner+expiry và quyền đọc asset.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-007.

<a id="wp-media-008"></a>
## WP-MEDIA-008 — Đọc object theo storage key

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-008), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-008), [triển khai](../module-media/03-trien-khai.md#MEDIA-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Canonicalize đường dẫn rồi kiểm tra nằm trong root với separator boundary; từ chối absolute/parent traversal và đường qua symlink; bỏ key tùy ý khỏi API công khai, dùng upload session owner+expiry và quyền đọc asset.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-008.

<a id="wp-media-009"></a>
## WP-MEDIA-009 — Khởi tạo upload chia phần

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-009), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-009), [triển khai](../module-media/03-trien-khai.md#MEDIA-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-009.

<a id="wp-media-010"></a>
## WP-MEDIA-010 — Gửi một phần upload

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-010), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-010), [triển khai](../module-media/03-trien-khai.md#MEDIA-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Đọc session dưới owner scope; chỉ InProgress và chưa hết hạn; partNumber 1..TotalParts; byte thực nhận không vượt ChunkSizeBytes, part cuối đúng remaining; upsert idempotent theo session/part với checksum.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-010.

<a id="wp-media-011"></a>
## WP-MEDIA-011 — Liệt kê phần để tiếp tục upload

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-011), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-011), [triển khai](../module-media/03-trien-khai.md#MEDIA-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-011.

<a id="wp-media-013"></a>
## WP-MEDIA-013 — Hủy upload chia phần

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-013), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-013), [triển khai](../module-media/03-trien-khai.md#MEDIA-013).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-013.

<a id="wp-media-014"></a>
## WP-MEDIA-014 — Liệt kê asset

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-014), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-014), [triển khai](../module-media/03-trien-khai.md#MEDIA-014).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Yêu cầu session xác thực cho mutation; lấy uploader từ server; chỉ owner hoặc quyền quản trị được thao tác. Download public chỉ áp asset Ready được công bố; trả 404 cho private của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-014.

<a id="wp-notification-001"></a>
## WP-NOTIFICATION-001 — Liệt kê template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-001), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-001), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-001.

<a id="wp-notification-002"></a>
## WP-NOTIFICATION-002 — Xem template theo ID

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-002), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-002), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-002.

<a id="wp-notification-003"></a>
## WP-NOTIFICATION-003 — Xem template theo mã

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-003), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-003), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-003.

<a id="wp-notification-004"></a>
## WP-NOTIFICATION-004 — Tạo template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-004), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-004), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-004.

<a id="wp-notification-005"></a>
## WP-NOTIFICATION-005 — Cập nhật template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-005), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-005), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-005.

<a id="wp-notification-006"></a>
## WP-NOTIFICATION-006 — Liệt kê phiên bản template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-006), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-006), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-006.

<a id="wp-notification-007"></a>
## WP-NOTIFICATION-007 — Xem phiên bản template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-007), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-007), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-007.

<a id="wp-notification-008"></a>
## WP-NOTIFICATION-008 — Thêm phiên bản template

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-008), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-008), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp permission notification.templates.manage cho tạo/sửa/version; read theo quyền quản trị phù hợp. Customer thường nhận 403; log actor và thay đổi. Khóa parent template trong transaction, tạo version unique(templateId,version), cập nhật current và commit cùng lúc; retry conflict hữu hạn.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-008.

<a id="wp-notification-009"></a>
## WP-NOTIFICATION-009 — Gửi thông báo SignalR nội bộ

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-009), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-009), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chỉ service principal có permission notification.internal.send; chặn route ở ingress public, validate target/payload và rate limit; user thường nhận 403.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-009.

<a id="wp-van_hanh-002"></a>
## WP-VAN_HANH-002 — Migration và boot database sạch

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-002), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-002), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Review initial migration Booking hiện có và đưa BookingDbContext vào migration job/trình tự phụ thuộc; chạy empty-DB smoke và upgrade existing DB; startup app không tự ghi schema khi Production trừ job chủ đích.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-002.

<a id="wp-payment-001"></a>
## WP-PAYMENT-001 — Tạo lần thanh toán VNPAY

- **Module:** Payment.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-payment/01-nghiep-vu.md#PAYMENT-001), [kỹ thuật](../module-payment/02-ky-thuat.md#PAYMENT-001), [triển khai](../module-payment/03-trien-khai.md#PAYMENT-001).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo persistence payment_attempts, provider ref unique; timeout hữu hạn; chỉ 1 active attempt/order theo giả định MVP; tài liệu adapter cần đối chiếu contract sandbox của merchant trước tích hợp.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào PAYMENT-001.

<a id="wp-payment-002"></a>
## WP-PAYMENT-002 — Nhận và xác minh IPN thanh toán

- **Module:** Payment.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-payment/01-nghiep-vu.md#PAYMENT-002), [kỹ thuật](../module-payment/02-ky-thuat.md#PAYMENT-002), [triển khai](../module-payment/03-trien-khai.md#PAYMENT-002).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. API provider không dựa cookie/CSRF; xác thực chữ ký bắt buộc; không phát hành khi sai amount/reference. Lưu raw payload đã giới hạn, mã hóa phần nhạy cảm; unique event+attempt bảo vệ replay; test duplicate, tamper, amount sai, unknown ref, retry/crash.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào PAYMENT-002.

<a id="wp-payment-003"></a>
## WP-PAYMENT-003 — Thanh toán đến muộn và hàng chờ hoàn tiền

- **Module:** Payment.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-payment/01-nghiep-vu.md#PAYMENT-003), [kỹ thuật](../module-payment/02-ky-thuat.md#PAYMENT-003), [triển khai](../module-payment/03-trien-khai.md#PAYMENT-003).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Thêm payment_exceptions unique attempt/type; order giữ Expired, không phát vé; liên kết yêu cầu refund toàn phần và reconciliation; test success đúng thời điểm expiry chỉ có một nhánh thắng.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào PAYMENT-003.

<a id="wp-payment-004"></a>
## WP-PAYMENT-004 — Hoàn tiền toàn phần

- **Module:** Payment.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-payment/01-nghiep-vu.md#PAYMENT-004), [kỹ thuật](../module-payment/02-ky-thuat.md#PAYMENT-004), [triển khai](../module-payment/03-trien-khai.md#PAYMENT-004).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Chọn mặc định không mở inventory; retry không tạo refund thứ hai; timeout chuyển UnknownPendingReconciliation thay báo thất bại chắc chắn; amount/currency server-owned.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào PAYMENT-004.

<a id="wp-nen_tang-006"></a>
## WP-NEN_TANG-006 — Ghi và claim outbox

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-006), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-006), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm overload nhận connection/transaction hoặc EF outbox cùng context; claim cập nhật leaseUntil atomically và predicate loại leased; message consumer phải idempotent; test crash và2replica.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-006.

<a id="wp-nen_tang-007"></a>
## WP-NEN_TANG-007 — Dispatch outbox tới consumer

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P0 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-007), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-007), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Dispatch từng consumer phù hợp; giữ inbox theo consumer để retry không lặp side effect; unknown critical event báo failure/quarantine; test2consumer trong đó một lỗi rồi replay.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-007.

<a id="wp-ticketing-001"></a>
## WP-TICKETING-001 — Phát hành vé sau Paid

- **Module:** Ticketing.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-ticketing/01-nghiep-vu.md#TICKETING-001), [kỹ thuật](../module-ticketing/02-ky-thuat.md#TICKETING-001), [triển khai](../module-ticketing/03-trien-khai.md#TICKETING-001).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo tickets với UUID, order/item/show/owner/status/version và unique(orderItemId,ordinal); số ticket bằng tổng quantity; không phát khi order chưa Paid; replay phải trả cùng ID.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào TICKETING-001.

<a id="wp-ticketing-002"></a>
## WP-TICKETING-002 — Xem vé và QR của khách

- **Module:** Ticketing.
- **Ưu tiên / độ phức tạp:** P0 / XL.
- **Phạm vi:** [nghiệp vụ](../module-ticketing/01-nghiep-vu.md#TICKETING-002), [kỹ thuật](../module-ticketing/02-ky-thuat.md#TICKETING-002), [triển khai](../module-ticketing/03-trien-khai.md#TICKETING-002).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo GET /api/tickets và /{id}; token ký cần key rotation với kid; chữ ký không ngăn ảnh chụp QR, chống sử dụng lại nằm ở Admission; private Cache-Control no-store.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào TICKETING-002.

<a id="wp-admission-003"></a>
## WP-ADMISSION-003 — Thống kê vào cổng

- **Module:** Admission.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-admission/01-nghiep-vu.md#ADMISSION-003), [kỹ thuật](../module-admission/02-ky-thuat.md#ADMISSION-003), [triển khai](../module-admission/03-trien-khai.md#ADMISSION-003).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Query chỉ tenant được phép; index showId/checkedInAt; tránh lộ customer PII cho mọi staff; bắt đầu bằng DB aggregate không tạo hệ thống analytics riêng.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào ADMISSION-003.

<a id="wp-booking-004"></a>
## WP-BOOKING-004 — Đọc hold của chính actor

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-004), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-004), [triển khai](../module-booking/03-trien-khai.md#BOOKING-004).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo GET /api/booking/holds/{id}; chỉ owner, khác owner trả 404; trả 200 với effectiveStatus=Expired cho hold hết hạn; dùng snapshot inventory chỉ để hiển thị.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-004.

<a id="wp-booking-005"></a>
## WP-BOOKING-005 — Hủy hold chủ động

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-005), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-005), [triển khai](../module-booking/03-trien-khai.md#BOOKING-005).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Thêm cancel idempotent theo hold; không release inventory đã Sold hoặc được tái giữ bởi hold khác; cùng lock order với confirm/expiry.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-005.

<a id="wp-booking-007"></a>
## WP-BOOKING-007 — Lịch sử và chi tiết đơn của khách

- **Module:** Booking.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-booking/01-nghiep-vu.md#BOOKING-007), [kỹ thuật](../module-booking/02-ky-thuat.md#BOOKING-007), [triển khai](../module-booking/03-trien-khai.md#BOOKING-007).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo GET /api/booking/orders?page=1&pageSize=20 và /{id}; pageSize 1..100; không cho đoán ID đọc đơn người khác; order status chỉ đọc từ DB.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào BOOKING-007.

<a id="wp-catalog-005"></a>
## WP-CATALOG-005 — Liên kết hạng vé với khu vực và sửa capacity

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-005), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-005), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Lọc othersCapacity theo ticketType.ShowId; kiểm tra section.CatalogVenueId==event.VenueId; preserve null-vs-unspecified. Test2shows mỗi show dùng đủ capacity đều hợp lệ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-005.

<a id="wp-catalog-018"></a>
## WP-CATALOG-018 — Tự cập nhật trạng thái suất diễn

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-018), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-018), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-018).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Kiểm tra cancel không bị worker ghi đè; test biên start/end UTC và song song cancel; sale validation tại hold không phụ thuộc độ trễ worker.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-018.

<a id="wp-catalog-019"></a>
## WP-CATALOG-019 — Đóng/mở bán hạng vé theo thời gian

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-019), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-019), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-019).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ worker phục vụ hiển thị; validate sale window theo DBtime trong hold/order; test khoảng đúng saleEnd không được giữ mới và tick bị trì hoãn.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-019.

<a id="wp-catalog-020"></a>
## WP-CATALOG-020 — Hoàn tất event khi mọi show kết thúc

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-020), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-020), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-020).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Theo dõi số event đổi trạng thái hoặc ChangeTracker.HasChanges trước SaveChanges; test event Published với tất cả show đã Completed từ trước và không có ticket transition.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-020.

<a id="wp-frontend-001"></a>
## WP-FRONTEND-001 — Routing và bảo vệ trang

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-001), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-001), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Khôi phục route CatalogPage hoặc đổi mọi CTA sang route có thật; kiểm tra back/refresh/deep link; không flash nội dung đặc quyền trước session load.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-001.

<a id="wp-frontend-002"></a>
## WP-FRONTEND-002 — Trang chủ và phân nhóm sự kiện

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-002), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-002), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Production chỉ hiển thị dữ liệu API; giữ mock trong template không được mount production; empty/error có trạng thái riêng; retry API không tạo card trùng.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-002.

<a id="wp-frontend-003"></a>
## WP-FRONTEND-003 — Tìm kiếm và lọc danh mục

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-003), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-003), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Đề xuất q<=200, category<=100, from/to UTC, pageSize1..100; implement DB search đơn giản có index và API paging, đồng bộ URL query; chưa cần Elasticsearch.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-003.

<a id="wp-frontend-005"></a>
## WP-FRONTEND-005 — Tạo sự kiện qua wizard

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-005), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-005), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ created event ID ngay sau create thành công; checkpoint IDs show/ticket; chỉ retry phần chưa hoàn tất. Server cung cấp idempotency hoặc draft upsert; test lỗi ở show thứ2 và nhấn lưu2lần.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-005.

<a id="wp-frontend-006"></a>
## WP-FRONTEND-006 — Sửa lịch và hạng vé trong wizard

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-006), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-006), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm API update show/ticket draft cho các field cho phép; hoặc khóa trường chưa hỗ trợ để không báo đã lưu sai. Dùng ID stable và expectedVersion, reject update published.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-006.

<a id="wp-frontend-008"></a>
## WP-FRONTEND-008 — Vẽ polygon và chỉnh khu vực

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-008), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-008), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test canvas scale/zoom khi đặt đỉnh, polygon invalid, keyboard và beforeunload; giữ giới hạn100sections và200rows/seats; không cho save published map sau bổ sung server guard.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-008.

<a id="wp-frontend-009"></a>
## WP-FRONTEND-009 — Chỉnh hàng và layout ghế

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-009), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-009), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Đồng nhất preview DTO với editorZoneToRequest thay tạo bản rút gọn; test reload giữ đúng seat IDs,tọa độ và IsActive; nhãn hàng không trùng.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-009.

<a id="wp-frontend-010"></a>
## WP-FRONTEND-010 — Upload và xoay ảnh nền map

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-010), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-010), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Kiểm thử4lần xoay trở về tọa độ gốc, ảnh thiếu/404 và restart storage; chỉ accept media Ready thuộc actor hoặc public.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-010.

<a id="wp-frontend-011"></a>
## WP-FRONTEND-011 — Lưu map và liên kết hạng vé

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-011), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-011), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chỉ bỏ key relink thành công; giữ phần lỗi và dirty=true; dùng saved result để map section mới trước relink; validate server cùng show/venue, không chỉ FE.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-011.

<a id="wp-frontend-013"></a>
## WP-FRONTEND-013 — Viewer sơ đồ và chọn khu vực

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-013), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-013), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-013).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm seat/GA selection với inventory IDs đúng show, snapshot và hold API sau khi Booking sẵn sàng; disable buy với lý do rõ khi capability chưa bật.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-013.

<a id="wp-frontend-014"></a>
## WP-FRONTEND-014 — Đồng bộ availability và reconnect

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-014), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-014), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-014).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Mount client theo selectedShow; subscribe rồi lấy snapshot với buffer updates/reconcile hoặc snapshot lần2 sau join; test gap trong lúc load và reconnect sang instance khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-014.

<a id="wp-frontend-015"></a>
## WP-FRONTEND-015 — Đăng nhập và phiên BFF trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-015), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-015), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-015).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test user locked/banned, expiry, callback fail và two-tab logout; không lưu access/refresh token vào localStorage; giữ UI permission chỉ là hiển thị.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-015.

<a id="wp-frontend-025"></a>
## WP-FRONTEND-025 — Dashboard doanh thu và báo cáo organizer

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-025), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-025), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-025).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo GET /api/organizer/events/{id}/report và /orders/export; report chỉ doanh thu gross chưa đối soát payout; CSV escape công thức bắt đầu =,+,-,@; masking email/phone theo permission.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-025.

<a id="wp-identity-040"></a>
## WP-IDENTITY-040 — Onboarding và trạng thái tổ chức

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-040), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-040), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-040).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Đề xuất bổ sung trong Identity tổ chức, không sao chép bank fields mỗi event thành onboarding; trả DTO masking; chỉ Active mới mở bán.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-040.

<a id="wp-identity-041"></a>
## WP-IDENTITY-041 — Kiểm tra quyền effective và cache invalidation

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-041), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-041), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-041).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Acceptance revoke override/membership ở A phải bị từ chối ở B trong giới hạn được định nghĩa; dùng database revision khi cần, không thêm distributed cache nếu revision check đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-041.

<a id="wp-inventory-001"></a>
## WP-INVENTORY-001 — Giữ ghế nguyên tử

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-001), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-001), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ WHERE trực tiếp trên row tránh tái tạo NOT EXISTS bug cũ; bắt buộc tất cả caller rollback khi Success=false; nghiệm thu concurrent và partial availability trên PostgreSQL.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-001.

<a id="wp-inventory-002"></a>
## WP-INVENTORY-002 — Giữ capacity GA và allocation

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-002), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-002), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ quantity>0 ở boundary và service; kiểm tra overflow tổng; test 300 contenders capacity100 và rollback đồng thời allocation/counter.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-002.

<a id="wp-inventory-003"></a>
## WP-INVENTORY-003 — Giải phóng ghế hết hạn

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-003), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-003), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ recheck status/expiry trong UPDATE; test seat được rehold trước sweep không bị release; đo backlog với batch500 và interval10s.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-003.

<a id="wp-inventory-004"></a>
## WP-INVENTORY-004 — Giải phóng GA hết hạn

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-004), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-004), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test hai worker không double decrement, sold/expiry race và counter không âm; giao dịch cần khóa cùng thứ tự với MarkSoldAsync.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-004.

<a id="wp-inventory-007"></a>
## WP-INVENTORY-007 — Provision bucket GA

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-007), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-007), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Catch hẹp23505; null sau race phải throw; không tự tăng/giảm capacity của bucket đang bán; tạo work package capacity riêng nếu sản phẩm yêu cầu.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-007.

<a id="wp-inventory-009"></a>
## WP-INVENTORY-009 — Snapshot tồn kho theo show

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-009), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-009), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Validate show public hoặc quyền organizer; không tiết lộ draft; ghi rõ snapshot chỉ gợi ý và hold là authoritative; định nghĩa cursor/version có xét GA nếu cần phát hiện gap.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-009.

<a id="wp-inventory-010"></a>
## WP-INVENTORY-010 — Subscribe và unsubscribe SignalR availability

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-010), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-010), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Kiểm tra public visibility event cha và owner draft; giới hạn số subscription/connection; test anonymous, non-public show, đổi show và reconnect.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-010.

<a id="wp-inventory-011"></a>
## WP-INVENTORY-011 — Fanout thay đổi tồn kho qua PostgreSQL

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-011), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-011), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Đo backlog và batch size; log malformed payload không dừng worker; đặt giới hạn bộ nhớ và cơ chế resync khi drop; không coi notification là nguồn quyết định giữ vé.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-011.

<a id="wp-mapdefinition-003"></a>
## WP-MAPDEFINITION-003 — Đọc capacity cho Catalog

- **Module:** MapDefinition.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-mapdefinition/01-nghiep-vu.md#MAPDEFINITION-003), [kỹ thuật](../module-mapdefinition/02-ky-thuat.md#MAPDEFINITION-003), [triển khai](../module-mapdefinition/03-trien-khai.md#MAPDEFINITION-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ DB là source of truth; bổ sung versionId/published guard vào contract khi có version; không cache đến khi có invalidation đo được.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MAPDEFINITION-003.

<a id="wp-media-003"></a>
## WP-MEDIA-003 — Xác nhận object đã upload

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-003), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-003), [triển khai](../module-media/03-trien-khai.md#MEDIA-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. So byte thực với khai báo và quota; sniff MIME từ object; kiểm tra checksum; mismatch giữ Failed/quarantine và không công bố.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-003.

<a id="wp-media-012"></a>
## WP-MEDIA-012 — Hoàn tất upload chia phần

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-012), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-012), [triển khai](../module-media/03-trien-khai.md#MEDIA-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Xác minh đủ dãy 1..TotalParts, tổng byte và checksum trước ghép; response phản ánh asset status thực; video chỉ Ready sau transcode; dùng outbox cho yêu cầu xử lý video.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-012.

<a id="wp-media-015"></a>
## WP-MEDIA-015 — Transcode video và thumbnail

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-015), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-015), [triển khai](../module-media/03-trien-khai.md#MEDIA-015).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Không quảng bá đã transcode; tạo worker thực với xử lý input untrusted, CPU/memory/time budget; failure asset Failed, retry hữu hạn; output tồn tại mới Ready.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-015.

<a id="wp-media-016"></a>
## WP-MEDIA-016 — Dọn phiên upload hết hạn

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-016), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-016), [triển khai](../module-media/03-trien-khai.md#MEDIA-016).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Claim trạng thái trước xóa parts; complete phải kiểm tra state/expiry cùng concurrency token; paginate batch và kiểm thử cleanup/complete race.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-016.

<a id="wp-media-017"></a>
## WP-MEDIA-017 — Worker video RabbitMQ

- **Module:** Media.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-media/01-nghiep-vu.md#MEDIA-017), [kỹ thuật](../module-media/02-ky-thuat.md#MEDIA-017), [triển khai](../module-media/03-trien-khai.md#MEDIA-017).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm reconnect startup, retry queue với dead-letter, không mất request khi DB update/publish lệch; dùng outbox enqueue từ complete upload.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MEDIA-017.

<a id="wp-notification-012"></a>
## WP-NOTIFICATION-012 — Tạo và gửi thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-012), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-012), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Ghi delivery job trong cùng transaction tạo notification; claim từng kênh bằng lease, idempotency theo notificationId/channel, retry hữu hạn và trạng thái thất bại rõ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-012.

<a id="wp-notification-016"></a>
## WP-NOTIFICATION-016 — Liệt kê thông báo cá nhân

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-016), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-016), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-016).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Validate page>=1 và pageSize 1..100 trước query; sort CreatedAt rồi Id ổn định; invalid enum trả 400 thay bỏ qua filter.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-016.

<a id="wp-notification-019"></a>
## WP-NOTIFICATION-019 — Tìm và lọc thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-019), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-019), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-019).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Validate page>=1 và pageSize 1..100 trước query; sort CreatedAt rồi Id ổn định; invalid enum trả 400 thay bỏ qua filter.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-019.

<a id="wp-notification-021"></a>
## WP-NOTIFICATION-021 — Đăng ký token thiết bị

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-021), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-021), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-021).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chọn policy: token thuộc user khác trả 409 DEVICE_TOKEN_OWNERSHIP_CONFLICT; yêu cầu logout/deactivate owner cũ trước đăng ký; không hồi sinh token của người khác.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-021.

<a id="wp-notification-024"></a>
## WP-NOTIFICATION-024 — Gửi email qua Brevo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-024), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-024), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-024).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test với fake HTTP response200/429/5xx/timeout; không log PII/body/api key; retry theo delivery job, không gửi trong DB transaction.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-024.

<a id="wp-notification-026"></a>
## WP-NOTIFICATION-026 — Gửi push FCM và vô hiệu token lỗi

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-026), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-026), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-026).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test invalid token, partial success và credentials thiếu; không báo cả batch thành công nếu chỉ một token thành công; không xuất token vào log.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-026.

<a id="wp-notification-027"></a>
## WP-NOTIFICATION-027 — Worker gửi thông báo theo lịch

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-027), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-027), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-027).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm unique ScheduleId cho notification, claim SKIP LOCKED/lease; lấy metadata snapshot đúng cột; test2worker, crash sau gửi và hủy đồng thời; giữ retry count thay đánh Failed vĩnh viễn sau một lỗi.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-027.

<a id="wp-notification-028"></a>
## WP-NOTIFICATION-028 — Tiếp nhận generic notification qua RabbitMQ

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-028), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-028), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-028).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Thêm messageId/schemaVersion, inbox unique và delivery job; configure retry/DLQ, giữ poison message để vận hành; test delivery lặp và outage lúc startup.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-028.

<a id="wp-van_hanh-001"></a>
## WP-VAN_HANH-001 — Build API và frontend production

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-001), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-001), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Cập nhật solution/CI ở giai đoạn code; dùng đường dẫn project thực trong runbook; NuGetAudit=false hiện không cung cấp chứng cứ dependency scan.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-001.

<a id="wp-van_hanh-003"></a>
## WP-VAN_HANH-003 — Chạy stack local và promotion staging

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-003), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-003), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Staging dùng secret injection, HTTPS/forwarded headers tin cậy, domain public đúng OIDC và DataProtection keys persisted/share; tách admin network. Giữ volume media/DB khi rollback.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-003.

<a id="wp-van_hanh-004"></a>
## WP-VAN_HANH-004 — Kiểm thử và nghiệm thu production

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-004), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-004), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy gói test đúng module trước release và lưu evidence commit/config/command/result; không dùng --no-build nếu chưa build test assembly; đối chiếu từng finding với test assertion.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-004.

<a id="wp-van_hanh-006"></a>
## WP-VAN_HANH-006 — Rollback và giám sát sau phát hành

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-006), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-006), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Go-live theo feature flag, không mở Payment/Ticketing/Admission placeholder; ngưỡng đề xuất lỗi5xx>1% trong5phút hoặc bất kỳ oversell thì dừng tăng traffic; không down -v để rollback.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-006.

<a id="wp-payment-005"></a>
## WP-PAYMENT-005 — Đối soát payment và refund

- **Module:** Payment.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-payment/01-nghiep-vu.md#PAYMENT-005), [kỹ thuật](../module-payment/02-ky-thuat.md#PAYMENT-005), [triển khai](../module-payment/03-trien-khai.md#PAYMENT-005).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Tạo batch100 mỗi5phút là giả định khởi đầu; retry exponential tối đa5 rồi operator queue; không hoàn/phát vé bằng browser return; số lần/query timeout cấu hình.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào PAYMENT-005.

<a id="wp-nen_tang-001"></a>
## WP-NEN_TANG-001 — Ghi event thử nghiệm outbox

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-001), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-001), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chỉ bật trong Development hoặc policy quản trị riêng; không chấp nhận giả mạo event thanh toán/publish từ client.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-001.

<a id="wp-nen_tang-005"></a>
## WP-NEN_TANG-005 — Transaction xuyên Booking và Inventory

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-005), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-005), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Tách trạng thái completed của UoW, không rollback sau commit; trong HandleAsync đặt notification best-effort ngoài catch transaction; test cancel/request timeout tại từng bước.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-005.

<a id="wp-nen_tang-008"></a>
## WP-NEN_TANG-008 — Chuẩn hóa lỗi và correlation

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-008), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-008), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Đồng bộ boundary filter/controllers; preserve HTTP status và code; bỏ nested IActionResult; contract tests cho400/401/403/404/409/422/429/500.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-008.

<a id="wp-nen_tang-009"></a>
## WP-NEN_TANG-009 — Cache quyền và khóa trong tiến trình

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-009), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-009), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ database version-check cho quyền; xác định độ trễ tối đa khi override/membership đổi ở replica khác; test cross-instance nếu scale horizontal.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-009.

<a id="wp-nen_tang-010"></a>
## WP-NEN_TANG-010 — CSRF và session middleware

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P1 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-010), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-010), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ test origin lạ, missing/mismatch token và preflight; webhook chỉ exempt theo route cụ thể và vẫn verify provider signature.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-010.

<a id="wp-ticketing-003"></a>
## WP-TICKETING-003 — Thu hồi vé khi refund hoặc hủy

- **Module:** Ticketing.
- **Ưu tiên / độ phức tạp:** P1 / M.
- **Phạm vi:** [nghiệp vụ](../module-ticketing/01-nghiep-vu.md#TICKETING-003), [kỹ thuật](../module-ticketing/02-ky-thuat.md#TICKETING-003), [triển khai](../module-ticketing/03-trien-khai.md#TICKETING-003).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. MVP cho revoke ticket chưa check-in; ticket đã check-in chuyển operator review, không sửa lịch sử; Admission đọc DB trạng thái cuối cùng, không chỉ tin token còn hạn.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào TICKETING-003.

<a id="wp-catalog-001"></a>
## WP-CATALOG-001 — Tạo địa điểm

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-001), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-001), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-001.

<a id="wp-catalog-003"></a>
## WP-CATALOG-003 — Xem địa điểm

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-003), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-003), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-003.

<a id="wp-catalog-006"></a>
## WP-CATALOG-006 — Đóng bán hạng vé

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-006), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-006), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-006.

<a id="wp-catalog-007"></a>
## WP-CATALOG-007 — Tạo suất diễn

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-007), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-007), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-007.

<a id="wp-catalog-008"></a>
## WP-CATALOG-008 — Hủy suất diễn

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-008), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-008), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-008.

<a id="wp-catalog-011"></a>
## WP-CATALOG-011 — Liệt kê sự kiện của organizer

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-011), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-011), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-011.

<a id="wp-catalog-012"></a>
## WP-CATALOG-012 — Xem bản nháp của organizer

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-012), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-012), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-012.

<a id="wp-catalog-013"></a>
## WP-CATALOG-013 — Tạo sự kiện nháp

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-013), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-013), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-013).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-013.

<a id="wp-catalog-014"></a>
## WP-CATALOG-014 — Sửa sự kiện nháp

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-014), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-014), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-014).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-014.

<a id="wp-catalog-016"></a>
## WP-CATALOG-016 — Hủy sự kiện

- **Module:** Catalog.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-catalog/01-nghiep-vu.md#CATALOG-016), [kỹ thuật](../module-catalog/02-ky-thuat.md#CATALOG-016), [triển khai](../module-catalog/03-trien-khai.md#CATALOG-016).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào CATALOG-016.

<a id="wp-frontend-007"></a>
## WP-FRONTEND-007 — Danh sách sự kiện của organizer

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-007), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-007), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Test event tenant khác không xuất hiện; action lỗi giữ card và thông báo reason; tránh hiển thị Published trước response server.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-007.

<a id="wp-frontend-012"></a>
## WP-FRONTEND-012 — Nhập và xuất JSON map

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-012), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-012), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Version schema rõ ràng; reject unknown version, file quá lớn và ID ngoại venue; không tự publish sau import; test round-trip detailed seats/rotation.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-012.

<a id="wp-frontend-016"></a>
## WP-FRONTEND-016 — Quản trị tài khoản

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-016), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-016), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-016).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-016.

<a id="wp-frontend-017"></a>
## WP-FRONTEND-017 — Quản trị vai trò

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-017), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-017), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-017).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-017.

<a id="wp-frontend-018"></a>
## WP-FRONTEND-018 — Quản trị quyền

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-018), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-018), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-018).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-018.

<a id="wp-frontend-019"></a>
## WP-FRONTEND-019 — Quản trị quyền thành viên tổ chức

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-019), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-019), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-019).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-019.

<a id="wp-frontend-020"></a>
## WP-FRONTEND-020 — Tra cứu audit trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-020), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-020), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-020).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-020.

<a id="wp-frontend-021"></a>
## WP-FRONTEND-021 — Quản lý thông báo trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-021), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-021), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-021).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-021.

<a id="wp-frontend-022"></a>
## WP-FRONTEND-022 — Quản lý template trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-022), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-022), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-022).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-022.

<a id="wp-frontend-023"></a>
## WP-FRONTEND-023 — Cấu hình nhận thông báo trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-023), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-023), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-023).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-023.

<a id="wp-frontend-024"></a>
## WP-FRONTEND-024 — Quản lý thiết bị trên SPA

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-024), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-024), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-024).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-024.

<a id="wp-frontend-026"></a>
## WP-FRONTEND-026 — Trang theme mẫu và template nguồn

- **Module:** Frontend.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-frontend/01-nghiep-vu.md#FRONTEND-026), [kỹ thuật](../module-frontend/02-ky-thuat.md#FRONTEND-026), [triển khai](../module-frontend/03-trien-khai.md#FRONTEND-026).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Ẩn route demo trên production build hoặc gắn nhãn rõ dữ liệu mẫu; inventory UI phải phân biệt dashboard demo và reporting thật; không cần refactor template không được bundle.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào FRONTEND-026.

## Đề xuất Phase 11 — frontend sau API Admission/Ticketing

Các mã dưới đây là work package đề xuất, chưa được owner duyệt. Không triển khai chúng trong Phase 9; dependency và acceptance phải được xác nhận sau khi API/auth contract được chốt.

### WP-FRONTEND-027 — Ví vé của tôi và QR

- **Module:** Frontend; **Phase:** 11; **trạng thái:** đề xuất.
- **Phụ thuộc:** TICKETING-002 (API vé/QR), session/auth cho attendee, OpenAPI base-path prerequisite.
- **Phạm vi đề xuất:** danh sách/chi tiết vé của actor hiện tại, hiển thị QR và trạng thái; không nhận actor ID từ client; xử lý vé revoked/đã dùng; không lưu QR vào cache/log.
- **Acceptance cần owner duyệt:** customer thấy đúng các vé đã phát hành sau Paid; quyền sở hữu và hành vi khi QR hết hạn/revoke được kiểm chứng.

### WP-FRONTEND-028 — Staff scanner và check-in

- **Module:** Frontend; **Phase:** 11; **trạng thái:** đề xuất.
- **Phụ thuộc:** ADMISSION-001/002, auth và staff assignment được owner chốt, scanner API online.
- **Phạm vi đề xuất:** nhập/quét QR, chọn show/gate theo quyền, hiển thị accepted/already-used/wrong-show/revoked; retry giữ nguyên Idempotency-Key.
- **Ngoài phạm vi:** offline queue/LAN sync; offline được ghi tại PD-011.

### WP-FRONTEND-029 — Gate stats

- **Module:** Frontend; **Phase:** 11; **trạng thái:** đề xuất.
- **Phụ thuộc:** ADMISSION-003 API, scope xem dữ liệu và định nghĩa aggregate/refresh được owner duyệt.
- **Phạm vi đề xuất:** tổng check-in theo show/gate trong phạm vi quyền; không hiển thị PII.

<a id="wp-identity-001"></a>
## WP-IDENTITY-001 — Lấy hoặc tạo phiên khách

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-001), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-001), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-001.

<a id="wp-identity-002"></a>
## WP-IDENTITY-002 — Làm mới phiên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-002), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-002), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-002.

<a id="wp-identity-003"></a>
## WP-IDENTITY-003 — Kiểm tra membership tổ chức

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-003), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-003), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-003.

<a id="wp-identity-004"></a>
## WP-IDENTITY-004 — Kiểm tra membership và ẩn tenant

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-004), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-004), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-004.

<a id="wp-identity-005"></a>
## WP-IDENTITY-005 — Khởi tạo đăng nhập OIDC

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-005), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-005), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-005.

<a id="wp-identity-006"></a>
## WP-IDENTITY-006 — Đổi authorization code thành phiên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-006), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-006), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-006).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-006.

<a id="wp-identity-007"></a>
## WP-IDENTITY-007 — Đăng xuất và thu hồi phiên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-007), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-007), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-007).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-007.

<a id="wp-identity-008"></a>
## WP-IDENTITY-008 — Tra cứu audit

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-008), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-008), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-008).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-008.

<a id="wp-identity-009"></a>
## WP-IDENTITY-009 — Liệt kê người dùng

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-009), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-009), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-009).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-009.

<a id="wp-identity-010"></a>
## WP-IDENTITY-010 — Xem chi tiết người dùng

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-010), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-010), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-010.

<a id="wp-identity-011"></a>
## WP-IDENTITY-011 — Cập nhật người dùng

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-011), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-011), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-011.

<a id="wp-identity-012"></a>
## WP-IDENTITY-012 — Khóa tài khoản tạm thời

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-012), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-012), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-012.

<a id="wp-identity-013"></a>
## WP-IDENTITY-013 — Mở khóa tạm thời

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-013), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-013), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-013).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-013.

<a id="wp-identity-014"></a>
## WP-IDENTITY-014 — Cấm tài khoản

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-014), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-014), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-014).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-014.

<a id="wp-identity-015"></a>
## WP-IDENTITY-015 — Bỏ cấm tài khoản

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-015), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-015), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-015).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-015.

<a id="wp-identity-016"></a>
## WP-IDENTITY-016 — Vô hiệu hóa tài khoản

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-016), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-016), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-016).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-016.

<a id="wp-identity-017"></a>
## WP-IDENTITY-017 — Kích hoạt tài khoản

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-017), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-017), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-017).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-017.

<a id="wp-identity-018"></a>
## WP-IDENTITY-018 — Thu hồi mọi phiên người dùng

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-018), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-018), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-018).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-018.

<a id="wp-identity-019"></a>
## WP-IDENTITY-019 — Liệt kê vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-019), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-019), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-019).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-019.

<a id="wp-identity-020"></a>
## WP-IDENTITY-020 — Tạo vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-020), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-020), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-020).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-020.

<a id="wp-identity-021"></a>
## WP-IDENTITY-021 — Sửa vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-021), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-021), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-021).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-021.

<a id="wp-identity-022"></a>
## WP-IDENTITY-022 — Xóa vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-022), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-022), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-022).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-022.

<a id="wp-identity-023"></a>
## WP-IDENTITY-023 — Liệt kê quyền

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-023), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-023), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-023).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-023.

<a id="wp-identity-024"></a>
## WP-IDENTITY-024 — Tạo quyền

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-024), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-024), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-024).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-024.

<a id="wp-identity-025"></a>
## WP-IDENTITY-025 — Xem quyền của vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-025), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-025), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-025).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-025.

<a id="wp-identity-026"></a>
## WP-IDENTITY-026 — Gán quyền cho vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-026), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-026), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-026).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-026.

<a id="wp-identity-027"></a>
## WP-IDENTITY-027 — Bỏ quyền khỏi vai trò

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-027), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-027), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-027).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-027.

<a id="wp-identity-028"></a>
## WP-IDENTITY-028 — Xem vai trò của user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-028), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-028), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-028).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-028.

<a id="wp-identity-029"></a>
## WP-IDENTITY-029 — Gán vai trò cho user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-029), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-029), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-029).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-029.

<a id="wp-identity-030"></a>
## WP-IDENTITY-030 — Bỏ vai trò khỏi user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-030), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-030), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-030).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-030.

<a id="wp-identity-031"></a>
## WP-IDENTITY-031 — Xem override quyền user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-031), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-031), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-031).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-031.

<a id="wp-identity-032"></a>
## WP-IDENTITY-032 — Gán override quyền user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-032), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-032), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-032).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-032.

<a id="wp-identity-033"></a>
## WP-IDENTITY-033 — Bỏ override quyền user

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-033), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-033), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-033).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-033.

<a id="wp-identity-034"></a>
## WP-IDENTITY-034 — Xem vai trò thành viên tổ chức

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-034), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-034), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-034).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-034.

<a id="wp-identity-035"></a>
## WP-IDENTITY-035 — Gán vai trò trong tổ chức

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-035), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-035), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-035).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-035.

<a id="wp-identity-036"></a>
## WP-IDENTITY-036 — Bỏ vai trò trong tổ chức

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-036), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-036), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-036).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-036.

<a id="wp-identity-037"></a>
## WP-IDENTITY-037 — Xem override thành viên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-037), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-037), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-037).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-037.

<a id="wp-identity-038"></a>
## WP-IDENTITY-038 — Gán override thành viên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-038), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-038), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-038).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-038.

<a id="wp-identity-039"></a>
## WP-IDENTITY-039 — Bỏ override thành viên

- **Module:** Identity.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-identity/01-nghiep-vu.md#IDENTITY-039), [kỹ thuật](../module-identity/02-ky-thuat.md#IDENTITY-039), [triển khai](../module-identity/03-trien-khai.md#IDENTITY-039).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào IDENTITY-039.

<a id="wp-inventory-012"></a>
## WP-INVENTORY-012 — SSE availability tương thích cũ

- **Module:** Inventory.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-inventory/01-nghiep-vu.md#INVENTORY-012), [kỹ thuật](../module-inventory/02-ky-thuat.md#INVENTORY-012), [triển khai](../module-inventory/03-trien-khai.md#INVENTORY-012).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Áp cùng visibility policy với snapshot/SignalR; chốt ngày bỏ legacy sau đo sử dụng; trong rollout giữ rollback flag có kiểm thử.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào INVENTORY-012.

<a id="wp-mapdefinition-001"></a>
## WP-MAPDEFINITION-001 — Đọc sơ đồ venue

- **Module:** MapDefinition.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-mapdefinition/01-nghiep-vu.md#MAPDEFINITION-001), [kỹ thuật](../module-mapdefinition/02-ky-thuat.md#MAPDEFINITION-001), [triển khai](../module-mapdefinition/03-trien-khai.md#MAPDEFINITION-001).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào MAPDEFINITION-001.

<a id="wp-notification-010"></a>
## WP-NOTIFICATION-010 — Đọc lựa chọn nhận thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-010), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-010), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-010).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-010.

<a id="wp-notification-011"></a>
## WP-NOTIFICATION-011 — Lưu lựa chọn nhận thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-011), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-011), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-011).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-011.

<a id="wp-notification-013"></a>
## WP-NOTIFICATION-013 — Xem trước thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-013), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-013), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-013).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-013.

<a id="wp-notification-014"></a>
## WP-NOTIFICATION-014 — Lên lịch thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-014), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-014), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-014).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-014.

<a id="wp-notification-015"></a>
## WP-NOTIFICATION-015 — Hủy lịch thông báo

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-015), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-015), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-015).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-015.

<a id="wp-notification-017"></a>
## WP-NOTIFICATION-017 — Đánh dấu đã đọc

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-017), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-017), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-017).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-017.

<a id="wp-notification-018"></a>
## WP-NOTIFICATION-018 — Thống kê thông báo cá nhân

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-018), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-018), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-018).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-018.

<a id="wp-notification-020"></a>
## WP-NOTIFICATION-020 — Đếm thông báo chưa đọc

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-020), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-020), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-020).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-020.

<a id="wp-notification-022"></a>
## WP-NOTIFICATION-022 — Vô hiệu hóa token thiết bị

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-022), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-022), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-022).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-022.

<a id="wp-notification-023"></a>
## WP-NOTIFICATION-023 — Liệt kê token thiết bị

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-023), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-023), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-023).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-023.

<a id="wp-notification-025"></a>
## WP-NOTIFICATION-025 — Gửi SMS thực

- **Module:** Notification.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-notification/01-nghiep-vu.md#NOTIFICATION-025), [kỹ thuật](../module-notification/02-ky-thuat.md#NOTIFICATION-025), [triển khai](../module-notification/03-trien-khai.md#NOTIFICATION-025).
- **Kết quả cần đạt:** Có lát cắt production vận hành được theo contract đã mô tả.
- **Công việc:**
  1. Chốt contract/schema và migration; triển khai điểm vào được đề xuất.
  2. Đánh trạng thái Simulation ở dev; production fail closed nếu kênh SMS được bật mà thiếu adapter; dùng interface hiện có, tránh báo Success khi chỉ log.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NOTIFICATION-025.

<a id="wp-van_hanh-005"></a>
## WP-VAN_HANH-005 — Seed dữ liệu và kiểm tra seed

- **Module:** Operations.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-van-hanh/01-nghiep-vu.md#VAN_HANH-005), [kỹ thuật](../module-van-hanh/02-ky-thuat.md#VAN_HANH-005), [triển khai](../module-van-hanh/03-trien-khai.md#VAN_HANH-005).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Document seed chỉ dev; kiểm tra inventory đầy đủ sau seed, không dùng production DB. Tạo chế độ seed đi qua API hoặc provisioning rõ ràng khi cần end-to-end.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào VAN_HANH-005.

<a id="wp-nen_tang-002"></a>
## WP-NEN_TANG-002 — Xem tồn đọng outbox

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P2 / L.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-002), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-002), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-002).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-002.

<a id="wp-nen_tang-003"></a>
## WP-NEN_TANG-003 — Kiểm tra tiến trình sống

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-003), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-003), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-003).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-003.

<a id="wp-nen_tang-004"></a>
## WP-NEN_TANG-004 — Kiểm tra sẵn sàng cơ sở dữ liệu

- **Module:** Platform.
- **Ưu tiên / độ phức tạp:** P2 / S.
- **Phạm vi:** [nghiệp vụ](../module-nen-tang/01-nghiep-vu.md#NEN_TANG-004), [kỹ thuật](../module-nen-tang/02-ky-thuat.md#NEN_TANG-004), [triển khai](../module-nen-tang/03-trien-khai.md#NEN_TANG-004).
- **Kết quả cần đạt:** Đóng thiếu sót đã ghi và có bằng chứng acceptance hiện tại.
- **Công việc:**
  1. Viết characterization/integration test cho đường xử lý hiện tại.
  2. Chạy acceptance cho endpoint này trên PostgreSQL và host thật; lưu kết quả gồm input, output, mã HTTP, quyền và nhánh lỗi trước khi chuyển trạng thái đầy đủ.
  3. Bổ sung kiểm thử auth/ownership, validation, lỗi, retry và concurrency phù hợp.
  4. Cập nhật OpenAPI/runbook; gắn bằng chứng CI/staging và đóng gate go-live.
- **Hoàn thành khi:** code review pass; migration/rollback được review nếu có; test phù hợp chạy trên PostgreSQL/dependency thật; không còn P0 trong phạm vi; liên kết log/bằng chứng staging vào NEN_TANG-004.
