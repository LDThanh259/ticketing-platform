# Đặc tả backend — Nhóm 08: Quản lý và duyệt sự kiện

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 08 — Quản lý và duyệt sự kiện](uc-08-1-quan-ly-su-kien.png)

*Nguồn: trang `08.1 · Quản lý và duyệt sự kiện` trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC08-05 — Tạo sự kiện nháp

### 1. Tóm tắt chức năng

Use case cho phép Ban tổ chức tạo mới một sự kiện ở trạng thái `Draft` thuộc tổ chức của chính mình. Actor là người dùng đã đăng nhập, có quyền `catalog.events.create`, và phải có ngữ cảnh tổ chức trong request. Hệ thống ghi một bản ghi `events` với `Status = Draft`, kèm các trường cấu hình (hạng vé, thanh toán, liên hệ, ngân hàng) và bắt buộc có banner. Thao tác có kiểm tra idempotency theo `ClientId`: nếu client gửi lại đúng khoá của một sự kiện đã tạo, hệ thống trả về sự kiện cũ thay vì tạo bản trùng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC08-05 |
| Tên | Tạo sự kiện nháp |
| Mô tả | Ban tổ chức khởi tạo một sự kiện mới ở trạng thái `Draft`, gắn banner và thông tin tổ chức, để tiếp tục bước tạo suất diễn và hạng vé. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập; có `catalog.events.create`; ngữ cảnh tổ chức đọc được từ request; media banner tồn tại và thuộc phạm vi tổ chức. |
| Hậu điều kiện | Một bản ghi `events` mới với `Status = Draft` được lưu; quan hệ sở hữu media (`Catalog`, `OwnerEntityId`) được gắn cho từng media; nếu `ClientId` trùng thì trả lại sự kiện đã có và không tạo thêm. |
| Luồng chính | 1. Client gửi `POST /api/catalog/events` kèm `ClientId`, `Title`, `Mode`, `BannerMediaId`, `Currency`, `StartAt`, `EndAt`, `VenueId` (nếu offline).<br>2. Controller đọc `userId`; thiếu thì trả 401.<br>3. Controller đọc `organizationId` từ ngữ cảnh tổ chức; thiếu thì trả 403.<br>4. Handler kiểm tra `OrganizationId` khác rỗng, phân giải `Currency` (rỗng = `USD`), chuẩn hoá danh sách slug danh mục.<br>5. Nếu `ClientId` đã tồn tại: kiểm tra chủ sở hữu, kiểm tra lại media, gắn lại quan hệ sở hữu rồi trả về sự kiện cũ.<br>6. Kiểm tra banner tồn tại qua `IMediaReader.ExistsImageAsync("Catalog", OrganizerId, OrganizationId)`.<br>7. Gọi `Event.Create(...)`; lỗi miền chuyển thành `ValidationError`.<br>8. `ICatalogRepository.AddEventAsync` ghi bản ghi mới.<br>9. Gắn `OwnerEntityId` cho từng media (banner, banner mobile, logo).<br>10. Trả `200 OK` kèm `EventDto`. |
| Luồng thay thế | A1. `ClientId` đã tồn tại và cùng chủ sở hữu: trả lại sự kiện hiện có, đồng thời gắn lại quan hệ media (phục hồi trường hợp mất response sau khi commit).<br>A2. `CategorySlugs` trùng lặp hoặc sai định dạng: từ chối với `ValidationError`.<br>A3. `Currency` không phải mã hợp lệ: từ chối bằng mã lỗi riêng của `EventCurrencyPolicy`. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Không có ngữ cảnh tổ chức hoặc `OrganizationId` rỗng → 403 `Forbidden`.<br>E3. `ClientId` đã thuộc tổ chức/người khác → 409 `EventNotEditable`.<br>E4. Banner không tồn tại, chưa sẵn sàng hoặc không thuộc phạm vi → 409 `EventNotEditable`.<br>E5. Dữ liệu không hợp lệ (thiếu tiêu đề, thời gian, `Mode`) → 400 `ValidationError`. |
| Quy tắc nghiệp vụ | R1. Sự kiện luôn được tạo ở `Draft`, không thể tạo trực tiếp ở trạng thái đã công bố.<br>R2. Banner là bắt buộc; media phải sẵn sàng và thuộc phạm vi tổ chức.<br>R3. `ClientId` đóng vai trò khoá idempotency và cũng là `Id` của thực thể.<br>R4. `Currency` mặc định là `USD` khi client không gửi.<br>R5. Mọi thay đổi phải nằm trong phạm vi tổ chức; không có quyền ghi chéo tổ chức.<br>R6. Danh sách slug danh mục không được trùng sau khi chuẩn hoá. |
| Yêu cầu phi chức năng | P1. Truy vấn ghi phải nằm trong transaction do repository quản lý.<br>P2. Kiểm tra media không được truy vấn trực tiếp `MediaDbContext` mà phải qua application service của module Media.<br>P3. Ghi log thông tin sự kiện và organizer, không ghi dữ liệu nhạy cảm.<br>P4. Không có yêu cầu hiệu năng cụ thể được xác nhận trong mã nguồn — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC08-05 — Tạo sự kiện nháp](../../diagrams/sequence/by-usecase/seq-UC08-05.png)

*File nguồn: [seq-UC08-05.drawio](../../diagrams/sequence/by-usecase/seq-UC08-05.drawio) — 76 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — lưu sự kiện và toàn bộ cấu hình hiển thị, thanh toán, liên hệ.

| Cột | Kiểu | Ràng buộc / mặc định |
|---|---|---|
| `Id` | `uuid` | PK |
| `Title` | `varchar(300)` | NOT NULL |
| `Description` | `varchar(4000)` | NULL |
| `Category` | `varchar(100)` | NULL |
| `Mode` | `varchar(32)` | NOT NULL |
| `VenueId` | `uuid` | NULL (rỗng với sự kiện online) |
| `BannerMediaId` | `uuid` | NULL ở tầng DB, bắt buộc ở tầng nghiệp vụ |
| `BannerMobileMediaId` | `uuid` | NULL |
| `OrganizerId` | `uuid` | NOT NULL, index `IX_events_OrganizerId` |
| `OrganizationId` | `uuid` | NOT NULL, FK → `organizations(id)` ON DELETE RESTRICT, index `IX_events_OrganizationId` |
| `StartAt` / `EndAt` | `timestamptz` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `ApprovedAt` | `timestamptz` | NULL |
| `CancelReason` | `varchar(1000)` | NULL |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |
| `OrganizerName` | `varchar(300)` | NULL |
| `OrganizerInfo` | `varchar(1000)` | NULL |
| `OrganizerLogoMediaId` | `uuid` | NULL |
| `DeliveryMode` / `RefundPolicy` | `varchar(32)` | NULL |
| `SupportContactName` | `varchar(300)` | NULL |
| `SupportContactPhone` | `varchar(50)` | NULL |
| `SeoKeywords` | `varchar(500)` | NULL |
| `BankName` | `varchar(200)` | NULL |
| `BankAccountNumber` | `varchar(100)` | NULL |
| `BankAccountHolder` | `varchar(300)` | NULL |
| `BankBranch` | `varchar(300)` | NULL |
| `IsFeatured` | `boolean` | NOT NULL, DEFAULT `false` |
| `Currency` | `varchar(10)` | NOT NULL, DEFAULT `'USD'` |
| `VenueAddressDetail` / `VenueDistrict` / `VenueName` / `VenueProvince` / `VenueWard` | `varchar` | NULL — snapshot địa điểm tại thời điểm tạo |

Index liên quan: `IX_events_OrganizationId`, `IX_events_OrganizerId`, `IX_events_Status_StartAt`, `IX_events_Status_IsFeatured_StartAt`.

**`media_assets`** (đọc/ghi quan hệ sở hữu qua `IMediaReader`) — kiểm tra media tồn tại và gắn `OwnerEntityId`. Danh sách cột đầy đủ **Cần xác nhận** vì use case không đọc trực tiếp bảng này.

Quan hệ: `events.OrganizationId → organizations(id)` (FK thật, `ON DELETE RESTRICT`). `VenueId`, `BannerMediaId` là tham chiếu mềm (không có FK).

Bản ghi minh hoạ (tổng hợp, không phải dữ liệu thật):

| Id | Title | Mode | Status | Currency | OrganizationId |
|---|---|---|---|---|---|
| `11111111-1111-1111-1111-111111111111` | Demo Event | Offline | Draft | USD | `aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa` |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/events

- **Method/đường dẫn:** `POST /api/catalog/events`
- **Handler:** `EventsController.CreateEvent` → `CreateEventCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.create")`; yêu cầu đăng nhập và có ngữ cảnh tổ chức.
- **Request:** `CreateEventRequest` gồm `Title`, `Description`, `CategorySlugs` (hoặc `Category`/`CategorySlug` cũ), `Mode`, `VenueId`, `BannerMediaId`, `BannerMobileMediaId`, `DeliveryMode`, `RefundPolicy`, `SupportContactName`, `SupportContactPhone`, `SeoKeywords`, `BankName`, `BankAccountNumber`, `BankAccountHolder`, `BankBranch`, `OrganizerName`, `OrganizerInfo`, `OrganizerLogoMediaId`, `StartAt`, `EndAt`, `ClientId`, `Currency`, `VenueSnapshot`.
- **Response:** `200 OK` với `ApiResponse<EventDto>` và thông điệp `Event created.`
- **Lỗi:** 401 khi thiếu `userId`; 403 khi thiếu ngữ cảnh tổ chức; 409 `EventNotEditable`; 400 `ValidationError`.

Các bước theo thứ tự:

1. **Đọc ngữ cảnh.** Lấy `userId` từ `ICurrentUserContext` và `organizationId` từ `OrganizationContext.TryRead(HttpContext)`.
2. **Chuẩn hoá tham số.** `EventCurrencyPolicy.Resolve` đổi chuỗi rỗng thành `USD` và từ chối mã lạ. Danh sách slug được `trim`, đưa về chữ thường, khử trùng lặp; nếu số lượng sau chuẩn hoá khác số lượng đầu vào thì báo `ValidationError`.
3. **Kiểm tra idempotency (chỉ đọc).** Nếu `ClientId` khác rỗng, tra `events` theo `Id = ClientId`. Nếu có bản ghi và `OrganizerId`/`OrganizationId` khác chủ thể hiện tại thì dừng với 409.
4. **Kiểm tra media (chỉ đọc).** Với mỗi media (banner, banner mobile, logo), gọi `ExistsImageAsync(mediaId, "Catalog", OrganizerId, OrganizationId, ownerEntityId: existing.Id)`. Nếu không tồn tại thì dừng với 409.
5. **Ghi `events`.** Gọi `Event.Create(...)` (kiểm tra miền, ném `ArgumentException` khi dữ liệu sai) rồi `AddEventAsync`.

```sql
-- Tương đương: bước 3 (chỉ đọc)
SELECT "Id", "OrganizerId", "OrganizationId"
FROM events
WHERE "Id" = @clientId;
```

```sql
-- Tương đương: bước 5 (ghi)
INSERT INTO events (
    "Id", "Title", "Description", "Category", "Mode", "VenueId",
    "BannerMediaId", "BannerMobileMediaId", "OrganizerId", "OrganizationId",
    "StartAt", "EndAt", "Status", "CreatedAt", "UpdatedAt",
    "OrganizerName", "OrganizerInfo", "OrganizerLogoMediaId",
    "DeliveryMode", "RefundPolicy", "SupportContactName", "SupportContactPhone",
    "SeoKeywords", "BankName", "BankAccountNumber", "BankAccountHolder", "BankBranch",
    "IsFeatured", "Currency", "VenueAddressDetail", "VenueDistrict",
    "VenueName", "VenueProvince", "VenueWard"
) VALUES (
    @id, @title, @description, @category, @mode, @venueId,
    @bannerMediaId, @bannerMobileMediaId, @organizerId, @organizationId,
    @startAt, @endAt, 'Draft', @now, @now,
    @organizerName, @organizerInfo, @organizerLogoMediaId,
    @deliveryMode, @refundPolicy, @supportContactName, @supportContactPhone,
    @seoKeywords, @bankName, @bankAccountNumber, @bankAccountHolder, @bankBranch,
    false, @currency, @venueAddressDetail, @venueDistrict,
    @venueName, @venueProvince, @venueWard
);
```

6. **Gắn quan hệ sở hữu media.** Với mỗi media id, gọi `AttachOwnerAsync(mediaId, "Catalog", eventId, OrganizerId, OrganizationId)`. Đây là các lệnh ghi độc lập, nằm ngoài lệnh insert ở bước 5; **Cần xác nhận** liệu `AddEventAsync` có tự mở transaction riêng hay dùng chung context.
7. **Rollback.** Nếu bước 5 thất bại, không có bản ghi `events` nào được tạo. Nếu bước 6 thất bại sau khi bước 5 đã commit, handler không hoàn tác bản ghi `events`; đây là điểm cần đối chiếu thêm với hành vi thực tế của `AddEventAsync` — **Cần xác nhận**.

---

## UC08-07 — Gửi duyệt / công bố sự kiện theo cấu hình

### 1. Tóm tắt chức năng

Use case đưa sự kiện từ `Draft` sang `PendingReview`, hoặc công bố trực tiếp nếu hệ thống bật cấu hình tự động duyệt. Actor là Ban tổ chức có quyền `catalog.events.publish`. Thao tác kiểm tra lại toàn bộ snapshot sơ đồ, khoá bản ghi `venues` rồi `events` để tránh thay đổi xen giữa, và ghi `outbox_messages` khi sự kiện được công bố để các module khác khởi tạo tồn kho và gửi thông báo.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC08-07 |
| Tên | Gửi duyệt / công bố sự kiện theo cấu hình |
| Mô tả | Chuyển sự kiện `Draft` sang `PendingReview`; nếu `AutoApproveEvents` bật thì chuyển thẳng sang `Published` và phát sự kiện tích hợp. |
| Tác nhân | Ban tổ chức (owner/thành viên có quyền) |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Sự kiện tồn tại, thuộc tổ chức của actor, chưa ở `Published`; các map snapshot của show hợp lệ; nếu auto-approve thì `Currency` phải nằm trong danh sách hỗ trợ của cấu hình thanh toán. |
| Hậu điều kiện | `events.Status` là `PendingReview` hoặc `Published`; `ApprovedAt` được đặt khi công bố; nếu công bố thì có một bản ghi `outbox_messages` với type `event.published`. |
| Luồng chính | 1. Client gửi `POST /api/catalog/events/{id}/submit`.<br>2. Controller đọc `userId`, `organizationId`; thiếu lần lượt trả 401 và 403.<br>3. Handler kiểm tra `OrganizationId` khác rỗng.<br>4. Đọc aggregate theo `EventId` + `OrganizerId` + `OrganizationId`; không thấy thì 404.<br>5. Nếu đã `Published` → 409.<br>6. Kiểm tra sớm `ValidateMapSnapshotsAsync` để trả phản hồi hữu ích.<br>7. Mở transaction, khoá `venues` theo thứ tự id tăng dần rồi khoá `events` bằng `FOR UPDATE`.<br>8. Kiểm tra lại: tồn tại, đúng chủ sở hữu, chưa `Published`, map snapshot hợp lệ.<br>9. Nếu auto-approve: kiểm tra `Currency` được hỗ trợ.<br>10. Gọi `SubmitForReview(autoApprove)`.<br>11. `SaveChangesAsync`.<br>12. Nếu đã công bố, ghi `outbox_messages` trong cùng transaction.<br>13. `CommitAsync`; mọi ngoại lệ → `RollbackAsync`.<br>14. Đọc lại aggregate và trả `200 OK`. |
| Luồng thay thế | A1. `AutoApproveEvents = false`: sự kiện dừng ở `PendingReview`, không ghi outbox.<br>A2. `AutoApproveEvents = true` và `Currency` hợp lệ: sự kiện chuyển thẳng `Published`. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Không có ngữ cảnh tổ chức → 403.<br>E3. Không thấy sự kiện trong phạm vi → 404 `EventNotFound`.<br>E4. Đã `Published` → 409 `EventAlreadyPublished`.<br>E5. Snapshot không hợp lệ → 400 `ValidationError` hoặc 409 `EventNotPublishable`.<br>E6. Chuyển trạng thái không hợp lệ từ aggregate → 409 `EventNotPublishable`. |
| Quy tắc nghiệp vụ | R1. Chỉ chủ sở hữu tổ chức mới được gửi duyệt.<br>R2. Sự kiện đã công bố không thể gửi duyệt lại.<br>R3. Mọi show đang hoạt động phải có snapshot sơ đồ hợp lệ trước khi công bố.<br>R4. Khi auto-approve, tiền tệ phải thuộc cấu hình thanh toán hiện tại.<br>R5. Việc công bố và việc ghi outbox phải nằm trong cùng một transaction.<br>R6. Lock theo `venues` trước `events` để không sinh deadlock với luồng lưu sơ đồ. |
| Yêu cầu phi chức năng | P1. Thử lại tối đa 2 lần khi PostgreSQL trả `40001` (serialization) hoặc `40P01` (deadlock).<br>P2. `ChangeTracker` được xoá sạch trước mỗi lần thử để tránh dùng aggregate cũ.<br>P3. Không có ngưỡng thời gian phản hồi cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC08-07 — Gửi duyệt / công bố sự kiện](../../diagrams/sequence/by-usecase/seq-UC08-07.png)

*File nguồn: [seq-UC08-07.drawio](../../diagrams/sequence/by-usecase/seq-UC08-07.drawio) — 95 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — đọc và cập nhật trạng thái.

| Cột | Kiểu | Ràng buộc / thay đổi |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện khoá `FOR UPDATE` |
| `OrganizerId` | `uuid` | NOT NULL, điều kiện lọc phạm vi |
| `OrganizationId` | `uuid` | NOT NULL, điều kiện lọc phạm vi |
| `VenueId` | `uuid` | NULL, dùng để xác định bản ghi `venues` cần khoá |
| `Status` | `varchar(32)` | NOT NULL, cập nhật `PendingReview` → `Published` khi auto-approve |
| `ApprovedAt` | `timestamptz` | NULL, đặt khi công bố |
| `UpdatedAt` | `timestamptz` | NOT NULL, cập nhật theo thời gian hệ thống |
| `Currency` | `varchar(10)` | NOT NULL, đọc để kiểm tra hỗ trợ thanh toán |

**`venues`** — chỉ đọc để lấy khoá.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK, dùng trong `SELECT ... FOR UPDATE` |

**`outbox_messages`** — chỉ ghi khi sự kiện được công bố. Danh sách cột đầy đủ **Cần xác nhận** vì use case ghi qua `IOutboxRepository`.

**`map_versions`**, **`map_sections`**, **`map_rows`**, **`map_seat_definitions`** — chỉ đọc qua `IMapVersionReader` khi `ValidateMapSnapshotsAsync`.

Bản ghi minh hoạ (tổng hợp):

| Id | Status | ApprovedAt | VenueId |
|---|---|---|---|
| `11111111-1111-1111-1111-111111111111` | PendingReview | NULL | `22222222-2222-2222-2222-222222222222` |

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/events/{id}/submit

- **Method/đường dẫn:** `POST /api/catalog/events/{id}/submit`
- **Handler:** `EventsController.SubmitEvent` → `SubmitEventCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.publish")`, có ngữ cảnh tổ chức.
- **Request:** không có body; `id` trên route; danh tính lấy từ phiên đăng nhập.
- **Response:** `200 OK` với `ApiResponse<EventDto>`, thông điệp `Event submitted.`
- **Lỗi:** 401, 403, 404 `EventNotFound`, 409 `EventAlreadyPublished`, 400 `ValidationError`, 409 `EventNotPublishable`.

Các bước theo thứ tự:

1. **Đọc aggregate (chỉ đọc).** `GetEventForOrganizerAsync(eventId, organizerId, organizationId)`. Không thấy → 404.
2. **Kiểm tra Published sớm.** Nếu đã `Published` → 409, không mở transaction.
3. **Kiểm tra sơ đồ sớm (chỉ đọc).** `ValidateMapSnapshotsAsync` duyệt các show đang hoạt động và hạng vé chưa đóng.
4. **Mở transaction và khoá.** Khoá từng `venues` theo thứ tự id tăng dần, sau đó khoá `events`.

```sql
-- Tương đương: bước 4 — khoá bản ghi venue rồi event
SELECT * FROM venues WHERE "Id" = @venueId FOR UPDATE;
SELECT * FROM events  WHERE "Id" = @eventId FOR UPDATE;
```

5. **Kiểm tra lại trong transaction.** Nếu aggregate rỗng → 404; nếu `OrganizerId`/`OrganizationId` lệch → 403; nếu đã `Published` → 409; kiểm tra lại snapshot; nếu auto-approve thì kiểm tra `Currency`.
6. **Đổi trạng thái trong bộ nhớ.** `SubmitForReview(autoApprove)`; `InvalidOperationException` → 409.
7. **Ghi thay đổi.**

```sql
-- Tương đương: bước 7
UPDATE events
SET "Status" = @newStatus,
    "ApprovedAt" = @approvedAt,
    "UpdatedAt" = @now
WHERE "Id" = @eventId;
```

8. **Ghi outbox khi công bố (cùng transaction).** Payload `EventPublishedIntegrationEvent` gồm thông tin sự kiện, danh sách show chưa huỷ/hoàn thành, và từng hạng vé chưa đóng kèm `SeatMapSectionId`, `MapVersionId`, khoảng bán và danh sách `SeatDefinitionId`.

```sql
-- Tương đương: bước 8
INSERT INTO outbox_messages ("Id", "Type", "ResourceType", "ResourceId", "Payload", "CreatedAt")
VALUES (@id, 'event.published', 'event', @eventId, @payload, @now);
```

9. **Commit hoặc rollback.** `CommitAsync` khi thành công; mọi ngoại lệ gọi `RollbackAsync`. Khi PostgreSQL báo `40001`/`40P01`, hệ thống xoá `ChangeTracker` và thử lại tối đa 2 lần.
10. **Đọc lại và trả kết quả.** `GetEventByIdAsync` sau commit; nếu không thấy → 404.

---

## UC08-08 — Duyệt hoặc từ chối sự kiện

### 1. Tóm tắt chức năng

Use case cho Quản trị viên / vận hành quyết định duyệt hoặc từ chối một sự kiện đang ở `PendingReview`. Yêu cầu xác thực đa yếu tố cho phiên đặc quyền và quyền `catalog.events.approve.global`. Khi duyệt, hệ thống kiểm tra lại snapshot sơ đồ và tiền tệ, chuyển trạng thái sang `Published`, ghi audit log và ghi `outbox_messages` trong cùng transaction; khi từ chối, hệ thống ghi `EventRejectedIntegrationEvent` và audit log tương ứng.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC08-08 |
| Tên | Duyệt hoặc từ chối sự kiện |
| Mô tả | Quản trị viên phê duyệt hoặc bác bỏ sự kiện đang chờ duyệt, có kiểm tra xung đột phiên bản và ghi vết audit. |
| Tác nhân | Quản trị viên / vận hành |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đã đăng nhập, có `catalog.events.approve.global`, phiên đăng nhập đạt yêu cầu MFA đặc quyền; sự kiện tồn tại và đang `PendingReview`; `ExpectedUpdatedAt` khớp thời điểm sửa cuối (nếu client gửi). |
| Hậu điều kiện | Sự kiện chuyển `Published` hoặc `Rejected`; `ApprovedAt` được đặt khi duyệt; audit log được ghi; một bản ghi `outbox_messages` được tạo với type `event.published` hoặc `event.rejected`. |
| Luồng chính | 1. Client gửi `POST /api/catalog/events/{id}/review` kèm `Approve`, `Reason`, `ExpectedUpdatedAt`.<br>2. Controller đọc `userId`; thiếu → 401.<br>3. Đọc aggregate theo `EventId`; không thấy → 404.<br>4. Nếu `Status != PendingReview` → 409.<br>5. Nếu `ExpectedUpdatedAt` lệch (so sánh tới microsecond) → 409.<br>6. Nếu `Approve = true`: kiểm tra snapshot sơ đồ (`ArgumentException` → 400, `InvalidOperationException` → 409).<br>7. Mở transaction, khoá `venues` rồi `events` bằng `FOR UPDATE`.<br>8. Kiểm tra lại trạng thái và `ExpectedUpdatedAt` trên bản ghi đã khoá.<br>9. Nếu duyệt: kiểm tra snapshot, kiểm tra `Currency` được hỗ trợ, gọi `Approve()`.<br>10. Nếu từ chối: gọi `RejectReview(reason)`.<br>11. `SaveChangesAsync`.<br>12. Ghi audit log và `outbox_messages` bằng cùng connection/transaction.<br>13. `CommitAsync`; ngoại lệ → `RollbackAsync`.<br>14. Đọc lại aggregate và trả `200 OK`. |
| Luồng thay thế | A1. `Approve = true`: chuyển `PendingReview` → `Published`, phát `EventPublishedIntegrationEvent`.<br>A2. `Approve = false`: chuyển `PendingReview` → `Rejected`, phát `EventRejectedIntegrationEvent` với `ReviewerId` và `Reason`. |
| Luồng ngoại lệ | E1. Chưa đăng nhập → 401.<br>E2. Thiếu quyền hoặc phiên chưa qua MFA đặc quyền → 403.<br>E3. Không thấy sự kiện → 404 `EventNotFound`.<br>E4. Sự kiện không ở `PendingReview` → 409 `EventNotPublishable`.<br>E5. `ExpectedUpdatedAt` không khớp → 409 `EventNotPublishable` ("Event changed; reload before reviewing.").<br>E6. Snapshot không hợp lệ → 400 `ValidationError` hoặc 409 `EventNotPublishable`.<br>E7. Chuyển trạng thái không hợp lệ → 409. |
| Quy tắc nghiệp vụ | R1. Chỉ sự kiện `PendingReview` mới được duyệt/từ chối.<br>R2. Kiểm tra `ExpectedUpdatedAt` là cơ chế optimistic locking ở mức ứng dụng, làm tròn tới microsecond.<br>R3. Khi duyệt, mọi show đang hoạt động phải có snapshot hợp lệ; hạng vé `Unconfigured` bị chặn.<br>R4. Tiền tệ phải thuộc cấu hình thanh toán khi duyệt.<br>R5. Audit và outbox nằm trong cùng transaction với thay đổi trạng thái.<br>R6. Lock `venues` trước `events` để tránh deadlock với luồng lưu sơ đồ. |
| Yêu cầu phi chức năng | P1. Thử lại tối đa 2 lần với lỗi `40001`/`40P01`.<br>P2. Audit log ghi `organizerId` và `reason` dưới dạng metadata.<br>P3. Không có SLA thời gian xử lý được xác nhận — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC08-08 — Duyệt hoặc từ chối sự kiện](../../diagrams/sequence/by-usecase/seq-UC08-08.png)

*File nguồn: [seq-UC08-08.drawio](../../diagrams/sequence/by-usecase/seq-UC08-08.drawio) — 103 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — đọc và cập nhật trạng thái.

| Cột | Kiểu | Ràng buộc / thay đổi |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện khoá `FOR UPDATE` |
| `VenueId` | `uuid` | NULL, xác định bản ghi `venues` cần khoá |
| `Status` | `varchar(32)` | NOT NULL, `PendingReview` → `Published` hoặc `Rejected` |
| `ApprovedAt` | `timestamptz` | NULL, đặt khi duyệt |
| `UpdatedAt` | `timestamptz` | NOT NULL, dùng so sánh `ExpectedUpdatedAt` |
| `Currency` | `varchar(10)` | NOT NULL, kiểm tra hỗ trợ thanh toán |
| `OrganizerId` | `uuid` | NOT NULL, ghi vào metadata audit |

**`venues`** — chỉ đọc để lấy khoá (`Id` PK).

**`outbox_messages`** — ghi một bản ghi với type `event.published` hoặc `event.rejected`. Cột đầy đủ **Cần xác nhận**.

**Bảng audit** — `IAuditLogService.WriteInTransactionAsync` ghi entry gồm `actorId = ReviewerId`, action `catalog.event.approve` hoặc `catalog.event.reject`, resource type `event`, resource id là `EventId` dạng không gạch, metadata `organizerId` và `reason`. Tên bảng và cột **Cần xác nhận** (không đọc trực tiếp trong use case này).

**`map_versions`** / **`map_sections`** / **`map_rows`** / **`map_seat_definitions`** — chỉ đọc khi kiểm tra snapshot.

### 5. Mapping hành động người dùng và database

#### 5.1. POST /api/catalog/events/{id}/review

- **Method/đường dẫn:** `POST /api/catalog/events/{id}/review`
- **Handler:** `EventsController.ReviewEvent` → `ReviewEventCommandHandler.HandleAsync`
- **Quyền truy cập:** `RequirePermission("catalog.events.approve.global")` + policy `PrivilegedMfa`.
- **Request:** `ReviewEventRequest` gồm `Approve` (bool), `Reason` (string?, có thể rỗng), `ExpectedUpdatedAt` (DateTime?).
- **Response:** `200 OK` với `ApiResponse<EventDto>`, thông điệp `Event approved.` hoặc `Event rejected.`
- **Lỗi:** 401, 403, 404 `EventNotFound`, 409 `EventNotPublishable`, 400 `ValidationError`.

Các bước theo thứ tự:

1. **Đọc aggregate (chỉ đọc).** `GetEventByIdAsync(eventId)`; không thấy → 404.
2. **Kiểm tra trạng thái.** `Status != PendingReview` → 409.
3. **Kiểm tra xung đột.** So sánh `UpdatedAt` (làm tròn microsecond) với `ExpectedUpdatedAt`; lệch → 409.

```sql
-- Tương đương: bước 1–3 (chỉ đọc)
SELECT "Id", "Status", "UpdatedAt", "Currency", "VenueId", "OrganizerId"
FROM events
WHERE "Id" = @eventId;
```

4. **Kiểm tra sơ đồ sớm khi duyệt (chỉ đọc).** Duyệt các show chưa huỷ/hoàn thành, hạng vé chưa đóng.
5. **Mở transaction và khoá.**

```sql
-- Tương đương: bước 5
SELECT * FROM venues WHERE "Id" = @venueId FOR UPDATE;
SELECT * FROM events  WHERE "Id" = @eventId FOR UPDATE;
```

6. **Kiểm tra lại trên bản ghi đã khoá.** Trạng thái và `ExpectedUpdatedAt`; sai thì dừng.
7. **Cập nhật trạng thái.**

```sql
-- Tương đương: bước 7 (trường hợp duyệt)
UPDATE events
SET "Status" = 'Published',
    "ApprovedAt" = @now,
    "UpdatedAt" = @now
WHERE "Id" = @eventId;
```

8. **Ghi audit log và outbox trong cùng transaction.** Payload khi duyệt là `EventPublishedIntegrationEvent` (gồm show chưa huỷ và hạng vé chưa đóng); khi từ chối là `EventRejectedIntegrationEvent` với `ReviewerId` và `Reason`.
9. **Commit hoặc rollback.** `CommitAsync` khi thành công; mọi ngoại lệ gọi `RollbackAsync`; thử lại tối đa 2 lần với `40001`/`40P01`.
10. **Đọc lại và trả kết quả.** Nếu không thấy sự kiện sau commit → 404.

---

## Ghi chú chung

- Các câu SQL trong tài liệu là **tương đương/minh hoạ**, không phải SQL được ghi lại từ runtime; project dùng EF Core và truy vấn bằng LINQ/`FromSqlInterpolated`.
- Ràng buộc FK thật sự tồn tại trong database: `events.OrganizationId → organizations(id)`, `venues.OrganizationId → organizations(id)`. Các tham chiếu `VenueId`, `BannerMediaId`, `OrganizerLogoMediaId` là tham chiếu mềm.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.