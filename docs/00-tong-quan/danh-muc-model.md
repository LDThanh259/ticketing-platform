# Danh mục model nghiệp vụ production

> **Ngày đọc:** 2026-11-16
> **Commit snapshot:** `b74d50f` (nhánh `main`)
> **Nguồn:** đọc tĩnh mã nguồn `production/backend/src`; đối chiếu tên bảng với `OnModelCreating` và EF model snapshot.
> **Bản chất:** đây là mô tả model theo source tại thời điểm đọc, không phải xác nhận migration đã được áp dụng trên một database đang chạy.
>
> Đường dẫn file trong bảng tính từ `production/backend/src/Modules/` (ví dụ `Ticketing.Catalog/Domain/Entities/Event.cs`).

## 1. Cách đọc

| Khái niệm | Ý nghĩa trong tài liệu này |
|---|---|
| Aggregate root | Model giữ invariant nghiệp vụ và sở hữu các entity con; thay đổi phải đi qua method của nó (ví dụ `Event`). |
| Entity con | Chỉ tồn tại trong aggregate, không có vòng đời độc lập (ví dụ `Show`, `TicketType`, `HoldItem`). |
| Owned entity / JSON | Value object lưu trong JSON của chủ sở hữu (ví dụ `NotificationContent`). |
| Model an-emic | Model chỉ có dữ liệu; hành vi nằm ở handler/service/worker (phần lớn Booking, Inventory, Ticketing, Payment). |
| Shadow entity | Class chỉ để EF sinh FK thật sang bảng của module khác; không tạo bảng và bị `ExcludeFromMigrations` (ví dụ `OrderItemLink`, `TicketPrincipal`). |
| Enum trạng thái | Enum quyết định vòng đời; cột thường lưu dạng chuỗi để mở rộng không cần migration dữ liệu. |
| Domain event | Event nội bộ module; có thể được outbox phát thành integration event. |

## 2. Sơ đồ quan hệ module

```mermaid
flowchart LR
  Identity --> Catalog
  Identity --> Booking
  Catalog --> MapDefinition
  Catalog --> Inventory
  Booking --> Inventory
  Booking --> Payment
  Payment --> Ticketing
  Ticketing --> Admission
  Catalog --> Media
  MapDefinition --> Media
  Booking --> Notification
  Payment --> Notification
  Ticketing --> Notification
  Identity --> Notification
```

Sơ đồ thể hiện phụ thuộc nghiệp vụ ở mức module, không phải FK database. Phần lớn tham chiếu xuyên module là **Guid mềm** (không có FK constraint xuyên module); ngoại lệ là các shadow entity dùng để tạo FK thật (`OrderItemLink`, `TicketPrincipal`).

## 3. Chức năng chính theo module

| Module | Chức năng chính | Model trung tâm |
|---|---|---|
| Catalog | CRUD venue/event/show/ticket type; submit → review → publish; cancel/complete; danh mục; public/organizer queries | `Event`, `Show`, `TicketType`, `Venue` |
| Booking | Giữ chỗ có hạn; checkout thành order; idempotency; seat allocation; order expiry | `Hold`, `HoldItem`, `Order`, `OrderItem`, `OrderItemSeatAllocation` |
| Inventory | Provision GA/bucket/ghế; reserve/release; hold expiry; realtime availability | `InventoryUnit`, `InventoryBucket`, `InventoryBucketHold` |
| MapDefinition | Quản lý sơ đồ venue replace-all; map version bất biến; truy vấn seat map | `MapVersion`, `Section`, `Row`, `SeatDefinition`, `VenueMapImage` |
| Ticketing | Phát hành vé sau thanh toán; QR sign/verify; thu hồi vé; đối soát đơn đã trả | `Ticket`, `TicketQrIssueAudit`, `TicketIssuanceFailure` |
| Payment | Thanh toán VNPay/PayPal; webhook; settlement; hoàn tiền; reconciliation | `PaymentAttempt`, `PaymentProviderEvent`, `PaymentException` |
| Admission | Gate; phân công staff; check-in online/offline; audit scan; idempotency | `Gate`, `CheckInAssignment`, `CheckIn`, `ScanAttempt`, `CheckInIdempotencyRecord`, `Offline*` |
| Media | Upload direct/presigned/chunked; xử lý ảnh; storage; transcode; delete | `MediaAsset`, `MediaVariant`, `MediaUploadSession`, `MediaUploadPart` |
| Notification | Template đa ngôn ngữ; gửi email/SMS/push/in-app; lịch gửi; preference; device token | `NotificationEntity`, `NotificationTemplate`, `ScheduledNotification`, `UserDeviceToken` |
| Identity | Auth/session BFF; RBAC global/org; organization membership; MFA; import Keycloak; audit | `UserEntity`, `SessionEntity`, `RoleEntity`, `PermissionEntity`, `OrganizationEntity` |
| Platform | Outbox/Inbox; audit; cross-module UoW; rate limit; health | `OutboxMessage`, `AuditLogEntry`, `GenericNotificationRequest` |

## 4. Catalog (`Ticketing.Catalog`)

### 4.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `Event`<br>`Domain/Entities/Event.cs` | `events` | Aggregate root của Catalog; 1 event có nhiều show | `Create`, `UpdateDetails`, `AddShow`, `SetCategories`, `SubmitForReview(autoApprove)`, `Approve`, `RejectReview`, `Cancel`, `MarkCompleted`; private `EnsureDraft`, `EnsureVenueMapVersions`, `Sanitize`, `ResolveCurrency` | `Draft → PendingReview → Published → Completed/Cancelled`. Bắt buộc banner trước review; ≥1 show chưa đóng; mọi show active có ≥1 TicketType và capacity > 0; offline show phải có `MapVersionId`; `EndAt > StartAt`; offline phải có venue; một event chỉ một currency; HTML description được sanitize |
| `Show`<br>`Domain/Entities/Show.cs` | `shows` | Suất diễn, thuộc đúng 1 event | `Create` (trong khung giờ event), `AddTicketType`, `AssignMapVersion`, `ClearMapVersion`, `Cancel`, `MarkOngoing`, `MarkCompleted` | `Scheduled → Ongoing → Completed`; `Cancelled`. Không thêm TicketType hoặc gán map khi đã đóng |
| `TicketType`<br>`Domain/Entities/TicketType.cs` | `ticket_types` | Hạng vé GA hoặc Reserved Seating | `Create`, `Close`, `RelinkSeatMap`, `SetCapacityBeforePublish`, `MarkSoldOut`, `MarkOnSale`; private `Touch` | `Scheduled → OnSale → SoldOut/Closed`. `SeatMapSectionId = null` là GA; capacity immutable sau publish; `Price ≥ 0`, `MinPerOrder ≥ 1`, `MaxPerOrder ≥ MinPerOrder`, `SaleEndAt > SaleStartAt`; `Revision++` mỗi mutation |
| `Venue`<br>`Domain/Entities/Venue.cs` | `venues` | Địa điểm offline, aggregate riêng | `Create`, `Update` | Thuộc organization; không giữ danh sách Event (tham chiếu qua `Event.VenueId`) |
| `EventCategory`<br>`Domain/Entities/EventCategory.cs` | `event_categories` | Danh mục phân loại sự kiện | `Create` | `Slug`, `Name`, `SortOrder`, `IsActive` |
| `EventCategoryAssignment`<br>`Domain/Entities/EventCategoryAssignment.cs` | `event_category_assignments` | Join Event ↔ Category | constructor | `Event.SetCategories` distinct theo `Category.Id` |
| `CategoryCatalog`<br>`Domain/CategoryCatalog.cs` (static) | — | Danh mục mặc định + alias | `All`, `IsValidSlug`, `GetName`, `TryResolveSlug` | 9 slug chuẩn; hỗ trợ alias (`music`, `sport`, `art`, `hội thảo`) |
| Domain events<br>`Domain/Events/CatalogDomainEvents.cs` | — | Tích hợp module khác | `EventPublishedDomainEvent`, `EventCancelledDomainEvent`, `ShowCancelledDomainEvent`, `TicketTypeClosedDomainEvent`, `TicketTypeInfo` | Payload chứa toàn bộ TicketType khi publish |
| Enums<br>`Domain/Enums/CatalogEnums.cs` | — | Trạng thái | `EventStatus`, `ShowStatus`, `TicketTypeStatus`, `EventMode` | Draft/PendingReview/Published/Completed/Cancelled; Scheduled/Ongoing/Completed/Cancelled; Scheduled/OnSale/SoldOut/Closed; Offline/Online |

### 4.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `CreateEventCommandHandler`, `UpdateEventCommandHandler` | Tạo/sửa event trong Draft; kiểm currency và thời gian |
| `SubmitEventCommandHandler`, `ReviewEventCommandHandler` | Submit → PendingReview; approve → Published; reject → Draft |
| `CancelEventCommandHandler`, `CancelShowCommandHandler` | Phát event `EventCancelledDomainEvent` / `ShowCancelledDomainEvent` |
| `CloseTicketTypeCommandHandler` | Đóng bán sớm, phát `TicketTypeClosedDomainEvent` |
| `AssignMapVersionCommandHandler` | Gán map version cho show |
| `ShowStatusWorker` | Chuyển `Scheduled → Ongoing → Completed` theo thời gian |

## 5. Booking (`Ticketing.Booking`)

### 5.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `Hold`<br>`Domain/Hold.cs` | `holds` | Giỏ giữ chỗ của một actor cho một show | Model an-emic; tạo/hủy ở `CreateHoldHandler` / `CancelHoldHandler`; đọc ở `CreateOrderHandler` | `Active → Converted / Expired / Cancelled`; có `IdempotencyKey`, `ExpiresAt` |
| `HoldItem`<br>`Domain/HoldItem.cs` | `hold_items` | Một dòng giữ: đúng 1 ghế hoặc 1 bucket GA | an-emic; tạo ở `CreateHoldHandler` | CHECK `chk_hold_item_target` (không đồng thời `InventoryUnitId` và `BucketId`); `SelectionOrdinal` 1..N cho ghế, null với GA |
| `Order`<br>`Domain/Order.cs` | `orders` | Đơn hàng sau checkout | Tạo ở `CreateOrderHandler`; đọc ở queries/workers | 1-1 với Hold (unique `HoldId`); `PendingPayment → Paid / Expired / LateSuccessRefundPending / Refunded / RefundPending`; `OrderStatusRules.EffectiveStatus` suy ra Expired theo DB clock; snapshot Catalog; buyer + consent (CHECK `chk_order_buyer_consent`) |
| `OrderItem`<br>`Domain/OrderItem.cs` | `order_items` | Dòng giá tại thời điểm checkout | an-emic; snapshot `TicketTypeName`, `UnitPriceMinor` | `Quantity > 0`, `UnitPriceMinor ≥ 0` |
| `OrderItemSeatAllocation`<br>`Domain/OrderItemSeatAllocation.cs` | `order_item_seat_allocations` | Liên kết bền vững ghế ↔ vé của dòng order | Tạo ở `CreateOrderHandler` từ `HoldItem.SelectionOrdinal` | Unique `(OrderItemId, TicketOrdinal)`; unique `InventoryUnitId`; `TicketOrdinal > 0`; snapshot `SeatLabel` / `SectionId` / `MapVersionId` |
| `IdempotencyRecord`<br>`Domain/IdempotencyRecord.cs` | `booking_idempotency_records` | Idempotency của Booking | `BookingIdempotencyStore` | Unique `(Scope, ActorId, KeyHash)`; khác fingerprint → 409; retention 24h |
| Enums/rules | — | Trạng thái | `HoldStatus`, `OrderStatus`, `OrderStatusRules` | Active/Converted/Expired/Cancelled; PendingPayment/Paid/Expired/LateSuccessRefundPending/Refunded/RefundPending |

### 5.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `CreateHoldHandler` | Tạo hold + hold items; gọi Inventory reservation; áp rate limit/idempotency |
| `CancelHoldHandler` | Hủy hold; hoàn inventory; chuyển trạng thái |
| `CreateOrderHandler` | Checkout: đọc hold, tính giá server, chụp allocation, ghi buyer/consent, tạo order |
| `OrderExpiryWorker` | Chuyển order quá hạn sang `Expired`, phát event dọn dẹp |
| `BookingIdempotencyCleanupWorker` | Dọn idempotency record hết hạn |
| `BookingQueries`, `OrganizerOrderQueries` | Đọc order/booking cho public/organizer |

## 6. Inventory (`Ticketing.Inventory`)

### 6.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `InventoryBucket`<br>`Domain/InventoryBucket.cs` | `inventory_buckets` | Sức chứa GA của một show/ticket type | an-emic; reserve/release ở `InventoryReservationService`; provision ở `InventoryProvisioningService` | `Available` computed = `SellableCapacity - SoldQuantity - HeldQuantity`; `Version` optimistic concurrency; CHECK held + sold ≤ sellable |
| `InventoryBucketHold`<br>`Domain/InventoryBucketHold.cs` | `inventory_bucket_holds` | Reservation GA theo từng hold | `GaHoldExpiryWorker`; chuyển Sold khi payment | `Released = true` chống double-decrement; `SoldAt`; không FK sang Booking |
| `InventoryUnit`<br>`Domain/InventoryUnit.cs` | `inventory_units` | Một ghế cụ thể của show (snapshot) | Reserve/release/block ở `InventoryReservationService`; reclaim ở `HoldExpiryWorker` | `Available / Held / Sold / Blocked`; `ActiveHoldId`, `HoldExpiresAt`, `SoldAt`, `Version`; `RowLabel` / `SeatNumber` immutable sau provision |
| Enum<br>`Domain/Enums/InventoryUnitStatus.cs` | — | Trạng thái ghế | `InventoryUnitStatus` | Available, Held, Sold, Blocked |

### 6.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `InventoryProvisioningService` | Tạo `InventoryUnit` từ `SeatDefinition` và `InventoryBucket` từ `TicketType.Capacity` khi event publish |
| `InventoryReservationService` | Giữ ghế GA/bucket; kiểm capacity; trả kết quả reserve/release |
| `HoldExpiryWorker` | Reclaim ghế `Held` quá hạn; chuyển về `Available` |
| `GaHoldExpiryWorker` | Quét `InventoryBucketHold` chưa `Released`, hoàn `HeldQuantity` |
| `EventPublishedConsumer` | Nhận `catalog.event.published` để provision |
| `AvailabilityNotifier`, `SignalRAvailabilityPublisher` | Phát thay đổi tồn kho realtime |

## 7. MapDefinition (`Ticketing.MapDefinition`)

### 7.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `MapVersion`<br>`Domain/MapVersion.cs` | `map_versions` | Snapshot sơ đồ venue bất biến, gắn vào Show | `Create` | `SnapshotJson` ≤ `MapDefinitionLimits.MaxSnapshotBytes`; version/schema version; không sửa sau tạo |
| `Section`<br>`Domain/Section.cs` | `map_sections` | Khu vực trong venue (Khán đài A, Fanpit…) | Quản lý bởi `VenueMapService` (replace-all) | `CatalogVenueId` (Guid mềm); `SectionType.Ga/Seated`; `PolygonPointsJson`; `GaCapacity` chỉ có ý nghĩa với GA |
| `Row`<br>`Domain/Row.cs` | `map_rows` | Hàng ghế trong section seated | an-emic | `RowLabel`, `DisplayOrder` |
| `SeatDefinition`<br>`Domain/SeatDefinition.cs` | `map_seat_definitions` | Ghế cụ thể | an-emic | `SeatNumber` dạng string (1A/1B); `PositionX/Y`; `IsActive = false` là ghế bị loại vĩnh viễn |
| `VenueMapImage`<br>`Domain/VenueMapImage.cs` | `map_venue_images` | Ảnh sơ đồ tổng thể của venue | an-emic | `CatalogVenueId`; `MapImageUrl`; `Rotation` 0/90/180/270 |
| `VenueMapRevision`<br>`Domain/VenueMapRevision.cs` | `map_venue_revisions` | Concurrency token cho aggregate replace-all | an-emic | `Version`, `UpdatedAt` |
| Enum<br>`Domain/SectionType.cs` | — | Loại section | `SectionType` | Ga, Seated |

### 7.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `VenueMapService` | Validate sơ đồ, replace-all theo venue, tăng `VenueMapRevision`, tạo `MapVersion` |
| `MapDefinitionReader` | Đọc section/row/seat phục vụ editor và query |
| `DbSeatMapReader`, `InMemorySeatMapReader` | Đọc seat map theo show/map version |
| `MapImageReferenceReader` | Kiểm tham chiếu ảnh nền trong Media |

## 8. Ticketing (`Ticketing.Ticketing`)

### 8.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `Ticket`<br>`Domain/Ticket.cs` | `tickets` | Một vé = một admission unit đã trả tiền | `TicketIssuer` phát hành; `TicketRevoker` thu hồi; `TicketQrSigner` ký QR; `PaidOrderTicketReconciliationWorker` bù vé | Id deterministic từ `(OrderItemId, Ordinal)` (sinh bởi `TicketIssuer.TicketId`), unique; snapshot `EventName` / `ShowStartAt` / `VenueName` / `InventoryUnitId` / `SeatLabel` / `SectionId` / `MapVersionId`; `Status = Issued/Revoked`; `TokenVersion ≥ 1` (tăng khi revoke); `QrIssueCount`, `LastQrIssuedAt`; `RevokedAt`, `RevokeReason` |
| `TicketQrIssueAudit`<br>`Domain/Ticket.cs` | `ticket_qr_issue_audits` | Audit mỗi lần phát QR | Ghi khi issue/re-issue | Không lưu token/QR, chỉ `TokenVersion`, actor, thời điểm |
| `OrderItemLink`<br>`Domain/Ticket.cs` (shadow) | `order_items` (`ExcludeFromMigrations`) | Principal để sinh FK thật sang `order_items` | Chỉ tồn tại trong model | Không tạo bảng, không migration |
| `TicketIssuanceFailure`<br>`Domain/Ticket.cs` | `ticket_issuance_failures` | Trạng thái retry có giới hạn cho đơn đã trả tiền | `AttemptCount`, `LastErrorCode`, `LastFailedAt` | Chống retry vô hạn |
| Enum<br>`Domain/TicketStatus.cs` | — | Vòng đời vé | `TicketStatus` | Issued, Revoked (không có CheckedIn — Admission giữ trạng thái đó) |

### 8.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `TicketIssuer` | Phát hành vé từ order `Paid`; đọc allocation từ Booking; id deterministic; outbox/inbox |
| `TicketRevoker` | Thu hồi vé khi refund; tăng `TokenVersion`; ghi lý do |
| `TicketQrSigner`, `QrKeyRing` | Ký QR bằng key ring; health check key |
| `TicketQueries`, `TicketQrQueries` | Tra cứu vé/QR cho booking và scanner |
| `OrderAcceptedTicketLookup` | Tra cứu vé đã accepted cho Admission |
| `PaidOrderTicketReconciliationWorker` | Bù vé cho đơn đã trả tiền nhưng chưa phát hành |
| `PaymentConfirmedConsumer`, `PaymentRefundedConsumer` | Phát hành/thu hồi theo event payment |

## 9. Payment (`Ticketing.Payment`)

### 9.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `PaymentAttempt`<br>`Domain/PaymentAttempt.cs` | `payment_attempts` | Một lần thanh toán qua provider | `PaymentSettlementService`, adapter VNPay/PayPal, reconciliation worker | `Provider` (mặc định VNPay), `ProviderReference`, `ProviderRequestId`, `ProviderTransactionReference`, `ProviderApprovalUrl` (bí mật của buyer, chỉ owner đọc); `AmountMinor`, `Currency`, `Status`, `ExpiresAt`, `PaidAt`, `RefundedAt`; reconciliation attempts/backoff/manual review |
| `PaymentProviderEvent`<br>`Domain/PaymentAttempt.cs` | `payment_provider_events` | Chống lặp webhook | Lưu `ProviderEventKey`, `ProviderReference`, `EventType`, `ResponseJson` | Unique provider event key; payload đã xác minh |
| `PaymentException`<br>`Domain/PaymentAttempt.cs` | `payment_exceptions` | Discrepancy/hoàn tiền cần xử lý | `PaymentExceptionTypes` + reconciliation | `Type` (AmountMismatch, LateSuccessRefundPending, RefundPendingProviderConfirmation, PaymentRequiresManualReview…); số tiền thực tế; provider refund reference; trạng thái Pending/Resolved/Refunded |
| Static<br>`Domain/PaymentAttempt.cs` | — | Hằng số exception | `PaymentExceptionTypes` | AmountMismatch, LateSuccessRefundPending, EventCancellationRefundReasonPrefix, ShowCancellationRefundReasonPrefix, PaymentRequiresManualReview… |
| Enums<br>`Domain/PaymentStatus.cs` | — | Trạng thái | `PaymentStatus`, `PaymentExceptionStatus` | Pending/Paid/Expired/Refunded/UnknownPendingReconciliation; Pending/Resolved/Refunded |

### 9.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `PaymentEndpoints` | Tạo payment attempt, nhận webhook/IPN, hoàn tiền |
| `PaymentSettlementService` | Xác minh kết quả provider, cập nhật attempt/order, phát event |
| `RetryingPaymentSettlementService` | Retry settlement có kiểm soát |
| `VnpayAdapter`, `PayPalAdapter` | Tích hợp provider cụ thể |
| `PaymentReconciliationWorker` | Đối soát attempt treo/lệch; chuyển manual review |
| `PaymentCancellationRefundConsumer` | Hoàn tiền khi event/show bị hủy |

## 10. Admission (`Ticketing.Admission`)

### 10.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `Gate`<br>`Domain/Gate.cs` | `gates` | Cổng soát vé của một show | `GateStore` | `Active/Inactive`; unique `(ShowId, Code)`; không xóa cứng vì FK Restrict từ check-in |
| `CheckInAssignment`<br>`Domain/CheckInAssignment.cs` | `check_in_assignments` | Phân công staff ↔ show ↔ gate | `CheckInAssignmentStore`, `CheckInAuthorizationService` | `ValidFrom/ValidUntil`, `RevokedAt` (thu hồi có hiệu lực ngay request kế tiếp); FK composite `(GateId, ShowId)`; unique active assignment `(StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL` |
| `CheckIn`<br>`Domain/CheckIn.cs` | `check_ins` | Một lần quét được chấp nhận | `CheckInService`, `OfflineCheckInServices` | Chỉ lưu `Accepted`; unique `TicketId` (chống quét hai lần); `CheckedInAt` lấy từ DB `NOW()`; snapshot ghế; không PII; `SourceEventId` |
| `ScanAttempt`<br>`Domain/CheckIn.cs` | `scan_attempts` | Audit mọi scan online | `ScanAttemptAuditService` | `Outcome`, `TokenFingerprint`, `DeviceId`, `ClientIp`, `CorrelationId`, `AttemptedAt` |
| `CheckInIdempotencyRecord`<br>`Domain/CheckInIdempotencyRecord.cs` | `check_in_idempotency_records` | Idempotency riêng của check-in | `CheckInIdempotencyStore`, `IdempotencyRetentionService` | `Scope = checkins:create`; `KeyHash` SHA-256; `Fingerprint`; lưu response để replay; unique `(Scope, StaffUserId, ShowId, KeyHash)`; retention 7 ngày |
| `OfflineCheckInBundle`<br>`Domain/OfflineCheckInBundle.cs` | `offline_check_in_bundles` | Bundle cấp quyền quét offline | `OfflineCheckInServices` | Gắn `AssignmentId`, cửa sổ hiệu lực assignment, `IssuedAt/ExpiresAt` |
| `OfflineCheckInBundleTicket`<br>`Domain/OfflineCheckInBundle.cs` | `offline_check_in_bundle_tickets` | Snapshot vé trong bundle | `OfflineCheckInServices` | `TokenVersion`, `SeatLabel`, `SectionId`; PK `(BundleId, TicketId)` |
| `OfflineCheckInEvent`<br>`Domain/OfflineCheckInBundle.cs` | `offline_check_in_events` | Scan upload từ hàng đợi offline | `OfflineCheckInServices` | `ScannedAt/SyncedAt`, `Outcome`, `ClockSkewSeconds`, `AssignmentWindowViolation`, `TicketRevokedAtSync`, `ConflictWithEventId` |
| `OfflineRevokedAdmission`<br>`Domain/OfflineCheckInBundle.cs` | `offline_revoked_admissions` | Cảnh báo vé đã revoke nhưng vào offline | Worker/service | Durable warning để đối soát; FK 1-1 với offline event |
| `TicketPrincipal`<br>`Persistence/AdmissionDbContext.cs` (shadow) | `tickets` (`ExcludeFromMigrations`) | Principal cho FK sang tickets | Chỉ trong model | Không tạo bảng |
| Enums<br>`Domain/CheckIn.cs`, `Domain/Gate.cs`, `Domain/CheckInIdempotencyRecord.cs` | — | Trạng thái | `CheckInOutcome`, `GateStatus`, `IdempotencyStatus` | CheckInOutcome chỉ Accepted; Active/Inactive; InProgress/Completed |

### 10.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `AdmissionEndpoints` | Cấp gate/assignment, check-in online, upload offline |
| `CheckInService` | Xác minh token, idempotency, ghi `CheckIn` + `ScanAttempt` |
| `CheckInAuthorizationService` | Đọc assignment theo request; thu hồi tức thời |
| `GateStore`, `CheckInAssignmentStore` | CRUD gate/assignment; không xóa cứng gate |
| `ScanAttemptAuditService` | Ghi audit mọi scan (kể cả từ chối) |
| `OfflineCheckInServices` | Cấp bundle, xử lý queue offline, phát hiện revoked |
| `IdempotencyRetentionService` | Dọn idempotency record 7 ngày |

## 11. Media (`Ticketing.Media`)

### 11.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `MediaAsset`<br>`Domain/Entities/MediaAsset.cs` | `media_assets` | Metadata tài sản media; binary ở storage | `MediaService`, `ImageProcessingService`, `MediaTranscodeService` | `New`, `MarkUploaded`, `AttachOwner`, `MarkReady`, `MarkPublicMapImage`, `MarkFailed`, `MarkDeleted`; `OwnerModule/OwnerEntityId` tham chiếu lỏng; `Visibility` mặc định Public với Catalog, Private với module khác; `PublicMapVersionId` |
| `MediaVariant`<br>`Domain/Entities/MediaAsset.cs` | `media_variants` | Biến thể sau xử lý | `New` | `Thumbnail_200`, `HLS_720p`; `Width/Height/SizeBytes` |
| `MediaUploadSession`<br>`Domain/Entities/MediaUploadSession.cs` | `media_upload_sessions` | Session upload chunked | `UploadStrategyResolver`, Local/Minio providers | `New`, `MarkCompleted`, `MarkAborted`, `MarkExpired`; `UploadId`, `TotalParts`, `ExpiresAt`, `Parts` |
| `MediaUploadPart`<br>`Domain/Entities/MediaUploadSession.cs` | `media_upload_parts` | Một part đã upload | `New` | `PartNumber`, `ETag`, `SizeBytes`, `UploadedAt` |
| Enums<br>`Domain/Enums/MediaEnums.cs` | — | Trạng thái/chiến lược | `MediaStatus`, `MediaKind`, `UploadStrategy`, `MediaVariantType`, `UploadSessionStatus` | Pending/Uploading/Processing/Ready/Failed/Deleted; Image/Document/Video; Direct/PresignedSingle/Chunked; Thumbnail_200/HLS_720p; InProgress/Completed/Aborted/Expired |
| Events<br>`Domain/Events/MediaEvents.cs` | — | Tích hợp | `MediaUploadedEvent`, `MediaDeletedEvent`, `MediaReadyEvent` | Dùng cho transcode/cleanup/reference |

### 11.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `MediaService` | Tạo asset, upload intent, confirm, xóa, phân quyền đọc |
| `MediaController`, `LargeMediaUploadController` | API upload đơn/chunked |
| `UploadStrategyResolver` | Chọn Direct/PresignedSingle/Chunked theo kích thước khai báo |
| `LocalStorageProvider`, `MinioStorageProvider` | Lưu/nạp binary + presigned URL |
| `ImageProcessingService` | Tạo thumbnail/biến thể ảnh |
| `MediaTranscodeWorker`, `MediaTranscodeService` | Transcode video HLS |
| `UploadSessionCleanupWorker` | Dọn session/part hết hạn |

## 12. Notification (`Ticketing.Notification`)

### 12.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `NotificationEntity`<br>`Domain/Entities/NotificationEntity.cs` | `Notifications` | Aggregate root thông báo | `NotificationService`, `GenericNotificationWorker` | `Create` (2 overload, id deterministic từ dedup key), `UpdateStatus`, `MarkAsRead`, `AddLog`, `IsExpired`, `HasSuccessfulLogForChannel`, `GetTitle/GetContent/GetImageUrl`; snapshot `Content`; `Logs`/`Attachments`; mặc định hết hạn +72h |
| `NotificationContent`<br>`Domain/Entities/NotificationContent.cs` | owned JSON trong `Notifications` | Nội dung theo kênh | `CreateForPush`, `CreateForEmail`, `CreateForSms`, `CreateForAllChannels`, `HasPushContent/HasEmailContent/HasSmsContent`, `Copy` | Push/Email/SMS; `Copy()` để tránh EF tracking trùng instance |
| `NotificationLog`<br>`Domain/Entities/NotificationLog.cs` | `NotificationLogs` | Log gửi theo kênh | `Create` | Unique `(NotificationId, Channel)` khi `Status = Success`; `Success/Failed/Skipped/InvalidToken` |
| `NotificationAttachment`<br>`Domain/Entities/NotificationAttachment.cs` | `NotificationAttachments` | File đính kèm | `Create`, `Restore`, `AssignNotificationId` | `FileName/FilePath/ContentType/FileSize` |
| `NotificationUser`<br>`Domain/Entities/NotificationUser.cs` | `NotificationUsers` | Mirror user từ Identity | `UpdateProfile` | Email/Phone/Username; tránh truy vấn xuyên module |
| `NotificationTemplate`<br>`Domain/Entities/NotificationTemplate.cs` | `NotificationTemplates` | Mẫu thông báo | `Create` (2 overload), `UpdateChannelConfig`, `SetActive`, `AddVersion`, `GetCurrentVersion` | `Scope = System / EventDefault / EventSpecific`; cờ Push/Email/SMS; `CurrentVersion`; unique theo scope + code |
| `NotificationTemplateVersion`<br>`Domain/Entities/NotificationTemplate.cs` | `NotificationTemplateVersions` | Nội dung template theo ngôn ngữ | `Create`, `RenderField` | `{{key}}`; Push/Email/SMS fields; `Language`; unique `(TemplateId, Version)` |
| `ScheduledNotification`<br>`Domain/Entities/ScheduledNotification.cs` | `ScheduledNotifications` | Thông báo lên lịch | `Create`, `TryClaim`, `MarkAsSent`, `RecordFailedAttempt`, `MarkAsFailed`, `HasRetriesLeft`, `NextAttemptAtUtc`, `TryGetOriginalRequest`, `Cancel`, `IsDue` | `Pending/Processing/Sent/Cancelled/Failed`; claim nguyên tử; backoff 1,2,4,8… tối đa 30 phút; snapshot nội dung; `RetryCount` được lưu trong `Data` (EF `Ignore` property) |
| `UserDeviceToken`<br>`Domain/Entities/UserDeviceToken.cs` | `UserDeviceTokens` | FCM token | `Create`, `UpdateLastUsed`, `Deactivate`, `Reactivate` | `DeviceType.Mobile/Web`; `IsActive`; unique `Token` |
| `UserNotificationPreference`<br>`Domain/Entities/UserNotificationPreference.cs` | `UserNotificationPreferences` | Opt-in theo loại | `Create`, `UpdatePreference`, `IsChannelEnabled` | App/Web/Email; SMS/InApp luôn bật; unique `(UserId, NotificationType)` |
| `NotificationDedupKey`<br>`Domain/Entities/NotificationDedupKey.cs` (static) | — | Id deterministic | `ToNotificationId` | SHA-256 → 16 byte đầu → Guid |
| Enums | — | Trạng thái/phân loại | `NotificationStatus`, `NotificationType`, `NotificationPriority`, `NotificationChannel`, `NotificationLogStatus`, `ScheduledNotificationStatus`, `DeviceType`, `NotificationTemplateScope` | Created/Sent/Failed/Skipped/Expired/Processing; Order/Payment/System/Promotion/Security; Low/Normal/High; FcmApp/FcmWeb/InApp/Email/Sms; Success/Failed/Skipped/InvalidToken; Pending/Sent/Cancelled/Failed/Processing; Mobile/Web; System/EventDefault/EventSpecific |

### 12.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `NotificationService` | Tạo notification, render template, dispatch đa kênh, idempotency |
| `TemplateService`, `TemplateRenderingService`, `NotificationTemplateResolver` | Quản lý template, chọn scope, render `{{key}}` |
| `UserPreferenceService`, `NotificationConfigService` | Đọc preference, bật/tắt kênh |
| `EmailService`, `FcmService`, `SmsService` | Gửi email/FCM/SMS (SMS có thể mô phỏng Telegram) |
| `GenericNotificationWorker` | Worker gửi notification |
| `ScheduledNotificationWorker` | Claim lịch, gửi, backoff/fail |
| Consumers booking/payment/identity | Phát sinh notification nghiệp vụ |

## 13. Identity (`Ticketing.Identity`)

Identity có **hai DbContext**:

- `IdentityDbContext` (schema `public`): user nghiệp vụ, session, organization, RBAC, audit, outbox.
- `AuthDbContext` (schema `auth`): ASP.NET Core Identity + OpenIddict.

### 13.1. Danh mục model

| Model (file) | Bảng | Vai trò | Chức năng chính | Lifecycle / invariant |
|---|---|---|---|---|
| `ApplicationUser`<br>`Infrastructure/Persistence/Auth/ApplicationUser.cs` | `auth.users` | User ASP.NET Core Identity | `LegacyKeycloakSubject`, `PasswordResetRequired` (default true), `CreatedAt/UpdatedAt` | Unique normalized email; unique legacy Keycloak subject |
| `ApplicationRole`<br>`Infrastructure/Persistence/Auth/ApplicationRole.cs` | `auth.roles` | Role ASP.NET Identity | — | Chuẩn Identity |
| `UserEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `users` | User nghiệp vụ (public) | `AccountService`, `UserAdminService`, `UserStatusService` | `ExternalSubject` unique; status active/locked/banned/disabled/pending; failed login count; lockout; `RowVersion` |
| `SessionEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `sessions` | Phiên BFF | `SessionService`, `SessionAuthenticationMiddleware` | `IdHash` unique; `AuthStrength`; token mã hóa; `CsrfTokenHash`; `ExpiresAt`, `RevokedAt`, `LastSeenAt`; `RowVersion` |
| `OrganizationEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `organizations` | Tổ chức multi-tenant | `OrganizationLifecycleService`, `AdminOrganizationsController` | `LegalName`, `DisplayName`, status, `Slug` unique, `Version` |
| `OrganizationMemberEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `organization_members` | Thành viên tổ chức | `OrganizationMembershipService` | Unique `(OrgId, UserId)`; status active/suspended/left; cascade |
| `RoleEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `roles` | Role RBAC | `RoleService` | `Scope = global/organization`; `IsSystem`; `PermissionVersion`; unique `Name` |
| `PermissionEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `permissions` | Permission | `PermissionService` | `Key` unique; `Module`; `Scope = global/organization/both` |
| `RolePermissionEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `role_permissions` | Gán permission cho role | `RoleService` | Composite key `(RoleId, PermissionId)`, cascade |
| `UserRoleEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `user_roles` | Gán role cho user | `UserRoleService` | Unique global `(UserId, RoleId)` khi `OrgId IS NULL`; unique org `(UserId, RoleId, OrgId)` khi có org |
| `UserPermissionEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `user_permissions` | Gán/deny quyền trực tiếp | `UserPermissionService` | `Effect = allow/deny`; unique tương tự user_roles |
| `AuditLogEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `audit_logs` | Audit trail identity | `AuditLogService`, `IdentityAuditLogWriter` | `ActorUserId`, `Action`, `TargetType/TargetId`, `MetadataJson`, IP/UA |
| `OutboxEventEntity`<br>`Infrastructure/Persistence/IdentityDbContext.cs` | `outbox_events` | Outbox của Identity | `OutboxWorker`, `RoutingOutboxPublisher` | `pending/published/failed`; retry count |
| OpenIddict entities<br>`Infrastructure/Persistence/Auth/AuthDbContext.cs` | `auth.openiddict_applications`, `auth.openiddict_authorizations`, `auth.openiddict_scopes`, `auth.openiddict_tokens` | OAuth/OIDC client, authorization, scope, token | OpenIddict server | Chuẩn OpenIddict |

### 13.2. Nơi enforce

| Nơi enforce | Trách nhiệm |
|---|---|
| `AccountService` | Đăng ký/đăng nhập/MFA/đổi mật khẩu; khóa tài khoản |
| `SessionService`, `SessionAuthenticationMiddleware` | Tạo/đọc/thu hồi session BFF; cookie + token mã hóa |
| `PermissionService`, `RoleService`, `UserRoleService`, `UserPermissionService` | RBAC global/org; allow/deny |
| `OrganizationMembershipService`, `OrganizationLifecycleService` | Thêm/xóa thành viên, trạng thái tổ chức |
| `AuthorizationDecisionService` | Quyết định quyền theo org/permission/MFA |
| `KeycloakUserImportService`, `KeycloakImportWorker` | Import user từ Keycloak; reset password |
| `IdentitySeeder`, `IdentityBootstrapWorker`, `BootstrapAdminService` | Seed role/permission/admin ban đầu |

## 14. Platform dùng chung (`Ticketing.Infrastructure`, `Ticketing.Core`)

| Model (file) | Vai trò | Chức năng chính | Ghi chú |
|---|---|---|---|
| `OutboxMessage` (record)<br>`Ticketing.Infrastructure/Outbox/OutboxRepository.cs` | Transactional outbox | `WriteAsync`, `ClaimPendingAsync`, `MarkPublished`, retry/quarantine | `AggregateType/AggregateId`, `EventType`, `PayloadJson`, `Attempts`, `NextAttemptAt`, `LeaseUntil`, `LastError`, `QuarantinedAt`, `CorrelationId` |
| `OutboxAdminAction` (record)<br>`Ticketing.Infrastructure/Outbox/OutboxRepository.cs` | Hành động admin trên outbox | Ghi nhận action | `MessageId`, `Action`, `Actor`, `Reason`, `At` |
| Inbox<br>`Ticketing.Infrastructure/Inbox/InboxRepository.cs` | Chống xử lý trùng consumer | `MarkProcessedAsync`, `IsProcessedAsync`, `TryClaimProcessingAsync`, `CompleteProcessingAsync` | Bảng `inbox_messages`, unique `(consumer, message_id)`, lease |
| `AuditLogEntry` / `AuditMetadata`<br>`Ticketing.Infrastructure/Auditing/AuditLogEntry.cs` | Audit dùng chung | Ghi audit | `PostgresAuditLogWriterBase` ghi vào `audit_logs` |
| `ApiResponse`<br>`Ticketing.Core/Models/Responses/ApiResponse.cs` | Response envelope | Trả response chuẩn | Core |
| `PagedResult`, `PagedRequest`, `PageRequest`<br>`Ticketing.Core/Models/Paging/` | Phân trang | Chuẩn hóa request/response | Core |
| `CurrencyCatalog`<br>`Ticketing.Core/Money/CurrencyCatalog.cs` | Danh mục tiền tệ | `DefaultCode`, `Supported`, `Find` | Dùng bởi Event/Order |
| `BusinessErrorCodes`, `BusinessErrorResource`<br>`Ticketing.Core/Resources/` | Mã lỗi nghiệp vụ | Tra cứu mã lỗi | Core |
| `GenericNotificationRequest`<br>`Ticketing.Infrastructure/RabbitMq/Messages/GenericNotificationRequest.cs` | Message RabbitMQ | Gửi yêu cầu notification | Infrastructure |

## 15. Tham chiếu chéo giữa module

Phần lớn là **Guid mềm**: không có FK constraint xuyên module, tính đúng đắn do handler/DB check trong module sở hữu bảo đảm.

| Nguồn | Trường | Đích | Ghi chú |
|---|---|---|---|
| Event | `VenueId` | Catalog.Venue | Cùng module |
| Event | `BannerMediaId`, `BannerMobileMediaId`, `OrganizerLogoMediaId` | Media.MediaAsset | Bắt buộc banner trước publish |
| Show | `MapVersionId` | MapDefinition.MapVersion | Offline show bắt buộc trước publish |
| TicketType | `SeatMapSectionId` | MapDefinition.Section | null = GA; có giá trị = Reserved |
| InventoryUnit | `SeatDefinitionId` | MapDefinition.SeatDefinition | Snapshot lúc provision |
| InventoryUnit | `TicketTypeId` | Catalog.TicketType | Snapshot |
| HoldItem | `InventoryUnitId` hoặc `BucketId` | Inventory | Chỉ một trong hai |
| OrderItem | `TicketTypeId` | Catalog.TicketType | Snapshot giá/tên |
| OrderItemSeatAllocation | `InventoryUnitId` | Inventory.InventoryUnit | Unique |
| PaymentAttempt | `OrderId` | Booking.Order | Không FK xuyên module |
| Ticket | `OrderItemId`, `ShowId`, `InventoryUnitId` | Booking/Catalog/Inventory | `OrderItemId` có FK shadow qua `OrderItemLink` |
| CheckIn | `TicketId`, `ShowId`, `GateId` | Ticketing/Catalog/Admission | FK composite `(GateId, ShowId)` |
| CheckInAssignment | `StaffUserId`, `ShowId`, `GateId` | Identity/Catalog/Admission | FK composite `(GateId, ShowId)` |
| NotificationUser | `Id` | Identity.User | Mirror |
| MediaAsset | `OwnerModule` + `OwnerEntityId` | Mọi module | Liên kết lỏng có kiểm soát |

## 16. Model → nơi enforce

| Model | Nơi enforce chính |
|---|---|
| `Event`, `Show`, `TicketType` | `CreateEventCommandHandler`, `UpdateEventCommandHandler`, `SubmitEventCommandHandler`, `ReviewEventCommandHandler`, `ShowStatusWorker` |
| `Venue` | `CreateVenueCommandHandler`, `UpdateVenueCommandHandler`, `VenueQueries` |
| `Hold`, `HoldItem` | `CreateHoldHandler`, `CancelHoldHandler` |
| `Order`, `OrderItem` | `CreateOrderHandler`, `OrderExpiryWorker`, `BookingQueries` |
| `OrderItemSeatAllocation` | `CreateOrderHandler`, `OrderSeatAllocationReader` |
| `IdempotencyRecord` | `BookingIdempotencyStore`, `BookingIdempotencyCleanupWorker` |
| `InventoryUnit`, `InventoryBucket` | `InventoryProvisioningService`, `InventoryReservationService` |
| `InventoryBucketHold` | `GaHoldExpiryWorker`, `InventoryReservationService` |
| `MapVersion`, `Section`, `Row`, `SeatDefinition` | `VenueMapService`, `MapDefinitionReader`, `DbSeatMapReader` |
| `Ticket` | `TicketIssuer`, `TicketRevoker`, `PaidOrderTicketReconciliationWorker` |
| `TicketQrIssueAudit` | `TicketQrQueries`, `TicketIssuer` |
| `TicketIssuanceFailure` | `PaidOrderTicketReconciliationWorker` |
| `PaymentAttempt`, `PaymentProviderEvent` | `PaymentSettlementService`, `VnpayAdapter`, `PayPalAdapter` |
| `PaymentException` | `PaymentReconciliationWorker`, `PaymentCancellationRefundConsumer` |
| `Gate`, `CheckInAssignment` | `GateStore`, `CheckInAssignmentStore`, `CheckInAuthorizationService` |
| `CheckIn`, `ScanAttempt` | `CheckInService`, `ScanAttemptAuditService` |
| `CheckInIdempotencyRecord` | `CheckInIdempotencyStore`, `IdempotencyRetentionService` |
| `Offline*` | `OfflineCheckInServices` |
| `MediaAsset`, `MediaVariant` | `MediaService`, `ImageProcessingService`, `MediaTranscodeService` |
| `MediaUploadSession`, `MediaUploadPart` | `UploadStrategyResolver`, `LocalStorageProvider`, `MinioStorageProvider` |
| `NotificationEntity`, `NotificationContent` | `NotificationService`, `GenericNotificationWorker` |
| `NotificationTemplate`, `NotificationTemplateVersion` | `TemplateService`, `TemplateRenderingService`, `NotificationTemplateResolver` |
| `ScheduledNotification` | `ScheduledNotificationWorker` |
| `UserDeviceToken`, `UserNotificationPreference` | `DeviceTokensController`, `PreferencesController`, `UserPreferenceService` |
| `ApplicationUser`, `ApplicationRole` | `AccountService`, `UserAdminService` |
| `UserEntity`, `SessionEntity` | `AccountService`, `SessionService` |
| `OrganizationEntity`, `OrganizationMemberEntity` | `OrganizationLifecycleService`, `OrganizationMembershipService` |
| `RoleEntity`, `PermissionEntity`, `UserRoleEntity`, `UserPermissionEntity` | `RoleService`, `PermissionService`, `UserRoleService`, `UserPermissionService` |
| `OutboxMessage` | `OutboxWorker`, `RoutingOutboxPublisher`, `OutboxController` |

## 17. Giới hạn và điểm cần lưu ý

1. **Model an-emic**: Booking, Inventory, Ticketing, Payment, MapDefinition phần lớn chỉ có property; hành vi nằm ở handler/service/worker. Đừng suy ra invariant chỉ từ class.
2. **Shadow entity**: `OrderItemLink` (Ticketing) và `TicketPrincipal` (Admission) chỉ để sinh FK thật; không có bảng riêng và bị `ExcludeFromMigrations`.
3. **Dữ liệu cũ nullable**: các trường nullable trong `Order` (buyer/consent) là “chưa ghi nhận”, không phải “false/rỗng”; CHECK constraint chỉ áp cho dòng mới.
4. **Không có `CheckedIn` trong `TicketStatus`**: trạng thái đã check-in do Admission (`CheckIn`) sở hữu.
5. **Capacity immutable sau publish**: `TicketType.SetCapacityBeforePublish` chỉ dùng trước publish; handler kiểm trạng thái event.
6. **Provider approval URL là bí mật của buyer**: chỉ chủ attempt đọc lại qua endpoint owner-scoped; không log.
7. **Notification retry count**: `ScheduledNotification.RetryCount` là property tính từ `Data`, EF `Ignore` — không có cột riêng.
8. **Notification template scope**: `EventSpecific` bị tắt sẽ không rơi xuống `EventDefault`.
9. **Two Identity contexts**: `IdentityDbContext` (public) và `AuthDbContext` (auth) là hai schema/casting khác nhau; không gộp chung.
10. **Tài liệu theo snapshot**: model/migration có thể thay đổi sau commit `b74d50f`; cập nhật lại khi có migration mới.