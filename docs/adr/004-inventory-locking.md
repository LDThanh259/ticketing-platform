# ADR-004: Inventory locking bằng transaction và conditional update

**Trạng thái:** Proposed

## Context

Nhiều buyer có thể tranh cùng seat hoặc GA capacity. Read-check-write thông thường gây overbooking.

## Decision

Reserved seat dùng conditional update/row lock trong transaction all-or-nothing. GA dùng locked capacity bucket/counter có database constraint. Database time quyết định expiry. Idempotency bắt buộc.

## Consequences

- Invariant kiểm chứng được bằng affected-row count/constraint.
- Phải lock theo thứ tự ổn định, transaction ngắn, retry deadlock bounded.
- Availability UI chỉ advisory.

## Alternatives

- Distributed lock Redis trước DB: chưa chọn do dual-write/compensation complexity.
- Optimistic retry không lock: có thể dùng version conditional update nhưng vẫn phải transaction toàn selection.

## Validation

Concurrency test cùng seat, GA oversubscription, expiry-vs-payment race và hot-show benchmark.

