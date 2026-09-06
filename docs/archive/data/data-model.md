# Data architecture và logical data model

**Trạng thái:** Draft baseline  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu

- Bảo đảm invariant booking/payment bằng constraint và transaction.
- Tách dữ liệu thiết kế map khỏi dữ liệu inventory giao dịch.
- Hỗ trợ multi-tenant, audit, privacy và migration.
- Cho phép mở rộng từ modular monolith mà không buộc microservices sớm.

## 2. Storage roles

| Storage | Vai trò |
|---|---|
| PostgreSQL | Source of truth cho identity mapping, event, inventory, hold, order, payment, ticket, check-in |
| Object storage | Banner, venue map image, export file, artifact lớn |
| Redis tùy chọn | Cache, rate limit, ephemeral realtime fan-out; không là source duy nhất của booking |
| Message broker tùy chọn | Outbox delivery, async processing |
| Analytics store | Read-only reporting/BI; không quyết định transaction |

## 3. Tenant model

- `organization_id` xuất hiện trên mọi aggregate organizer-owned và index liên quan.
- Event, show, order có organization linkage bất biến.
- Authorization filter ở application layer và có thể tăng cường bằng DB row-level security sau ADR.
- Platform tables dùng scope riêng; không dùng nullable tenant tùy tiện để né rule.

## 4. Logical schema

### Identity/access

- `users(id, external_subject, email_normalized, display_name, status, security_stamp, created_at)`
- `organizations(id, legal_name, display_name, status, version, created_at, updated_at)`
- `memberships(id, organization_id, user_id, status, version)`
- `membership_roles(membership_id, role_code)`
- `event_staff_assignments(membership_id, event_id, permission_profile)`
- `sessions(id_hash, user_id, auth_strength, expires_at, revoked_at, last_seen_at)`

Constraints: unique external subject; unique active membership per organization/user.

### Event catalog

- `venues(id, organization_id, name, address_json, timezone)`
- `events(id, organization_id, venue_id, slug, status, timezone, current_revision, version)`
- `event_revisions(event_id, revision, content_json, checksum, created_by, created_at)`
- `shows(id, event_id, status, doors_open_at, starts_at, ends_at, map_version_id, version)`
- `assets(id, organization_id, object_key, media_type, size_bytes, checksum, scan_status)`

Unique `(organization_id, slug)`; check time ordering.

### Map definition

- `map_definitions(id, organization_id, venue_id, name)`
- `map_versions(id, map_definition_id, revision, schema_version, status, background_asset_id, canvas_json, checksum, created_by, published_at)`
- `map_zones(map_version_id, zone_id, name, geometry_json, display_json)`
- `map_rows(map_version_id, row_id, zone_id, label, geometry_json)`
- `map_seats(map_version_id, seat_id, row_id, label, x, y, attributes_json)`

Unique stable IDs trong map version; published version immutable. JSON chỉ giữ geometry/extension data, không giữ booking counters.

### Pricing/inventory

- `ticket_types(id, show_id, code, name, admission_mode, currency, unit_price_minor, per_order_limit, sales_start_at, sales_end_at, price_revision, version)`
- `inventory_units(id, show_id, ticket_type_id, seat_id, status, active_hold_id, hold_expires_at, order_id, version)`
- `inventory_buckets(id, show_id, ticket_type_id, sellable_capacity, held_quantity, sold_quantity, blocked_quantity, version)`
- `inventory_adjustments(id, inventory_scope, delta, reason, actor_id, created_at)`

Unique `(show_id, seat_id)` cho reserved. Check non-negative và tổng bucket không vượt capacity.

### Booking/order

- `holds(id, show_id, owner_user_id, owner_session_id, status, expires_at, version, created_at)`
- `hold_items(id, hold_id, ticket_type_id, inventory_unit_id, quantity)`
- `orders(id, order_code, organization_id, event_id, show_id, hold_id, customer_id, status, currency, subtotal_minor, fee_minor, discount_minor, total_minor, buyer_snapshot_encrypted, expires_at, paid_at, version)`
- `order_items(id, order_id, ticket_type_id, inventory_unit_id, quantity, unit_price_minor, fee_minor, discount_minor, total_minor, product_snapshot_json)`
- `idempotency_records(scope, actor_id, key_hash, request_hash, status, resource_id, response_ref, expires_at)`

Unique `orders.hold_id`, `orders.order_code`, `(scope, actor_id, key_hash)`.

### Payment

- `payment_attempts(id, order_id, provider, provider_reference, status, amount_minor, currency, idempotency_key_hash, version, created_at)`
- `payment_events(id, provider, provider_event_id, payment_attempt_id, signature_valid, payload_encrypted, received_at, processed_at, status)`
- `refunds(id, order_id, payment_attempt_id, provider_reference, amount_minor, status, reason_code, requested_by, approved_by, created_at)`
- `payment_exceptions(id, order_id, type, status, context_json, created_at, resolved_at)`

Unique `(provider, provider_event_id)` và provider reference theo provider account.

### Ticket/admission

- `tickets(id, ticket_code, order_item_id, sequence, event_id, show_id, inventory_unit_id, status, holder_snapshot_encrypted, token_version, issued_at, version)`
- `check_ins(id, ticket_id, event_id, show_id, gate_id, device_id, staff_user_id, result, reason_code, occurred_at, correlation_id)`
- `gates(id, event_id, name, status)`
- `scanner_devices(id, organization_id, device_key_id, status, last_seen_at)`

Unique `(order_item_id, sequence)`. Partial unique/index hoặc ticket state conditional update bảo đảm một successful check-in.

### Reliability/audit

- `outbox_messages(id, aggregate_type, aggregate_id, event_type, payload_json, occurred_at, published_at, attempts, next_attempt_at, last_error)`
- `inbox_messages(consumer, message_id, processed_at, result_hash)`
- `audit_logs(id, actor_id, tenant_id, action, resource_type, resource_id, result, reason, context_json, correlation_id, occurred_at)`

## 5. Index strategy

- Tất cả FK có index phù hợp.
- `events(status, sales_start_at)`, `shows(event_id, starts_at)` cho catalog.
- `inventory_units(show_id, status)` và `(active_hold_id)`.
- `holds(status, expires_at)` partial/index để expiry worker scan.
- `orders(customer_id, created_at desc)`, `(organization_id, created_at desc)`, `(status, expires_at)`.
- `payment_events(provider, provider_event_id)` unique.
- `tickets(event_id, status)`, `tickets(ticket_code)` unique.
- `outbox_messages(published_at, next_attempt_at)` cho backlog.
- Index tìm email/phone chỉ trên normalized/tokenized value phù hợp privacy; không log raw search.

Index phải dựa trên query plan/measurement; tránh index mọi field JSON.

## 6. Money và thời gian

- `BIGINT` cho minor amount; currency `CHAR(3)`.
- VND vẫn biểu diễn minor unit thống nhất theo currency metadata.
- Timestamp dùng timezone-aware UTC.
- Database time quyết định expiry và ordering giao dịch.
- Event timezone lưu IANA ID; chuyển đổi DST ở domain/UI.

## 7. Versioning và concurrency

- Aggregate mutable có integer `version` tăng mỗi update.
- API đưa version qua ETag/If-Match khi operator edit.
- Map/event revisions immutable sau publish.
- Schema migration dùng công cụ versioned, forward-compatible khi rolling deploy.
- Expand → migrate/backfill → switch reads/writes → contract; không rename/drop trực tiếp trong cùng deploy.

## 8. PII và dữ liệu nhạy cảm

| Loại | Ví dụ | Bảo vệ |
|---|---|---|
| Public | Event name, venue public address | Cache/CDN được phép |
| Internal | Sales metrics, organizer config | Tenant authorization |
| PII | Email, phone, buyer/holder | Encrypt at rest, mask, retention, audited export |
| Secret | Session/token, signing key, provider secret | Secret manager/HSM/KMS; không lưu/log plaintext |
| Financial | Payment refs, refund/audit | Restricted access, immutable audit |

Không lưu card PAN/CVV. Giảm PCI scope bằng hosted payment/redirect/tokenization.

## 9. Retention và deletion

- Order/payment/ticket/audit retention theo pháp lý và kế toán được xác nhận riêng.
- Session/idempotency/raw webhook có TTL theo operational need.
- Export file có signed URL ngắn hạn và auto-delete.
- Privacy deletion pseudonymize PII nhưng giữ financial referential integrity.
- Backup retention và legal hold phải ghi đè deletion workflow khi hợp lệ.

## 10. Backup, restore và integrity

- Point-in-time recovery cho relational DB.
- Object storage versioning/lifecycle cho asset quan trọng.
- Restore drill định kỳ, không chỉ kiểm tra backup job thành công.
- Sau restore chạy reconciliation order/payment/inventory/ticket.
- Checksum cho map version, asset và event payload nhạy cảm.

## 11. Read models và analytics

- Organizer dashboard đọc projection/materialized view, không chạy aggregate query nặng trên booking hot path.
- Projection có `lastProcessedEventId/version` và rebuild strategy.
- Analytics lag được hiển thị; không dùng số liệu lag để quyết định inventory.
- PII minimization trong warehouse; tokenization/pseudonymization mặc định.

## 12. ERD rút gọn

```mermaid
erDiagram
  ORGANIZATION ||--o{ EVENT : owns
  EVENT ||--o{ SHOW : schedules
  SHOW }o--|| MAP_VERSION : uses
  SHOW ||--o{ TICKET_TYPE : offers
  SHOW ||--o{ INVENTORY_UNIT : contains
  HOLD ||--o{ HOLD_ITEM : contains
  HOLD ||--o| ORDER : converts_to
  ORDER ||--o{ ORDER_ITEM : contains
  ORDER ||--o{ PAYMENT_ATTEMPT : pays_with
  ORDER_ITEM ||--o{ TICKET : issues
  TICKET ||--o| CHECK_IN : admits
  INVENTORY_UNIT }o--o| HOLD : held_by
  INVENTORY_UNIT }o--o| ORDER : sold_by
```

## 13. Data quality invariants

- Không có inventory `Sold` thiếu Paid order trừ exception đang xử lý.
- Không có active hold đã quá expiry grace period.
- Tổng ticket quantity bằng paid admission quantity.
- Currency/amount payment khớp order.
- Successful check-in chỉ thuộc active ticket đúng event/show.
- Published show tham chiếu published immutable map version.

Các invariant được monitor bằng reconciliation query và alert.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
