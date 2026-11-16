# Shared API — Order operations and organizer reports

## Chức năng

1. Admin/organizer order list and manual payment/ticket issue/payment reconciliation (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:26-187`).
2. Organizer inventory, recent order, check-in and time-series analytics (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:25-170`).
3. Organizer overview, attendees and revenue report (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:42-380`).

Organizer reports use UTC windows and return monetary values in the event currency's minor unit (for example, đồng values as integer minor units); `ToExclusive` is the exclusive end of a date window. A paid order, issued/revoked ticket and accepted check-in are counted from their owning modules, not inferred from capacity. Attendee pages contain one row per ticket (a buyer with multiple tickets appears multiple times); email is masked unless a separate email-read permission is present. Revenue reports separate gross, confirmed refunds, platform/provider fees and organizer payable (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:11-16,41-57,59-74,158-184,210-253`).

## Endpoints

### Order operations

`OrderOperationsController` has two class route prefixes, `/api/admin/orders` and `/api/catalog/events/mine/{eventId}/orders`; action attributes inherit both unless overridden (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:26-31`).

| Method / path | Handler; request → response | Access, errors, mutation |
|---|---|---|
| GET `/api/admin/orders` | `List`; optional `eventId`, text/ID search `q`, status, page (default 1) and pageSize (25); returns `{total,page,pageSize,items}`. Each item has order ID, event name/show start time, effective status, amount/currency, expiry/created/paid times, ticket quantity/issued count, latest provider/status and attempt flag (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:33-45,69-107`). | Requires global payment-review permission, or event-report permission when event-scoped. 400 on invalid page/size/status/query length. Reads Booking order rows, latest Payment attempt and Ticketing issued counts. |
| GET `/api/catalog/events/mine/{eventId}/orders` | Same list projection, restricted to the event named in path (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:26-45,194-209`). | Requires organization header, `catalog.events.reports.read` and actor ownership of event. A foreign event is treated as no matching scope. |
| GET `/api/catalog/events/mine/orders` | `ListOrganizerOrders`; optional search/status/page/pageSize; returns same order page across events owned by current organizer in current organization (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:47-68,69-107`). | Authenticated + org-scoped report permission; query first resolves owned show IDs, so cannot fall back to global orders. |
| POST `/api/admin/orders/{orderId}/manual-payment` | `Confirm`; body `{method,reference,amountMinor,currency,reason}`; returns settlement outcome (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:21,110-125`). | `PrivilegedMfa` and global or organization manual-confirm permission. 404 if order outside resolved scope; 400 invalid receipt; 409 receipt/attempt uniqueness conflict or inventory/order changed. Calls `PaymentSettlementService`, which records manual payment and updates order; writes audit. |
| POST `/api/catalog/events/mine/{eventId}/orders/{orderId}/manual-payment` | Same handler, event scope (class route prefix + `production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:110`). | Org/report scope. |
| POST `/api/admin/orders/{orderId}/issue-tickets` | `Issue`; body `{reason}` (required, max 500 characters); success returns the result object from `ITicketIssuer.IssueForPaidOrderAsync` (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:22,137-155`). | `PrivilegedMfa` and global/org ticket-issue permission. 400 blank/long reason, 404 outside scope, 409 order not issuable. Writes request audit before invoking `ITicketIssuer`; issuer locks/rechecks that order is Paid and queues/creates tickets. Exact success result fields belong to issuer implementation and are listed under “Chưa rõ”. |
| POST `/api/catalog/events/mine/{eventId}/orders/{orderId}/issue-tickets` | Same handler, event scope (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:137`). | Org/report scope. |
| POST `/api/admin/orders/{orderId}/reconcile-payment` | `Reconcile`; no body; queries the latest payment attempt's provider reference and returns `{providerStatus,outcome}` after verified settlement when successful (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:156-187`). | `PrivilegedMfa` and global/org payment-review permission. 404 outside scope; 409 if attempt/provider unavailable or reference mismatches; 502 if provider query fails/times out at 15 seconds. Audits provider result; successful result passes through payment settlement. |
| POST `/api/catalog/events/mine/{eventId}/orders/{orderId}/reconcile-payment` | Same handler, event scope (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:156`). | Org/report scope. |

The method/path total counts both inherited paths for the two GET and three POST actions, plus explicit mine list: 9.

### Organizer analytics

Base `/api/catalog/events/mine/{eventId}`, controller `production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:25`.

| Method / path | Handler; request → response | Access and data |
|---|---|---|
| GET `/api/catalog/events/mine/{eventId}/inventory` | `Inventory`; returns header and one row per show/ticket type: configured capacity, whether Inventory is provisioned, live sellable capacity/sold/held/available/blocked, price/currency, sale interval and ticket-type status (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:40-76`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsDtos.cs:5-27`). | Organization event ownership and report permission; combines Catalog configuration with live Inventory values. Unprovisioned runtime values are null, not zero. Read-only. |
| GET `/api/catalog/events/mine/{eventId}/reports/timeseries` | `Timeseries`; query `range` accepts `7d`, `30d` (default) or `all`; returns UTC window, event currency, daily buckets and per-day paid orders/tickets sold/gross minor-unit revenue (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:78-104`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsDtos.cs:29-39`). | Same scope; invalid range returns 400. Aggregate read from Booking paid orders. |
| GET `/api/catalog/events/mine/{eventId}/orders/recent` | `RecentOrders`; `limit` default 5 (clamped 1..10), `includeBuyerEmail` defaults false; returns status/amount/currency/ticket quantity/timestamps/payment provider and masked email (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:106-148`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsDtos.cs:41-57`). | Same scope. Full email requires `catalog.events.attendees.email.read`; that access is audited. Otherwise email is masked; response intentionally omits technical OrderId. |
| GET `/api/catalog/events/mine/{eventId}/checkin/summary` | `CheckInSummary`; returns captured time, configured/active gates, assigned staff, failed/duplicate scans in last 7 days, retention days, and breakdown by gate/hour/staff/outcome (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsController.cs:150-170`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventAnalyticsDtos.cs:59-83`). | Same scope; reads Admission summary and active staff directory. Read-only; staff labels are names when available or anonymous labels. |

### Organizer event reports

Base `/api/catalog/events/mine/{eventId}`; overview and attendees also expose collection-wide routes (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:42`).

| Method / path | Handler; request → response | Access and data |
|---|---|---|
| GET `/api/catalog/events/mine/overview` | Portfolio `Overview`; returns event/published counts, issued/revoked/check-in counts, paid orders, per-currency gross/refunded/net, and per-event totals (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:58-136`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:76-112`). | Organization report permission; read-only aggregate. Money is grouped by currency, never combined across unlike currencies. |
| GET `/api/catalog/events/mine/attendees` | Portfolio `Attendees`; optional eventId/status/search/page/pageSize; returns event filter options and paged ticket rows (ticket/event/show IDs, seat, status, issued time, check-in and buyer email) (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:139-170`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:186-204`). | `catalog.events.attendees.read` plus org scope; invalid page/status 400; every access is audited. Search by buyer email is permission-gated; full email requires separate email-read permission. |
| GET `/api/catalog/events/mine/{eventId}/overview` | Event `Overview`; optional `from/to` date window; returns event header, UTC window, ticket/order/revenue/refund/check-in totals and breakdown by show/ticket type (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:208-241`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:59-74,114-142`). | Requires event ownership and report permission; data is read from Ticketing, Booking, Payment and Admission projections. |
| GET `/api/catalog/events/mine/{eventId}/attendees` | Event `Attendees`; query page/pageSize, optional showId/status and `includeEmail`; returns event header, show filter options and page of ticket rows with seat/status/revoke reason/issued/check-in and buyer email (masked by default) (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:256-332`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:158-184`). | Requires attendee-read permission and ownership. Foreign show returns not-found; full email additionally needs `catalog.events.attendees.email.read`. Query access is audited. One row = one ticket, not one unique person. |
| GET `/api/catalog/events/mine/{eventId}/reports/revenue` | `Revenue`; optional `from/to`, buyer-email search `q`, page/pageSize; returns event/window/currency, summary of paid orders/tickets/gross/refunds/net/platform fees/provider fee/organizer payable/payout status, show breakdown and paged order rows (`production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsController.cs:343-380`; DTO `production/backend/src/Ticketing.Api/Controllers/OrganizerEventReportsDtos.cs:210-253`). | Requires event report permission and ownership. Email search requires separate email-read permission; invalid filters/page return 400. Query reads Booking/Payment/Ticketing/Admission aggregates and does not mutate state. |

## Luồng, dữ liệu DB dùng chung và side effect

Order operations controller đọc Booking orders, lấy show scope từ Catalog, đối chiếu Payment attempts và số tickets đã phát hành (OrderOperationsController.cs:30-45,69-107,194-209). Manual payment gọi payment settlement; ticket issue ghi audit intent rồi gọi issuer; reconcile hỏi provider rồi settlement (OrderOperationsController.cs:110-187). Analytics/report endpoints là SELECT projection qua Catalog, Booking, Inventory, Payment, Ticketing, Admission. Schema gốc và migration history không thuộc module shared này; mỗi bảng ở báo cáo owner: [Catalog](../catalog/events.md), [Booking](../booking.md), [Inventory](../inventory.md), [Payment](../payment.md), [Admission](../admission.md), [Ticketing](../ticketing.md).

| Luồng đọc | Bảng/khóa join hoặc dữ liệu chiếu | Ghi DB? |
|---|---|---|
| Order detail/list/operations | Booking.orders, order_items; Catalog shows/events; Payment.payment_attempts; Ticketing.tickets | SELECT, trừ action mutation dưới đây (OrderOperationsController.cs:30-107). |
| Organizer analytics/event report | Catalog event/show IDs → Booking orders → Inventory availability/Payment state/Ticketing/Admission counts; tiền dùng minor unit và currency của event | SELECT; PII attendee bị giới hạn/mask theo permission (report query implementations referenced by controller). |
| Manual payment/reconcile | Payment settlement mutates payment attempt, Booking order and related exception/outbox through payment service | Writes delegated to Payment/settlement service; provider query is external side effect (OrderOperationsController.cs:110-187). |
| Ticket issue request | Ticket issuer writes issuance intent/audit and later ticket rows; Booking order/item supplies source | Delegated; issuance/background transaction boundary owned by Ticketing issuer (OrderOperationsController.cs:110-187). |
| Reports/GET | Joins/projections above | No INSERT/UPDATE/DELETE in report routes. |

### Sơ đồ dữ liệu mà endpoints orders/report đọc

```mermaid
flowchart LR
    CATALOG["Catalog: events / shows"] --> API["Shared API: organizer reports, order ops, analytics"]
    BOOKING["Booking: orders / order_items / holds"] --> API
    INVENTORY["Inventory: units / buckets"] --> API
    PAYMENT["Payment: attempts / exceptions"] --> API
    TICKETING["Ticketing: tickets"] --> API
    ADMISSION["Admission: check_ins"] --> API
    API -->|thanh toán, payout, phát vé| OWNER["Command/service của module sở hữu dữ liệu"]
```

Đây là sơ đồ phụ thuộc dữ liệu, không phải FK mới hay một database schema riêng. Không tìm thấy migration tạo bảng dùng chung riêng cho các report routes. Bảng/cột, constraints và lịch sử thay đổi vẫn được thể hiện ở báo cáo sở hữu: [Catalog](../catalog/events.md), [Booking](../booking.md), [Inventory](../inventory.md), [Payment](../payment.md), [Ticketing](../ticketing.md), [Admission](../admission.md).

### Thay đổi dữ liệu, transaction và rollback

Only manual payment/reconciliation and ticket-issuance operations request writes. The exact tables/columns changed are those owned by Payment/Ticketing services and listed in their reports. Listings/reports are read-only. Provider query, audit, issuance/outbox and background ticket generation are external/asynchronous effects and cannot be assumed atomic with DB commit. Transaction/rollback implementation must be read in the invoked service; the controller does not establish a single cross-module transaction.

## Chưa rõ

The response fields for dashboard/attendee/revenue reports are listed above; a few anonymous query projections and the exact ticket-issuer success body are owned by service implementations. The event-scoped order routes resolve ownership through `ShowIdsAsync`/`ResolveOrderScopeAsync`, returning no matching scope for a foreign event (`production/backend/src/Ticketing.Api/Controllers/OrderOperationsController.cs:194-209`).


