# Domain model và state machines

**Trạng thái:** Draft for architecture review  
**Phạm vi:** MVP và các extension point gần nhất  
**Cập nhật:** 2026-08-13

## 1. Bounded contexts

| Context | Trách nhiệm | Không chịu trách nhiệm |
|---|---|---|
| Identity & Access | User, organization membership, role/permission | Nội dung event, inventory |
| Event Catalog | Event, venue, show, publish snapshot | Hold, order, payment |
| Map Definition | Geometry, zone/row/seat identity, versioning | Availability và giá giao dịch |
| Pricing & Inventory | Ticket type, capacity, availability, price rule | Payment settlement |
| Booking | Hold, cart/order creation, expiry | Provider-specific payment processing |
| Payment | Payment attempt, webhook, refund | Seat rendering |
| Ticketing | Ticket issuance, revoke, delivery | Payment authorization |
| Admission | Check-in, gate/device assignment | Order pricing |
| Reporting | Read models và exports | Transaction source of truth |

MVP có thể triển khai dưới dạng modular monolith, nhưng dependency giữa context phải đi qua application contracts/domain events, không truy cập bảng tùy tiện.

## 2. Aggregate và entity chính

### 2.1. Organization

- `OrganizationId`
- `LegalName`, `DisplayName`
- `Status`: Draft/PendingReview/Active/Suspended
- `SettlementProfileId` nullable
- `Version`

Invariant: chỉ organization `Active` mới publish event hoặc nhận thanh toán mới.

### 2.2. Membership

- `MembershipId`, `OrganizationId`, `UserId`
- `Roles[]`
- `Status`: Invited/Active/Revoked
- `EventScopes[]` cho staff giới hạn theo event

Invariant: role không tự cấp; thay đổi quyền phải audit và kiểm tra người thực hiện có quyền grant.

### 2.3. Event

- `EventId`, `OrganizationId`
- `Name`, `Slug`, `Description`, `Category`
- `VenueId`, `Timezone`
- `Status`
- `ReviewPolicy`: Required/Optional
- `SalesStartAt`, `SalesEndAt`
- `PublishedRevision`

Event là aggregate quản lý lifecycle và policy tổng quát; show giữ thời gian/capacity cụ thể.

### 2.4. Show

- `ShowId`, `EventId`
- `StartsAt`, `DoorsOpenAt`, `EndsAt`
- `Status`: Draft/Scheduled/OnSale/SalesPaused/Cancelled/Completed
- `MapVersionId` nullable
- `InventoryConfigurationId`

Invariant: `EndsAt > StartsAt`, sales window hợp lệ và published show không tham chiếu map draft.

### 2.5. MapDefinition và MapVersion

- `MapDefinitionId`, `VenueId`
- `MapVersionId`, `SchemaVersion`, `Revision`, `Status`
- `CanvasConfig`, `BackgroundAssetId`
- `Zones[]`, `Rows[]`, `Seats[]`
- `Checksum`, `CreatedBy`, `PublishedAt`

Seat có stable logical ID trong một map definition; geometry có thể đổi theo version. Inventory tham chiếu admission unit identity đã publish, không tham chiếu tọa độ canvas.

### 2.6. TicketType

- `TicketTypeId`, `ShowId`
- `Code`, `Name`, `Currency`, `UnitPriceMinor`
- `SalesStartAt`, `SalesEndAt`
- `PerOrderLimit`
- `AdmissionMode`: GeneralAdmission/ReservedSeat
- `ZoneIds[]` hoặc admission-unit mapping

Invariant: giá không âm; currency không thay đổi sau khi đã có order; thay đổi giá tạo price revision cho giao dịch tiếp theo.

### 2.7. InventoryUnit

Với reserved seating, mỗi seat là một unit. Với GA, capacity được quản lý bằng bucket/counter có invariant tương đương.

- `InventoryUnitId`, `ShowId`, `TicketTypeId`
- `SeatId` nullable
- `Status`: Available/Held/Sold/Blocked
- `ActiveHoldId` nullable
- `OrderId` nullable
- `Version`

### 2.8. Hold

- `HoldId`, `CustomerId` hoặc `SessionId`
- `ShowId`, `Status`
- `Items[]`: inventory unit hoặc GA quantity
- `ExpiresAt`, `CreatedAt`
- `Version`, `IdempotencyKeyHash`

Hold là quyền tạm thời, không phải order và không bảo đảm payment sẽ thành công.

### 2.9. Order

- `OrderId`, `OrderCode`, `CustomerId`
- `OrganizationId`, `EventId`, `ShowId`
- `Status`
- `Items[]` với price snapshot
- `SubtotalMinor`, `FeeMinor`, `DiscountMinor`, `TotalMinor`, `Currency`
- `BuyerSnapshot`, `TermsAcceptedAt`
- `ExpiresAt`, `PaidAt`, `Version`

Invariant: tổng tiền bằng tổng các thành phần; item/currency bất biến sau khi bắt đầu payment, trừ workflow adjustment rõ ràng.

### 2.10. PaymentAttempt

- `PaymentAttemptId`, `OrderId`, `Provider`
- `ProviderReference`
- `AmountMinor`, `Currency`
- `Status`
- `IdempotencyKeyHash`
- `CreatedAt`, `AuthorizedAt`, `CapturedAt`, `FailedAt`

Một order có thể có nhiều attempt tuần tự nhưng chỉ được công nhận paid một lần.

### 2.11. Ticket

- `TicketId`, `TicketCode`, `OrderItemId`
- `EventId`, `ShowId`, `AdmissionUnitId`
- `HolderSnapshot`
- `Status`: Active/CheckedIn/Revoked/Refunded
- `IssuedAt`, `RevokedAt`
- `TokenVersion`

### 2.12. CheckIn

- `CheckInId`, `TicketId`, `EventId`, `ShowId`
- `GateId`, `DeviceId`, `StaffUserId`
- `Result`, `OccurredAt`, `CorrelationId`

Successful check-in phải unique theo ticket, trừ workflow undo có permission và audit riêng.

## 3. State machines

### 3.1. Organization

```text
Draft -> PendingReview -> Active -> Suspended
  ^           |            |          |
  +-----------+ rejection  +----------+ reinstate
```

| Transition | Actor | Điều kiện |
|---|---|---|
| Draft → PendingReview | OrganizerOwner | Hồ sơ tối thiểu đầy đủ |
| PendingReview → Active | PlatformAdmin | Review đạt |
| PendingReview → Draft | PlatformAdmin | Có reason yêu cầu sửa |
| Active → Suspended | PlatformAdmin | Risk/compliance reason |
| Suspended → Active | PlatformAdmin | Remediation hoàn tất |

### 3.2. Event

```text
Draft -> PendingReview -> Published -> Completed
  ^            |              |  |
  |            v              |  +-> Cancelled
  +--------- Rejected         +----> SalesPaused -> Published
```

- `Cancelled` là terminal về bán mới; refund policy chạy riêng.
- `Completed` chỉ sau khi mọi show kết thúc.
- Sửa nội dung nhạy cảm sau publish có thể tạo revision và yêu cầu review lại.
- Với `ReviewPolicy=Optional`, transition Draft → Published được phép sau validation/risk checks; nếu bị flag thì đi qua PendingReview.

### 3.3. Show

```text
Draft -> Scheduled -> OnSale -> SalesPaused -> OnSale
                     |   |                     |
                     |   +-> SoldOut           |
                     +------> Cancelled <------+
                              
OnSale/SoldOut/SalesPaused -> Completed (sau thời gian diễn)
```

`SoldOut` có thể là trạng thái suy diễn từ inventory thay vì persisted state; quyết định implementation phải nhất quán.

### 3.4. InventoryUnit

```text
Available --create hold--> Held --payment success--> Sold
    |                        |
    |                        +--expiry/release--> Available
    +--operator block--> Blocked --unblock--> Available
Held --administrative invalidation--> Blocked/Available
Sold --approved refund policy--> Available hoặc Blocked
```

Quy tắc:

- Transition phải atomic và dùng expected current state/version.
- Hold ID phải khớp khi `Held → Sold` hoặc release.
- Refund không mặc định mở bán lại nếu show đã bắt đầu hoặc policy cấm resale.

### 3.5. Hold

```text
Active -> Converted
   |  
   +-> Released
   +-> Expired
   +-> Cancelled
```

- `Converted`: order hợp lệ đã nhận quyền với inventory của hold.
- `Expired`: server time vượt `ExpiresAt` và chưa converted.
- Terminal transition idempotent.

### 3.6. Order

```text
PendingPayment --verified payment--> Paid --refund--> Refunded
      |                                |
      +--timeout--> Expired            +--revoke/cancel event policy
      +--user/admin cancel--> Cancelled
      +--payment terminal failure--> PaymentFailed
```

Quy tắc:

- `Paid` chỉ từ verified provider event hoặc trusted reconciliation.
- Late success sau `Expired` tạo `PaymentException(LateSuccessRefundPending)`; không tự phát hành vé hoặc chiếm lại inventory và chờ workflow hoàn tiền VNPAY.
- `Refunded` MVP là toàn phần; trạng thái partial để Phase 2.

### 3.7. PaymentAttempt

```text
Created -> Pending -> Authorized -> Captured
   |         |           |
   +---------+-----------+-> Failed
             +-------------> Cancelled
Captured ------------------> Refunded
```

Provider có thể gộp Authorized/Captured; adapter chuẩn hóa thành domain events.

### 3.8. Ticket

```text
Active -> CheckedIn
   |
   +-> Revoked
   +-> Refunded
```

- `CheckedIn` không được quay về Active trừ supervisor undo workflow.
- Revoked/refunded token phải bị từ chối ngay cả khi chữ ký hợp lệ.

## 4. Domain events tối thiểu

- `OrganizationActivated`
- `EventPublished`, `EventCancelled`
- `ShowSalesOpened`, `ShowSalesPaused`
- `InventoryHeld`, `HoldExpired`, `InventoryReleased`, `InventorySold`
- `OrderCreated`, `OrderExpired`, `OrderPaid`, `OrderRefunded`
- `PaymentSucceeded`, `PaymentFailed`, `PaymentRefunded`
- `TicketsIssued`, `TicketRevoked`
- `TicketCheckedIn`, `CheckInRejected`

Event envelope gồm `eventId`, `eventType`, `aggregateId`, `aggregateVersion`, `occurredAt`, `correlationId`, `causationId`, `tenantId` và payload version.

## 5. Command ownership

| Command | Aggregate/context quyết định |
|---|---|
| Publish event | Event Catalog |
| Publish map version | Map Definition |
| Hold seats/quantity | Pricing & Inventory + Booking transaction boundary |
| Create order | Booking |
| Mark payment success | Payment adapter + Booking policy |
| Issue tickets | Ticketing, sau OrderPaid |
| Check in ticket | Admission |

Reporting/read model không được phát command thay đổi transaction state trực tiếp.

## 6. Đồng nhất thuật ngữ

- **Zone:** vùng hình học/logic trên map.
- **Seat:** chỗ ngồi định danh.
- **Ticket type:** sản phẩm/giá bán áp dụng cho admission units.
- **Inventory unit:** đơn vị độc quyền có thể hold/sell.
- **Hold:** quyền tạm thời trên inventory.
- **Order:** nghĩa vụ thanh toán và price snapshot.
- **Ticket:** credential được phát hành sau khi order paid.

Không dùng `BookedSeats` như nguồn dữ liệu chính thức; availability là kết quả của inventory state.

## 7. Consistency boundaries

- Tạo hold và chiếm inventory phải nằm trong một atomic boundary logic.
- Chuyển order sang Paid và bảo đảm chỉ phát hành đúng số ticket phải idempotent; có thể dùng outbox.
- Check-in thành công phải dùng unique constraint/conditional update.
- Event publish tạo immutable public revision; read model/CDN cập nhật bất đồng bộ được phép.

## 8. Open questions

- Guest checkout được phép theo platform/event policy; cần chốt phương thức xác minh guest và identity merge.
- GA inventory dùng counter transaction trong SQL hay Redis reservation front door?
- Một order có được chứa nhiều show/event không? MVP khuyến nghị một show/order.
- Refund có tự mở lại inventory không? Mặc định tạm thời: không tự mở lại.
- Map version migration khi đã có hold/sold seat được phép đến mức nào?
- Ticket holder có khác buyer trong MVP không?
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
