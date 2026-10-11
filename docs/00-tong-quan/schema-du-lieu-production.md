# Schema dữ liệu production

> Nguồn: EF Core model snapshots trong `production/` tại snapshot audit. Đây là schema do model hiện tại mô tả, không phải xác nhận migration đã được áp dụng trên bất kỳ database đang chạy nào. Kiểu/cột, PK, index, check và FK được giữ theo snapshot; bảng đề xuất cho Payment/Ticketing/Admission nằm trong [hợp đồng chung](hop-dong-chung.md) và chưa được trình bày như schema hiện hữu.

## Booking

<a id="table-holds"></a>
### holds

Entity `Hold`; nguồn [BookingDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/BookingDbContextModelSnapshot.cs). PK: `Id`. Index: `ExpiresAt PARTIAL`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ActorId | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| ExpiresAt | timestamp with time zone | Có | — |
| IdempotencyKey | character varying(255) | Không | max 255 |
| ShowId | uuid | Có | — |
| Status | character varying(32) | Có | max 32 |

<a id="table-hold_items"></a>
### hold_items

Entity `HoldItem`; nguồn [BookingDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/BookingDbContextModelSnapshot.cs). PK: `Id`. Index: `HoldId, BucketId UNIQUE PARTIAL`. Check: `chk_hold_item_target`. FK: `HoldId → Hold ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| BucketId | uuid | Không | — |
| HoldId | uuid | Có | — |
| InventoryUnitId | uuid | Không | — |
| Quantity | integer | Có | — |

<a id="table-booking_idempotency_records"></a>
### booking_idempotency_records

Entity `IdempotencyRecord`; nguồn [BookingDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/BookingDbContextModelSnapshot.cs). PK: `Id`. Index: `Scope, ActorId, KeyHash UNIQUE`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ActorId | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| ExpiresAt | timestamp with time zone | Có | — |
| KeyHash | character varying(64) | Có | max 64 |
| RequestFingerprint | character varying(128) | Có | max 128 |
| ResourceId | uuid | Không | — |
| ResponseStatus | integer | Không | — |
| Scope | character varying(100) | Có | max 100 |
| Status | character varying(32) | Có | max 32 |

<a id="table-orders"></a>
### orders

Entity `Order`; nguồn [BookingDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/BookingDbContextModelSnapshot.cs). PK: `Id`. Index: `HoldId UNIQUE`. Check: không khai báo. FK: `HoldId → Hold ON DELETE RESTRICT`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ActorId | uuid | Có | — |
| AmountMinor | bigint | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| Currency | character varying(10) | Có | max 10; default "VND" |
| ExpiresAt | timestamp with time zone | Có | — |
| HoldId | uuid | Có | — |
| PaidAt | timestamp with time zone | Không | — |
| Status | character varying(32) | Có | max 32 |

<a id="table-order_items"></a>
### order_items

Entity `OrderItem`; nguồn [BookingDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/BookingDbContextModelSnapshot.cs). PK: `Id`. Index: `OrderId`. Check: không khai báo. FK: `OrderId → Order ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| OrderId | uuid | Có | — |
| Quantity | integer | Có | — |
| TicketTypeId | uuid | Có | — |
| UnitPriceMinor | bigint | Có | — |

## Catalog

<a id="table-events"></a>
### events

Entity `Event`; nguồn [CatalogDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/CatalogDbContextModelSnapshot.cs). PK: `Id`. Index: `OrganizerId`, `Status, StartAt`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ApprovedAt | timestamp with time zone | Không | — |
| BankAccountHolder | character varying(300) | Không | max 300 |
| BankAccountNumber | character varying(100) | Không | max 100 |
| BankBranch | character varying(300) | Không | max 300 |
| BankName | character varying(200) | Không | max 200 |
| BannerMediaId | uuid | Không | — |
| BannerMobileMediaId | uuid | Không | — |
| CancelReason | character varying(1000) | Không | max 1000 |
| Category | character varying(100) | Không | max 100 |
| CreatedAt | timestamp with time zone | Có | — |
| Currency | character varying(10) | Có | max 10, default 'VND' |
| DeliveryMode | character varying(32) | Không | max 32 |
| Description | character varying(4000) | Không | max 4000 |
| EndAt | timestamp with time zone | Có | — |
| Mode | character varying(32) | Có | max 32 |
| OrganizerId | uuid | Có | — |
| OrganizerInfo | character varying(1000) | Không | max 1000 |
| OrganizerLogoMediaId | uuid | Không | — |
| OrganizerName | character varying(300) | Không | max 300 |
| RefundPolicy | character varying(32) | Không | max 32 |
| SeoKeywords | character varying(500) | Không | max 500 |
| StartAt | timestamp with time zone | Có | — |
| Status | character varying(32) | Có | max 32 |
| SupportContactName | character varying(300) | Không | max 300 |
| SupportContactPhone | character varying(50) | Không | max 50 |
| Title | character varying(300) | Có | max 300 |
| UpdatedAt | timestamp with time zone | Có | — |
| VenueId | uuid | Không | — |

<a id="table-shows"></a>
### shows

Entity `Show`; nguồn [CatalogDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/CatalogDbContextModelSnapshot.cs). PK: `Id`. Index: `EventId`, `EventId, StartAt`. Check: không khai báo. FK: `EventId → Event ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| EndAt | timestamp with time zone | Có | — |
| EventId | uuid | Có | — |
| StartAt | timestamp with time zone | Có | — |
| Status | character varying(32) | Có | max 32 |
| UpdatedAt | timestamp with time zone | Có | — |

<a id="table-ticket_types"></a>
### ticket_types

Entity `TicketType`; nguồn [CatalogDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/CatalogDbContextModelSnapshot.cs). PK: `Id`. Index: `SeatMapSectionId`, `ShowId`. Check: không khai báo. FK: `ShowId → Show ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Capacity | integer | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| Description | character varying(1000) | Không | max 1000 |
| ImageMediaId | uuid | Không | — |
| MaxPerOrder | integer | Có | — |
| MinPerOrder | integer | Có | — |
| Name | character varying(200) | Có | max 200 |
| Price | numeric(18,2) | Có | — |
| SaleEndAt | timestamp with time zone | Có | — |
| SaleStartAt | timestamp with time zone | Có | — |
| SeatMapSectionId | uuid | Không | — |
| ShowId | uuid | Có | — |
| Status | character varying(32) | Có | max 32 |
| UpdatedAt | timestamp with time zone | Có | — |

<a id="table-venues"></a>
### venues

Entity `Venue`; nguồn [CatalogDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/CatalogDbContextModelSnapshot.cs). PK: `Id`. Index: `OrganizerId`. Check: không khai báo. FK: event/venue và quan hệ liên module dùng ID mềm; owner scope được kiểm tra ở application layer.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| OrganizerId | uuid | Không | owner scope; backfill từ event ownership khi có thể |
| AddressDetail | character varying(500) | Không | max 500 |
| CreatedAt | timestamp with time zone | Có | — |
| District | character varying(100) | Không | max 100 |
| Name | character varying(300) | Có | max 300 |
| Province | character varying(100) | Không | max 100 |
| UpdatedAt | timestamp with time zone | Có | — |
| Ward | character varying(100) | Không | max 100 |

## Identity

<a id="table-audit_logs"></a>
### audit_logs

Entity `AuditLogEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `ActorUserId`, `CreatedAt`. Check: không khai báo. FK: `ActorUserId → UserEntity`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Action | text | Có | — |
| ActorUserId | uuid | Không | — |
| CreatedAt | timestamp with time zone | Có | — |
| IpAddress | text | Không | — |
| MetadataJson | text | Không | — |
| TargetId | text | Không | — |
| TargetType | text | Không | — |
| UserAgent | text | Không | — |

<a id="table-organizations"></a>
### organizations

Entity `OrganizationEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `Slug UNIQUE PARTIAL`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| DisplayName | text | Có | — |
| LegalName | text | Có | — |
| Slug | text | Không | — |
| Status | text | Có | default "active" |
| UpdatedAt | timestamp with time zone | Có | — |
| Version | integer | Có | default 1 |

<a id="table-organization_members"></a>
### organization_members

Entity `OrganizationMemberEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `UserId`, `OrgId, UserId UNIQUE`. Check: `organization_members_status_chk`. FK: `OrgId → OrganizationEntity ON DELETE CASCADE`, `UserId → UserEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| JoinedAt | timestamp with time zone | Có | — |
| OrgId | uuid | Có | — |
| RowVersion | integer | Có | default 1 |
| Status | text | Có | default "active" |
| UpdatedAt | timestamp with time zone | Có | — |
| UserId | uuid | Có | — |

<a id="table-outbox_events"></a>
### outbox_events

Entity `OutboxEventEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `Status, CreatedAt`. Check: `outbox_events_status_chk`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| EventType | text | Có | — |
| PayloadJson | text | Có | — |
| PublishedAt | timestamp with time zone | Không | — |
| RetryCount | integer | Có | default 0 |
| Status | text | Có | default "pending" |

<a id="table-permissions"></a>
### permissions

Entity `PermissionEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `Key UNIQUE`, `Module`. Check: `permissions_scope_chk`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| Description | text | Không | — |
| Key | text | Có | — |
| Module | text | Có | — |
| Scope | text | Có | default "both" |
| UpdatedAt | timestamp with time zone | Có | — |

<a id="table-roles"></a>
### roles

Entity `RoleEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `Name UNIQUE`, `Scope`. Check: `roles_scope_chk`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| Description | text | Không | — |
| IsSystem | boolean | Có | default false |
| Name | text | Có | — |
| PermissionVersion | integer | Có | default 1 |
| RowVersion | integer | Có | default 1 |
| Scope | text | Có | default "global" |
| UpdatedAt | timestamp with time zone | Có | — |

<a id="table-role_permissions"></a>
### role_permissions

Entity `RolePermissionEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `RoleId, PermissionId`. Index: `PermissionId`. Check: không khai báo. FK: `PermissionId → PermissionEntity ON DELETE CASCADE`, `RoleId → RoleEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| RoleId | uuid | Có | — |
| PermissionId | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |

<a id="table-sessions"></a>
### sessions

Entity `SessionEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `ExpiresAt PARTIAL`, `IdHash UNIQUE`, `UserId PARTIAL`. Check: `sessions_owner_chk`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| AccessTokenEncrypted | text | Không | — |
| AuthStrength | text | Có | default "oidc" |
| CreatedAt | timestamp with time zone | Có | — |
| CsrfTokenHash | text | Không | — |
| ExpiresAt | timestamp with time zone | Có | — |
| ExternalSubject | text | Không | — |
| GuestId | uuid | Không | — |
| IdHash | text | Có | — |
| IdTokenEncrypted | text | Không | — |
| LastSeenAt | timestamp with time zone | Có | — |
| RefreshTokenEncrypted | text | Không | — |
| RevokedAt | timestamp with time zone | Không | — |
| RowVersion | integer | Có | default 1 |
| UserId | uuid | Không | — |

<a id="table-users"></a>
### users

Entity `UserEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `ExternalSubject UNIQUE`. Check: `users_status_chk`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| BanReason | text | Không | — |
| CreatedAt | timestamp with time zone | Có | — |
| DisplayName | text | Không | — |
| Email | text | Không | — |
| ExternalSubject | text | Có | — |
| FailedLoginCount | integer | Có | default 0 |
| LastFailedLoginAt | timestamp with time zone | Không | — |
| LastLoginAt | timestamp with time zone | Không | — |
| LockReason | text | Không | — |
| LockedUntil | timestamp with time zone | Không | — |
| RowVersion | integer | Có | default 1 |
| SecurityStamp | text | Không | — |
| Status | text | Có | default "active" |
| UpdatedAt | timestamp with time zone | Có | — |

<a id="table-user_permissions"></a>
### user_permissions

Entity `UserPermissionEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `OrgId`, `PermissionId`, `UserId, PermissionId UNIQUE PARTIAL`, `UserId, PermissionId, OrgId UNIQUE PARTIAL`. Check: `user_permissions_effect_chk`. FK: `OrgId → OrganizationEntity ON DELETE RESTRICT`, `PermissionId → PermissionEntity ON DELETE CASCADE`, `UserId → UserEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| AssignedAt | timestamp with time zone | Có | — |
| AssignedBy | uuid | Không | — |
| Effect | text | Có | default "allow" |
| OrgId | uuid | Không | — |
| PermissionId | uuid | Có | — |
| RowVersion | integer | Có | default 1 |
| UserId | uuid | Có | — |

<a id="table-user_roles"></a>
### user_roles

Entity `UserRoleEntity`; nguồn [IdentityDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/IdentityDbContextModelSnapshot.cs). PK: `Id`. Index: `OrgId`, `RoleId`, `UserId, RoleId UNIQUE PARTIAL`, `UserId, RoleId, OrgId UNIQUE PARTIAL`. Check: không khai báo. FK: `OrgId → OrganizationEntity ON DELETE RESTRICT`, `RoleId → RoleEntity ON DELETE CASCADE`, `UserId → UserEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| AssignedAt | timestamp with time zone | Có | — |
| AssignedBy | uuid | Không | — |
| OrgId | uuid | Không | — |
| RoleId | uuid | Có | — |
| RowVersion | integer | Có | default 1 |
| UserId | uuid | Có | — |

## Inventory

<a id="table-inventory_buckets"></a>
### inventory_buckets

Entity `InventoryBucket`; nguồn [InventoryDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/Migrations/InventoryDbContextModelSnapshot.cs). PK: `Id`. Index: `TicketTypeId UNIQUE`. Check: `chk_bucket_capacity`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| HeldQuantity | integer | Có | — |
| SellableCapacity | integer | Có | — |
| ShowId | uuid | Có | — |
| SoldQuantity | integer | Có | — |
| TicketTypeId | uuid | Có | — |

<a id="table-inventory_bucket_holds"></a>
### inventory_bucket_holds

Entity `InventoryBucketHold`; nguồn [InventoryDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/Migrations/InventoryDbContextModelSnapshot.cs). PK: `Id`. Index: `BucketId PARTIAL`, `ExpiresAt PARTIAL`, `HoldId, BucketId UNIQUE PARTIAL`. Check: `chk_bucket_hold_quantity`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| BucketId | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| ExpiresAt | timestamp with time zone | Có | — |
| HoldId | uuid | Có | — |
| Quantity | integer | Có | — |
| Released | boolean | Có | — |

<a id="table-inventory_units"></a>
### inventory_units

Entity `InventoryUnit`; nguồn [InventoryDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Infrastructure/Persistence/Migrations/InventoryDbContextModelSnapshot.cs). PK: `Id`. Index: `HoldExpiresAt PARTIAL`, `ShowId, SeatDefinitionId UNIQUE`, `ShowId, Status`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ActiveHoldId | uuid | Không | — |
| HoldExpiresAt | timestamp with time zone | Không | — |
| RowLabel | character varying(50) | Có | max 50 |
| SeatDefinitionId | uuid | Có | — |
| SeatNumber | character varying(50) | Có | max 50 |
| ShowId | uuid | Có | — |
| SoldAt | timestamp with time zone | Không | — |
| Status | character varying(32) | Có | max 32 |
| TicketTypeId | uuid | Có | — |
| Version | bigint | Có | — |

## MapDefinition

<a id="table-map_rows"></a>
### map_rows

Entity `Row`; nguồn [MapDefinitionDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/MapDefinitionDbContextModelSnapshot.cs). PK: `Id`. Index: `SectionId, RowLabel UNIQUE`. Check: không khai báo. FK: `SectionId → Section ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| DisplayOrder | integer | Có | — |
| RowLabel | character varying(50) | Có | max 50 |
| SectionId | uuid | Có | — |

<a id="table-map_seat_definitions"></a>
### map_seat_definitions

Entity `SeatDefinition`; nguồn [MapDefinitionDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/MapDefinitionDbContextModelSnapshot.cs). PK: `Id`. Index: `IsActive PARTIAL`, `RowId, SeatNumber UNIQUE`. Check: không khai báo. FK: `RowId → Row ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| IsActive | boolean | Có | — |
| PositionX | numeric(18,4) | Không | — |
| PositionY | numeric(18,4) | Không | — |
| RowId | uuid | Có | — |
| SeatNumber | character varying(50) | Có | max 50 |

<a id="table-map_sections"></a>
### map_sections

Entity `Section`; nguồn [MapDefinitionDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/MapDefinitionDbContextModelSnapshot.cs). PK: `Id`. Index: `CatalogVenueId`. Check: `chk_section_type_capacity`. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CatalogVenueId | uuid | Có | — |
| Color | character varying(32) | Không | max 32 |
| GaCapacity | integer | Không | — |
| Name | character varying(200) | Có | max 200 |
| PolygonPointsJson | jsonb | Không | — |
| Type | character varying(32) | Có | max 32 |

<a id="table-map_venue_images"></a>
### map_venue_images

Entity `VenueMapImage`; nguồn [MapDefinitionDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/MapDefinitionDbContextModelSnapshot.cs). PK: `Id`. Index: `CatalogVenueId`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CatalogVenueId | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| MapImageUrl | character varying(1000) | Có | max 1000 |
| Rotation | integer | Có | — |

## Media

<a id="table-media_assets"></a>
### media_assets

Entity `MediaAsset`; nguồn [MediaDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/MediaDbContextModelSnapshot.cs). PK: `Id`. Index: `Status`, `OwnerModule, OwnerEntityId`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Checksum | character varying(64) | Không | max 64 |
| ContentType | character varying(128) | Có | max 128 |
| CreatedAt | timestamp with time zone | Có | — |
| CreatedBy | uuid | Không | — |
| DeletedAt | timestamp with time zone | Không | — |
| FileName | character varying(512) | Có | max 512 |
| Kind | character varying(32) | Có | max 32 |
| OwnerEntityId | uuid | Không | — |
| OwnerModule | character varying(64) | Có | max 64 |
| SizeBytes | bigint | Có | — |
| Status | character varying(32) | Có | max 32 |
| StorageKey | character varying(1024) | Có | max 1024 |
| StorageProvider | character varying(32) | Có | max 32 |
| Visibility | character varying(16) | Không | max 16 |

<a id="table-media_upload_parts"></a>
### media_upload_parts

Entity `MediaUploadPart`; nguồn [MediaDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/MediaDbContextModelSnapshot.cs). PK: `Id`. Index: `UploadSessionId, PartNumber UNIQUE`. Check: không khai báo. FK: `UploadSessionId → MediaUploadSession ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ETag | character varying(128) | Không | max 128 |
| PartNumber | integer | Có | — |
| SizeBytes | bigint | Có | — |
| UploadSessionId | uuid | Có | — |
| UploadedAt | timestamp with time zone | Có | — |

<a id="table-media_upload_sessions"></a>
### media_upload_sessions

Entity `MediaUploadSession`; nguồn [MediaDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/MediaDbContextModelSnapshot.cs). PK: `Id`. Index: không khai báo thêm. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ChunkSizeBytes | bigint | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| ExpiresAt | timestamp with time zone | Có | — |
| MediaAssetId | uuid | Có | — |
| Status | character varying(32) | Có | max 32 |
| TotalParts | integer | Có | — |
| UploadId | character varying(1024) | Có | max 1024 |

<a id="table-media_variants"></a>
### media_variants

Entity `MediaVariant`; nguồn [MediaDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Media/Infrastructure/Persistence/Migrations/MediaDbContextModelSnapshot.cs). PK: `Id`. Index: `MediaAssetId`. Check: không khai báo. FK: `MediaAssetId → MediaAsset ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Height | integer | Không | — |
| MediaAssetId | uuid | Có | — |
| SizeBytes | bigint | Có | — |
| StorageKey | character varying(1024) | Có | max 1024 |
| VariantType | character varying(48) | Có | max 48 |
| Width | integer | Không | — |

## Notification

<a id="table-notificationattachments"></a>
### NotificationAttachments

Entity `NotificationAttachment`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `NotificationId`. Check: không khai báo. FK: `NotificationId → NotificationEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ContentType | character varying(100) | Có | max 100 |
| CreatedAt | timestamp with time zone | Có | — |
| FileName | character varying(255) | Có | max 255 |
| FilePath | character varying(1000) | Có | max 1000 |
| FileSize | bigint | Có | — |
| NotificationId | uuid | Có | — |

<a id="table-notifications"></a>
### Notifications

Entity `NotificationEntity`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `CreatedAt`, `ExpiredAt`, `Status`, `TemplateId`, `UserId`, `UserId, IsRead`. Check: không khai báo. FK: `TemplateId → NotificationTemplate ON DELETE RESTRICT`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| ActionCode | character varying(100) | Không | max 100 |
| CreatedAt | timestamp with time zone | Có | — |
| Data | jsonb | Có | — |
| ExpiredAt | timestamp with time zone | Không | — |
| IsRead | boolean | Có | — |
| Payload | jsonb | Có | — |
| Priority | text | Có | — |
| ReadAt | timestamp with time zone | Không | — |
| Status | text | Có | — |
| TemplateId | uuid | Không | — |
| Type | text | Có | — |
| UpdatedAt | timestamp with time zone | Không | — |
| UserId | uuid | Có | — |

<a id="table-notificationlogs"></a>
### NotificationLogs

Entity `NotificationLog`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `CreatedAt`, `NotificationId`, `Status`, `NotificationId, Channel UNIQUE PARTIAL`. Check: không khai báo. FK: `NotificationId → NotificationEntity ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Channel | text | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| ErrorMessage | character varying(2000) | Không | max 2000 |
| NotificationId | uuid | Có | — |
| RequestPayload | jsonb | Không | — |
| ResponsePayload | jsonb | Không | — |
| RetryCount | integer | Có | — |
| Status | text | Có | — |

<a id="table-notificationtemplates"></a>
### NotificationTemplates

Entity `NotificationTemplate`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `Code UNIQUE`, `IsActive`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Code | character varying(100) | Có | max 100 |
| CreatedAt | timestamp with time zone | Có | — |
| CurrentVersion | integer | Có | — |
| IsActive | boolean | Có | — |
| IsEmailEnabled | boolean | Có | — |
| IsPushEnabled | boolean | Có | — |
| IsSmsEnabled | boolean | Có | — |
| Name | character varying(200) | Có | max 200 |
| UpdatedAt | timestamp with time zone | Không | — |

<a id="table-notificationtemplateversions"></a>
### NotificationTemplateVersions

Entity `NotificationTemplateVersion`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `TemplateId, Version UNIQUE`. Check: không khai báo. FK: `TemplateId → NotificationTemplate ON DELETE CASCADE`.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| EmailHtmlContent | text | Có | — |
| EmailInlineImageUrl | character varying(1000) | Có | max 1000 |
| EmailSubject | character varying(500) | Có | max 500 |
| Language | character varying(10) | Có | max 10 |
| PushContent | character varying(2000) | Có | max 2000 |
| PushImageUrl | character varying(1000) | Có | max 1000 |
| PushTitle | character varying(500) | Có | max 500 |
| SmsTextContent | character varying(500) | Có | max 500 |
| TemplateId | uuid | Có | — |
| Variables | jsonb | Có | — |
| Version | integer | Có | — |

<a id="table-notificationusers"></a>
### NotificationUsers

Entity `NotificationUser`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `Email`, `PhoneNumber`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| Email | character varying(255) | Không | max 255 |
| PhoneNumber | character varying(30) | Không | max 30 |
| Username | character varying(100) | Không | max 100 |

<a id="table-schedulednotifications"></a>
### ScheduledNotifications

Entity `ScheduledNotification`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `Status`, `UserId`, `ScheduledAt, Status`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CancelledAt | timestamp with time zone | Không | — |
| CreatedAt | timestamp with time zone | Có | — |
| Data | jsonb | Có | — |
| MaxRetries | integer | Có | default 3 |
| RetryConfig | text | Có | — |
| ScheduledAt | timestamp with time zone | Có | — |
| SentAt | timestamp with time zone | Không | — |
| Status | text | Có | — |
| TemplateId | uuid | Có | — |
| Timezone | character varying(50) | Có | max 50; default "UTC" |
| Type | text | Có | — |
| UpdatedAt | timestamp with time zone | Không | — |
| UserId | uuid | Có | — |

<a id="table-userdevicetokens"></a>
### UserDeviceTokens

Entity `UserDeviceToken`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `LastUsedAt`, `Token UNIQUE`, `UserId`, `UserId, IsActive`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| AppVersion | character varying(50) | Có | max 50 |
| CreatedAt | timestamp with time zone | Có | — |
| DeviceType | text | Có | — |
| IsActive | boolean | Có | — |
| LastUsedAt | timestamp with time zone | Có | — |
| Platform | character varying(50) | Có | max 50 |
| Token | character varying(500) | Có | max 500 |
| UpdatedAt | timestamp with time zone | Không | — |
| UserId | uuid | Có | — |

<a id="table-usernotificationpreferences"></a>
### UserNotificationPreferences

Entity `UserNotificationPreference`; nguồn [NotificationDbContextModelSnapshot.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Notification/Infrastructure/Persistence/Migrations/NotificationDbContextModelSnapshot.cs). PK: `Id`. Index: `UserId, NotificationType UNIQUE`. Check: không khai báo. FK: không nhận diện FK trong snapshot hoặc quan hệ liên module dùng ID mềm.

| Cột | Kiểu DB | Bắt buộc | Giới hạn/default |
|---|---|---|---|
| Id | uuid | Có | — |
| CreatedAt | timestamp with time zone | Có | — |
| CustomSettings | jsonb | Có | — |
| EnableApp | boolean | Có | — |
| EnableEmail | boolean | Có | — |
| EnableWeb | boolean | Có | — |
| NotificationType | text | Có | — |
| UpdatedAt | timestamp with time zone | Không | — |
| UserId | uuid | Có | — |

