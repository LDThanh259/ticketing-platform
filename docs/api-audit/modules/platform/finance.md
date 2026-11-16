# Shared API — Financial policies and payouts

This report covers shared controllers in `production/backend/src/Ticketing.Api/Controllers`; they access Booking/Catalog contexts directly. The source owner for shared monetary policy data is Booking; payout state is stored on Booking orders.

## Chức năng

1. Draft/compare/validate/publish global fee policies (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:61-165`).
2. Event-level payout review, reconcile, schedule and confirm (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:23-149`).
3. Order-level organizer payout transitions (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:19-102`).

Fee policy controls how Booking computes the platform fee and refund fee; policy versions are drafted and validated before one policy becomes active. Payout routes record a financial operations workflow—calculated → reconciled → scheduled → confirmed—against paid/refunded Booking orders. They record expected totals, actor, reference and timestamps; no route here sends money to a bank or payment provider (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:101-165`; `production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:100-149`; `production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:44-102`).

## Endpoints

### Fee policies (`/api/admin/fee-policies`)

All actions require `RequirePermission` and `financial.fee-policies.manage.global` (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:61-69`).

| Method / path | Handler; request → response | Errors, data changes |
|---|---|---|
| GET `/api/admin/fee-policies` | `List`; version-descending `FeePolicyDto[]` (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:71-74`). | Read-only. |
| GET `/api/admin/fee-policies/{id}` | `Get`; policy DTO (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:76-80`). | 404 if absent. |
| GET `/api/admin/fee-policies/{firstId}/compare/{secondId}` | `Compare`; two IDs → both DTOs + changed field names (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:83-98`). | 404 if either absent; read-only. |
| POST `/api/admin/fee-policies` | `CreateDraft`; body carries `EffectiveFrom`, fee type, percentage or fixed minor-unit fee, min/max fee, VAT enable/rate, rounding mode, supported currencies, fee bearer, refund-fee rules and change note; returns 201 `FeePolicyDto` including version/status and creator/timestamp (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:15-28,101-117`). | Invalid ranges/rules return 400. INSERTs a Draft policy and writes audit record. |
| PUT `/api/admin/fee-policies/{id}` | `EditDraft`; same fee calculation fields on a draft ID; returns updated DTO (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:15-28,119-129`). | 404 if absent; 409 if policy is no longer Draft; invalid rate/range/refund rules return 400. UPDATE is limited to draft and audit is written. |
| POST `/api/admin/fee-policies/{id}/validate` | `Validate`; ID → `{valid,errors}` (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:132-142`). | 404; audit validation result; no policy mutation indicated. |
| POST `/api/admin/fee-policies/{id}/publish` | `Publish`; ID → published DTO (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:145`). | 404, 409 if not draft or active policy ordering conflict, 422 invalid policy; transaction around replacement of active policy and publish. |

### Event payout (`/api/admin/financial/events`)

All actions require global payout permission; transitions additionally require `PrivilegedMfa` (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:23-28,85-99`).

| Method / path | Handler; request → response | Errors, data changes |
|---|---|---|
| GET `/api/admin/financial/events` | `List`; optional `q` searches title or event GUID; `page/pageSize` return `{items,total,page,pageSize}` where each item has event ID/title/currency/start time (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:30-45`). | 400 for page outside 1..100000, pageSize outside 1..100 or query longer than 100. SELECT from Catalog events. |
| GET `/api/admin/financial/events/{eventId}/payout` | `Get`; event ID and paging; returns payout summary plus grouped order/payment/payout totals by status/currency for that event (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:47-67`). | 400 invalid page; 404 if event absent; aggregation reads Catalog event and Booking order/payment snapshots. It does not schedule a transfer. |
| POST `/api/admin/financial/events/{eventId}/payout/reconcile` | `Reconcile` → shared `TransitionAsync`; request `{ExpectedVersion,ExpectedOrderCount,ExpectedAmountMinor,ReferenceId?}`; returns `{eventId,orderCount,amountMinor,currency,status,referenceId}` (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:19-20,85-89,100-149`). | Body is a concurrency preview; transition re-reads/locks target orders and requires count, amount and version to match. Invalid preview 400; stale/blocked/no-positive-amount 409. |
| POST `/api/admin/financial/events/{eventId}/payout/schedule` | `Schedule` → transition with same request/response (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:19-20,90-94,100-149`). | `PrivilegedMfa`; 400 preview/reference missing; 404 event missing; 409 stale preview, blocked payout or no positive amount. |
| POST `/api/admin/financial/events/{eventId}/payout/confirm` | `Confirm` → transition with same request/response (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:19-20,95-99,100-149`). | Same guarded transition; confirmation requires a non-empty reference of at most 200 characters. |

`TransitionAsync` starts a relational transaction, rechecks preview/version and payout blockers, then updates the target orders' payout status and transition-specific timestamp/actor/reference columns. It saves changes and writes audit on the same transaction connection before commit; non-relational mode uses a separate audit call (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:100-149`).

### Order payout (`/api/admin/financial/orders`)

Permission global payout manage; transition methods are action methods (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:19-25`).

| Method / path | Handler; request → response | Errors, data changes |
|---|---|---|
| GET `/api/admin/financial/orders/{orderId}/payout` | `Get`; payout view (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:28-33`). | 404 if order absent. |
| POST `/api/admin/financial/orders/{orderId}/payout/reconcile` | `Reconcile` → `Transition(Reconciled)` (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:35-38,71-102`). | 404; 409 not settled/invalid state/no amount; updates order payout status/ref and audit. |
| POST `/api/admin/financial/orders/{orderId}/payout/schedule` | `Schedule` → transition (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:39-42,71-102`). | Same validation; transaction then audit. |
| POST `/api/admin/financial/orders/{orderId}/payout/confirm` | `Confirm`; body `{referenceId}` is the external/manual transfer reference; response is payout view with current state, actor/time and reference (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:43-68`). | 400 if reference blank or >200 characters; 404 missing order; 409 if order is not paid/refunded or state is not `PayoutScheduled`. Transactional UPDATE stores `PayoutConfirmed`, timestamp, actor and trimmed reference, then audit. |

## Cấu trúc DB được API tài chính sử dụng

Module dùng chung này không sở hữu schema tài chính riêng. Policy phí thuộc Booking; tổng tiền và trạng thái payout nằm trên `Booking.orders`. Định nghĩa cột và migration đầy đủ ở [schema Booking](../booking.md). API đọc Catalog events/shows và Booking orders, sau đó nhóm/đổi trạng thái theo event/order (`FeePoliciesController.cs:15-58,71-165`; `EventPayoutsController.cs:47-67,100-133`).

### Sơ đồ dữ liệu mà API tài chính dùng

```mermaid
flowchart LR
    CATALOG["Catalog: events, shows"] --> PREVIEW["Finance API: preview / tổng hợp payout"]
    ORDERS["Booking: orders<br/>fee/payout snapshot và trạng thái"] --> PREVIEW
    POLICY["Booking: fee_policies<br/>quy tắc phí theo version"] --> POLICY_API["Finance API: draft / validate / publish"]
    POLICY_API --> POLICY
    PREVIEW -->|reconcile / schedule / confirm| ORDERS
    BOOKING_SCHEMA["Schema gốc + lịch sử migration"] -.-> BOOKING_REPORT["Báo cáo Booking"]
    BOOKING_REPORT -.-> ORDERS
    BOOKING_REPORT -.-> POLICY
```

Sơ đồ cho thấy API không tạo bảng finance: nó đọc/ghi trực tiếp hai bảng do Booking sở hữu. Các tên cột payout và constraint, gồm `PayoutStatus`, `PayoutReconciledAt/By`, `PayoutScheduledAt/By`, `PayoutConfirmedAt/By`, `PayoutReference`, được liệt kê tại báo cáo Booking.

| Luồng API | Bảng/cột đọc hoặc thay đổi | Ý nghĩa/nguồn |
|---|---|---|
| Fee policy list/get/compare | SELECT fee_policies: version, status, effective dates, fee rules, currency/refund rules | Read-only; compare returns before/after diff of two policy DTOs (FeePoliciesController.cs:29-68). |
| Create/edit draft | INSERT/UPDATE fee_policies: fee calculation settings, change note, Version, Status, CreatedBy/CreatedAt | Request properties mapped into entity; new version = max Version + 1; only Draft can be edited (FeePoliciesController.cs:71-115). |
| Validate/publish policy | Validate is SELECT plus audit; publish UPDATE current policy Status→Retired/EffectiveTo and selected Draft→Active/PublishedBy/PublishedAt | Publish validates time/rules first and opens relational transaction; only one active policy is allowed (FeePoliciesController.cs:116-165; BookingDbContext.cs:140-159). |
| Event payout preview/reconcile/schedule/confirm | SELECT catalog.events + shows and Booking.orders; payout transition updates orders.PayoutStatus and transition-specific PayoutReconciledAt/By, PayoutScheduledAt/By, PayoutConfirmedAt/By, PayoutReference | Preview version/count/amount in request must still match locked order set; transition only from expected status; confirmation reference is trimmed and <=200 chars (EventPayoutsController.cs:100-133). |
| Order payout reconcile/schedule | UPDATE orders.PayoutStatus, PayoutReconciledAt/By or PayoutScheduledAt/By | Locks one order; requires Paid/Refunded and known payable amount; schedule requires positive amount; commits DB before separate audit write (OrganizerPayoutsController.cs:71-102). |
| Order payout confirm | UPDATE orders.PayoutStatus, PayoutConfirmedAt/By, PayoutReference | Requires prior scheduled state and valid reference; transaction then audit after commit (OrganizerPayoutsController.cs:39-68). |

Data source is admin request plus server actor/time and current persisted policy/order state. No external bank transfer call is visible; rows represent administrative reconciliation/payment state. Event-scoped transitions update matching order rows in a transaction and write audit in that transaction when relational storage is active (EventPayoutsController.cs:100-133).

## Transactions and external effects

Fee draft create/edit SaveChanges then call audit (separate call; DB/audit atomicity not shown). Publish uses a relational transaction (`production/backend/src/Ticketing.Api/Controllers/FeePoliciesController.cs:145-165`). Event payout transition uses a relational transaction and audit; early errors return before commit (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:100-133`). Order payout starts transaction, saves and commits then writes audit (`production/backend/src/Ticketing.Api/Controllers/OrganizerPayoutsController.cs:44-68,71-102`). No external banking/payment-provider API call is visible here; these endpoints record/reconcile administrative state, so actual transfer execution is not verified.

## Chưa rõ

The event payout grouping response is an anonymous projection (`production/backend/src/Ticketing.Api/Controllers/EventPayoutsController.cs:47-67`). Fee policy field SQL types and all payout constraint definitions are in EF model/migrations. This audit does not confirm a payout was sent to a bank.


