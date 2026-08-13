# Threat model nền tảng bán vé

**Phương pháp:** STRIDE + abuse cases  
**Trạng thái:** Draft; phải review trước pilot  
**Cập nhật:** 2026-08-13

## 1. Tài sản cần bảo vệ

- Inventory và quyền giữ/mua seat.
- Order, payment, refund và settlement records.
- Ticket credential và check-in state.
- Customer/organizer PII.
- Organizer content, pricing và map configuration.
- Privileged sessions, signing keys và provider secrets.
- Audit trail và khả năng vận hành.

## 2. Trust boundaries

- Browser SPA ↔ BFF/API.
- BFF ↔ Identity Provider.
- API ↔ database/cache/broker/object storage.
- Payment provider ↔ webhook ingress.
- Scanner device ↔ admission API.
- Organizer tenant ↔ platform/admin.
- CDN/edge ↔ origin.

Mọi dữ liệu vượt boundary là không tin cậy cho đến khi authenticate, authorize và validate.

## 3. Threat actors

- Bot/scalper tranh inventory.
- Customer gian lận payment/ticket.
- Organizer hoặc staff lạm quyền.
- Attacker chiếm account/session.
- Malicious scanner/device trong mạng venue.
- Compromised dependency/CI credential.
- Insider có quyền production/support.

## 4. Threat register

| ID | Threat | Tác động | Kiểm soát chính |
|---|---|---|---|
| T01 | IDOR truy cập order/ticket tenant khác | PII/data breach | Resource authorization, scoped query, negative tests |
| T02 | CSRF tạo order/refund/role change | Financial/account abuse | SameSite cookie, CSRF token, Origin check |
| T03 | XSS đánh cắp phiên/thao tác | Account takeover | CSP, sanitize, HttpOnly cookie, no unsafe HTML |
| T04 | Bot giữ hàng loạt seat | Denial/scalping | Rate limit theo account/IP/device, queue/risk challenge, hold quota |
| T05 | Race condition overbooking | Financial/reputation | DB transaction, constraints, idempotency, concurrency tests |
| T06 | Webhook giả hoặc replay | Vé không thanh toán | Signature/timestamp, raw body, provider event dedup, amount check |
| T07 | Redirect giả success | Vé miễn phí | Server status only; redirect không mark paid |
| T08 | QR forge/copy/replay | Unauthorized admission | Signed opaque token, online state check, atomic check-in |
| T09 | Scanner compromised | Bulk fraudulent check-in | Device registration, scoped credential, revoke, staff auth, audit |
| T10 | Cross-tenant cache key | Data leak | Tenant/user in cache key, private cache controls, tests |
| T11 | Malicious upload/SVG | XSS/malware | Allowlist, size/signature validation, rasterize/sanitize, object isolation |
| T12 | Privilege escalation | Platform compromise | RBAC+scope, MFA, step-up, separation, audit |
| T13 | Secret leaked in bundle/log | Provider/system compromise | Secret manager, scanning, structured redaction |
| T14 | Queue message tamper/duplicate | State corruption | Trusted transport, schema, inbox, domain revalidation |
| T15 | Supply-chain compromise | Code execution/data theft | Lockfile, SBOM, signed provenance, review, minimal CI rights |
| T16 | PII export abuse | Privacy breach | Permission, step-up, masking, watermark/expiry, audit |
| T17 | Realtime subscription unauthorized | Inventory/tenant leakage | Authenticated scoped subscription, no PII payload |
| T18 | DoS hot event | Outage | Edge rate limit, load shedding, capacity, waiting-room trigger |

## 5. Authentication threats

- State/nonce/PKCE validation cho OIDC.
- Session fixation: rotate ID sau auth/elevation.
- Credential stuffing: provider protections, rate limit, MFA.
- Reset/invite token: random, hashed, single-use, short expiry, bound email/context.
- Session theft: secure cookie, short privileged lifetime, revoke, anomaly signal.
- Open redirect: allowlist relative return URL.

## 6. Booking abuse controls

- Per-account/session/IP active-hold quota.
- Per-order và per-event purchase limit.
- Rate limit không chỉ IP để tránh NAT/botnet bias.
- CAPTCHA/risk challenge chỉ khi risk signal hoặc surge policy kích hoạt.
- Không tiết lộ chi tiết seat owner/hold identity.
- Idempotency key bound actor + fingerprint.
- Suspicious velocity tạo risk event, không tự động block thanh toán hợp lệ thiếu review.

## 7. Payment controls

- Provider secret/signing key trong secret manager.
- Verify provider account, event ID, signature, timestamp, amount/currency/order reference.
- Deduplicate trước domain processing.
- Refund có permission, step-up, reason, optional dual approval theo threshold.
- Không log raw card/payment sensitive data.
- Reconciliation độc lập với webhook để phát hiện mất sự kiện.

## 8. Ticket/check-in controls

- QR payload opaque/signed, có token version/key ID; không chứa PII rõ.
- Scanner gửi token qua TLS, credential scoped event/device.
- Server atomic update Active → CheckedIn.
- Hiển thị reason đủ vận hành nhưng không tiết lộ crypto internals.
- Undo check-in cần supervisor permission/reason/audit.
- Offline mode chưa vào MVP; trước khi thêm cần asymmetric verification, encrypted device store, signed sync và replay protection.

## 9. Upload/content controls

- File extension không đủ; kiểm tra magic bytes, MIME, dimensions, decompression limits.
- Đổi tên object random, không dùng user path.
- SVG bị cấm trong MVP hoặc sanitize/rasterize bằng isolated service.
- Rich text sanitize server-side, URL protocol allowlist.
- Asset phục vụ từ domain/headers hạn chế script execution.

## 10. Infrastructure/operations

- Least privilege IAM, production access time-bound và audited.
- Separate accounts/projects/environments.
- Database không public; encryption/PITR.
- Admin endpoints sau stronger access policy.
- WAF/rate limit không thay thế application authorization.
- Break-glass credential sealed, monitored, tested và rotated sau dùng.

## 11. Privacy threats

- Overcollection: field phải có purpose/retention.
- Logs/traces/analytics leakage: centralized redaction và test.
- Cross-tenant exports: async export bound tenant/filter, signed URL short TTL.
- Re-identification analytics: pseudonymization và access controls.
- Backup deletion limitations: documented retention/legal basis.

## 12. Security verification

- Automated authorization matrix/tenant crossover tests.
- Webhook signature/replay fixtures.
- Concurrency and idempotency abuse tests.
- SAST/SCA/secret/DAST.
- Pen test auth, booking, payment, admin và check-in trước pilot.
- Tabletop: compromised organizer, stolen scanner, payment mismatch, bot surge, signing key leak.

## 13. Key compromise response

- Mỗi signing secret/key có ID và rotation support.
- Revoke provider/API/device/session credentials độc lập.
- Ticket token version cho phép deny compromised key và reissue khi cần.
- Runbook xác định blast radius, evidence preservation, customer/partner notification.

## 14. Residual risks cần phê duyệt

- SPA vẫn có rủi ro XSS thực hiện authenticated actions dù cookie HttpOnly.
- Online QR tĩnh có thể relay trong thời gian ngắn; atomic first-use giảm nhưng không loại bỏ relay.
- Rate limiting có false positive trong NAT/venue network.
- Payment late success cần business/refund policy rõ.
- Admin/support access vẫn là insider risk, cần monitoring và separation.

