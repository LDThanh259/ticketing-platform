# Authentication và authorization architecture

**Trạng thái:** Keycloak/JWT accepted; browser token handler pending Sprint 0  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu

- SPA đăng nhập qua Keycloak và gọi protected API bằng JWT access token mà không lưu long-lived credential trong browser storage.
- Hỗ trợ customer, organizer, staff và platform admin.
- Chặn truy cập chéo organization/event ở server.
- Có MFA, session revocation và audit cho vai trò nhạy cảm.
- SSR chỉ dùng cho identity flow khi cần; business UI vẫn là SPA.

## 2. Mô hình đã chọn: Keycloak + JWT

Keycloak là Identity Provider/OIDC authorization server. React SPA dùng Authorization Code Flow with PKCE; ASP.NET Core protected APIs bắt buộc validate JWT access token. Google login là tùy chọn qua Keycloak identity brokering.

### Browser token handler cần chốt trong Sprint 0

Phương án ưu tiên là **Backend for Frontend (BFF)**:

1. Browser điều hướng đến server login endpoint.
2. Server thực hiện OAuth 2.0/OIDC Authorization Code Flow với Keycloak.
3. Callback được server xác minh: state, nonce, PKCE và issuer/audience.
4. Server tạo session, lưu token server-side nếu cần gọi downstream APIs.
5. Browser chỉ nhận cookie session `HttpOnly`, `Secure`, `SameSite=Lax/Strict` phù hợp.
6. SPA gọi same-origin BFF; BFF gắn JWT access token khi gọi protected API.

Lợi ích: giảm rủi ro token bị đọc bởi XSS và tập trung refresh/revocation. Nếu spike chọn SPA trực tiếp dùng PKCE, access token chỉ giữ memory và phải chứng minh refresh/rotation/logout an toàn tương đương. Không lưu access/refresh token trong `localStorage` hoặc `sessionStorage`.

## 3. Session policy

- Cookie tên không tiết lộ framework/environment.
- `HttpOnly=true`, `Secure=true`, `Path=/`, `SameSite=Lax` mặc định.
- Idle timeout đề xuất: customer 30 phút; privileged portal 15 phút.
- Absolute lifetime đề xuất: customer 24 giờ; privileged portal 8 giờ.
- Rotate session ID sau login, MFA, role elevation và password reset.
- Server-side session record có `userId`, security stamp, issued/last-seen/expiry, auth strength, device metadata tối thiểu.
- Logout revoke session server-side và xóa cookie.
- User có trang xem/revoke các active sessions.
- Thay đổi password/MFA hoặc suspend user revoke toàn bộ sessions liên quan.

## 4. CSRF, CORS và XSS

- Mọi state-changing request dùng anti-forgery token hoặc signed double-submit pattern tương thích BFF.
- Không dùng `GET` cho state change.
- Kiểm tra `Origin`/`Referer` cho request nhạy cảm như payment/refund/role grant.
- CORS mặc định deny; chỉ allow origin chính xác khi thật sự có cross-origin client.
- CSP nghiêm ngặt, không dùng inline script tùy ý; sanitize rich text theo allowlist.
- Escape dữ liệu trước khi đưa vào DOM/tooltip; không dùng `innerHTML` với dữ liệu không tin cậy.

## 5. Authentication assurance

| Role/action | Yêu cầu |
|---|---|
| Customer browse | Anonymous |
| Create hold | **MVP: authenticated account only**; guest checkout đang tắt |
| Checkout/payment | **MVP: authenticated account only.** Guest checkout đang tắt; việc cho phép guest, default và phương thức xác minh cần owner chốt trước khi mở. |
| Organizer portal | Authenticated + active membership |
| Organizer owner | MFA bắt buộc |
| Check-in staff | MFA hoặc device-bound policy tùy vận hành |
| Platform admin | MFA bắt buộc, session ngắn, audit đầy đủ |
| Refund/role grant/export PII | Step-up authentication gần thời điểm thao tác |

## 6. Authorization model

Kết hợp RBAC với resource scope:

- Role cung cấp tập permission.
- Membership gắn role với `OrganizationId`.
- Event assignment thu hẹp scope cho staff.
- Resource handler kiểm tra ownership/tenant trên từng request.
- API không tin `organizationId`, `eventId` hoặc role do client tự khai báo.

### 6.1. Permissions MVP

- `event.read`, `event.create`, `event.edit`, `event.publish_request`
- `map.read`, `map.edit`, `map.publish`
- `inventory.read`, `inventory.manage`
- `order.read`, `order.export`
- `refund.request`, `refund.approve`
- `ticket.read`, `checkin.execute`, `checkin.undo`
- `membership.read`, `membership.manage`
- `organization.review`, `event.approve`, `system.audit.read`

### 6.2. Role mapping baseline

| Permission group | Customer | Event Manager | Organizer Owner | Check-in Staff | Platform Admin |
|---|:---:|:---:|:---:|:---:|:---:|
| Own orders/tickets | ✓ | — | — | — | Support view |
| Event/map edit | — | Scoped | ✓ | — | Review |
| Inventory/pricing | — | Scoped | ✓ | — | Support view |
| Orders/export | — | Scoped read | ✓ | — | Support view |
| Check-in | — | Optional read | Assign | Assigned events | Support |
| Membership manage | — | — | ✓ | — | Emergency support |
| Refund | Request own | Request | Request | — | Approve/execute |
| Platform review | — | — | — | — | ✓ |

## 7. Authorization evaluation

Mỗi request privileged phải kiểm tra theo thứ tự:

1. Session hợp lệ và chưa revoke.
2. User/account/organization active.
3. Authentication strength đủ cho action.
4. Permission có trong role hiện hành.
5. Tenant/resource scope khớp.
6. Resource state cho phép action.
7. Separation of duties nếu action tài chính nhạy cảm.

Frontend route guard chỉ cải thiện UX; không thay thế server authorization.

## 8. Identity lifecycle

- Email chuẩn hóa nhưng giữ original display; unique theo rule đã chọn.
- Invitation token single-use, expiry ngắn và bound với organization/email.
- Removed membership mất quyền ngay, không đợi token hết hạn.
- Suspended organization không tạo event/payment mới; quyền hỗ trợ đọc tùy policy.
- Không hard-delete user có order/audit; pseudonymize theo retention/privacy workflow.

## 9. Service-to-service authentication

- Workload identity/mTLS hoặc short-lived signed service token.
- Mỗi service có audience/scope tối thiểu.
- Không chia sẻ một API key toàn hệ thống.
- Queue message có trusted transport, producer identity và schema validation; domain event không tự chứng minh quyền người dùng.

## 10. Audit requirements

Audit các sự kiện:

- Login success/failure, MFA enrollment/reset, session revoke.
- Invitation, role grant/revoke, event assignment.
- Organization/event approve/suspend.
- Export PII, refund, check-in undo.
- Authorization denied cho action nhạy cảm.

Audit chứa actor, effective subject, tenant, action, resource, result, reason, timestamp, IP/device summary và correlation ID; không ghi password/token/OTP.

## 11. API behavior

- `401`: chưa xác thực/session không hợp lệ.
- `403`: đã xác thực nhưng thiếu quyền/scope.
- Có thể trả `404` thay `403` khi cần tránh lộ sự tồn tại resource ngoài tenant.
- Error response không tiết lộ role nội bộ hoặc policy chi tiết cho attacker.
- Rate limit riêng cho login, password reset, invitation acceptance và MFA.

## 12. Acceptance criteria

- XSS không thể đọc session cookie.
- Cross-site form không thể tạo order/refund/role change.
- Organizer A không đọc hoặc suy đoán resource của Organizer B.
- Revoke membership làm request tiếp theo mất quyền.
- Platform Admin không thực hiện action nhạy cảm nếu chưa MFA/step-up.
- Session fixation bị chặn bằng rotation.
- Logout/revoke có hiệu lực server-side.

## 13. Open decisions

- Guest checkout hiện tắt trong MVP. Nếu mở về sau, cần chốt phương thức xác minh và cách liên kết order với account.
- BFF cùng domain hay subdomain và cookie scope.
- MFA method: TOTP, WebAuthn/passkey hoặc provider-managed.
- Step-up window cho refund/export.
- Chính sách break-glass admin và dual approval.
