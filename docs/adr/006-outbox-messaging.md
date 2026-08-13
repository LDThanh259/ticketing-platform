# ADR-006: Transactional outbox và idempotent inbox

**Trạng thái:** Proposed

## Context

Booking cần phát event cho realtime, ticketing, notification và analytics mà không dual-write DB + broker.

## Decision

Ghi outbox cùng transaction state change. Publisher giao at-least-once. Consumer deduplicate bằng inbox/unique constraint. Broker cụ thể chưa chốt.

## Consequences

- Không mất event khi app crash sau commit.
- Có duplicate, nên mọi consumer phải idempotent.
- Cần backlog metrics, retry, DLQ, retention và replay tooling.

## Alternatives

- Publish trực tiếp sau commit: rejected vì failure window.
- Distributed transaction DB/broker: rejected do operational complexity.

## Validation

Kill-process tests, duplicate/reorder delivery, backlog drain và schema evolution.

