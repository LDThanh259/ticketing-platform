# ADR-003: Relational database là booking source of truth

**Trạng thái:** Accepted

## Context

Inventory, hold, order, payment và ticket cần transaction, constraint, audit và recovery. PoC JSON và Redis-only TTL không bảo đảm các invariant production.

## Decision

PostgreSQL là nguồn chính thức. Redis chỉ cache/rate-limit/realtime fan-out cho đến khi benchmark chứng minh cần reservation tier khác.

## Consequences

- Dễ dùng conditional update, FK, unique constraint, PITR và reconciliation.
- Hot-row/connection contention phải đo và tối ưu.
- Scale app không được vượt DB capacity.

## Alternatives

- Redis là nguồn booking chính: rejected cho MVP vì recovery/dual-state complexity.
- Event store thuần: rejected vì chi phí vận hành/skill chưa có bằng chứng cần thiết.

## Review triggers

Create-hold target không đạt sau indexing, query/transaction optimization và partitioning đã được benchmark.
