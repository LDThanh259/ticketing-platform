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

Luồng bắt đầu khi client gửi `POST /api/catalog/events`. `EventsController.CreateEvent` đọc `userId` từ `ICurrentUserContext` và `organizationId` từ `OrganizationContext.TryRead(HttpContext)`, rồi chuyển yêu cầu cho `CreateEventCommandHandler.HandleAsync`. Handler chuẩn hoá `Currency` bằng `EventCurrencyPolicy.Resolve`, tra `events` theo `Id = ClientId` để nhận diện yêu cầu gửi lại, và gọi `IMediaReader.ExistsImageAsync` cho từng media (banner, banner mobile, logo). Nhánh idempotency kết thúc sớm bằng việc trả lại sự kiện đã có sau khi gắn lại quan hệ sở hữu media; nhánh thông thường gọi `Event.Create`, `ICatalogRepository.AddEventAsync` rồi `AttachOwnerAsync` cho từng media và kết thúc bằng `200 OK` kèm `EventDto`.

![Sequence UC08-05 — Tạo sự kiện nháp](../../diagrams/sequence/by-usecase/seq-UC08-05.png)

*File nguồn: [seq-UC08-05.drawio](../../diagrams/sequence/by-usecase/seq-UC08-05.drawio) — 76 message.*

### 4. Dữ liệu sử dụng

Use case chỉ ghi vào một bảng là `events`, lưu sự kiện cùng toàn bộ cấu hình hiển thị, thanh toán, liên hệ và ngân hàng. Khóa chính là `Id` kiểu `uuid` và cũng là `ClientId` do client cấp nên đóng luôn vai trò khóa idempotency. `Title` (`varchar(300)`) và `Mode` (`varchar(32)`) là `NOT NULL`; `Description` (`varchar(4000)`) và `Category` (`varchar(100)`) là `NULL`; `StartAt`, `EndAt` (`timestamptz`) cũng `NOT NULL`. `OrganizerId` (`uuid`, `NOT NULL`, index `IX_events_OrganizerId`) cùng `OrganizationId` (`uuid`, `NOT NULL`, FK tới `organizations(id)` với `ON DELETE RESTRICT`, index `IX_events_OrganizationId`) xác định phạm vi sở hữu. `Status` (`varchar(32)`, `NOT NULL`) được ghi cứng ở `Draft`; `Currency` (`varchar(10)`, `NOT NULL`, DEFAULT `'USD'`) và `IsFeatured` (`boolean`, `NOT NULL`, DEFAULT `false`) có mặc định ở tầng database. `BannerMediaId` là `NULL` ở tầng DB nhưng bắt buộc ở tầng nghiệp vụ; `VenueId`, `BannerMobileMediaId`, `OrganizerLogoMediaId`, `ApprovedAt`, `CancelReason`, `OrganizerName`, `OrganizerInfo`, `DeliveryMode`, `RefundPolicy`, `SupportContactName`, `SupportContactPhone`, `SeoKeywords` và bốn cột ngân hàng (`BankName`, `BankAccountNumber`, `BankAccountHolder`, `BankBranch`) đều `NULL` và không mang ràng buộc. `CreatedAt` và `UpdatedAt` (`timestamptz`) là `NOT NULL`. Bảng này còn có các index `IX_events_Status_StartAt` và `IX_events_Status_IsFeatured_StartAt` phục vụ truy vấn danh sách, cùng nhóm cột snapshot địa điểm dạng `varchar` `NULL` lưu ảnh chụp địa điểm tại thời điểm tạo. Bảng `media_assets` chỉ được đọc gián tiếp qua `IMediaReader.ExistsImageAsync` và được ghi quan hệ sở hữu (`Catalog`, `OwnerEntityId`) qua `AttachOwnerAsync`; use case không đọc trực tiếp nên danh sách cột đầy đủ **Cần xác nhận**. Về bất biến, database bảo đảm `events.OrganizationId → organizations(id)` là FK thật với `ON DELETE RESTRICT`, tức không thể xóa tổ chức còn sự kiện; còn `VenueId`, `BannerMediaId`, `OrganizerLogoMediaId` chỉ là tham chiếu mềm. Các việc như `Status` luôn ở `Draft`, `Currency` mặc định `USD`, hay slug danh mục không được trùng lặp đều do mã nguồn cưỡng chế chứ không phải do ràng buộc cột.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/events`, do `EventsController.CreateEvent` tiếp nhận rồi chuyển cho `CreateEventCommandHandler.HandleAsync`. Yêu cầu phải qua xác thực và có ngữ cảnh tổ chức; quyền truy cập được kiểm bằng `RequirePermission("catalog.events.create")`. Payload là `CreateEventRequest` gồm `Title`, `Description`, `CategorySlugs`, `Mode`, `VenueId`, `BannerMediaId`, `BannerMobileMediaId`, `DeliveryMode`, `RefundPolicy`, `SupportContactName`, `SupportContactPhone`, `SeoKeywords`, `BankName`, `BankAccountNumber`, `BankAccountHolder`, `BankBranch`, `OrganizerName`, `OrganizerInfo`, `OrganizerLogoMediaId`, `StartAt`, `EndAt`, `ClientId`, `Currency`, `VenueSnapshot`. Kết quả thành công là `200 OK` với `ApiResponse<EventDto>` và thông điệp `Event created.`. Các lỗi có thể xảy ra: `401` khi không đọc được `userId`; `403` `Forbidden` khi thiếu ngữ cảnh tổ chức hoặc `OrganizationId` rỗng; `409` `EventNotEditable` khi `ClientId` đã thuộc tổ chức hoặc người khác, hoặc khi banner không tồn tại, chưa sẵn sàng, không thuộc phạm vi; `400` `ValidationError` khi dữ liệu không hợp lệ, thiếu tiêu đề, thời gian, `Mode`, hoặc khi `CategorySlugs` trùng lặp, sai định dạng, hoặc `Currency` không phải mã hợp lệ theo `EventCurrencyPolicy`. Về idempotency, nếu `ClientId` đã tồn tại và cùng chủ sở hữu thì handler trả lại sự kiện cũ và gắn lại quan hệ media thay vì tạo bản trùng, nhờ đó response bị mất sau khi commit vẫn được phục hồi ở lần gọi sau. Use case không có cơ chế optimistic locking tường minh, và việc gắn `OwnerEntityId` cho media là các lệnh ghi độc lập nằm ngoài lệnh insert của `events`.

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

Luồng bắt đầu khi Ban tổ chức gửi `POST /api/catalog/events/{id}/submit`. `EventsController.SubmitEvent` đọc `userId` và `organizationId` từ ngữ cảnh phiên, rồi chuyển cho `SubmitEventCommandHandler.HandleAsync`. Handler đọc aggregate qua `GetEventForOrganizerAsync`, kiểm tra sớm `ValidateMapSnapshotsAsync` và chặn ngay nếu sự kiện đã `Published`. Tiếp đó handler mở transaction, khoá `venues` theo thứ tự id tăng dần rồi khoá `events` bằng `FOR UPDATE`, kiểm tra lại phạm vi và trạng thái, sau đó gọi `SubmitForReview(autoApprove)`. Khi `AutoApproveEvents` bật, handler kiểm tra `Currency` được hỗ trợ và ghi `outbox_messages` với type `event.published` trong cùng transaction; khi tắt, sự kiện dừng ở `PendingReview`. Kết thúc bằng `CommitAsync`, đọc lại aggregate và trả `200 OK`.

![Sequence UC08-07 — Gửi duyệt / công bố sự kiện](../../diagrams/sequence/by-usecase/seq-UC08-07.png)

*File nguồn: [seq-UC08-07.drawio](../../diagrams/sequence/by-usecase/seq-UC08-07.drawio) — 95 message.*

### 4. Dữ liệu sử dụng

Use case đọc và cập nhật `events`, đọc `venues` để lấy khóa, chỉ đọc `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` khi kiểm tra snapshot, và chỉ ghi `outbox_messages` khi sự kiện thực sự được công bố. Trên `events`, khóa chính `Id` (`uuid`) là điều kiện khoá `FOR UPDATE`; `OrganizerId` và `OrganizationId` (`uuid`, `NOT NULL`) là điều kiện lọc phạm vi, và `VenueId` (`uuid`, `NULL`) xác định bản ghi `venues` cần khoá trước. `Status` (`varchar(32)`, `NOT NULL`) được chuyển từ `Draft` sang `PendingReview`, hoặc sang `Published` khi auto-approve; `ApprovedAt` (`timestamptz`, `NULL`) được đặt khi công bố; `UpdatedAt` (`timestamptz`, `NOT NULL`) cập nhật theo thời gian hệ thống và cũng là mốc so sánh `ExpectedUpdatedAt` ở UC08-08; `Currency` (`varchar(10)`, `NOT NULL`) được đọc để kiểm tra khả năng hỗ trợ của cấu hình thanh toán. Trên `venues`, use case chỉ đọc khóa chính `Id` (`uuid`) trong câu `SELECT ... FOR UPDATE`; bảng `venues` không bị thay đổi. `outbox_messages` chỉ nhận một bản ghi khi công bố, với `Type` là `event.published`; các cột `Id`, `ResourceType`, `ResourceId`, `Payload`, `CreatedAt` đều được ghi nhưng danh sách cột đầy đủ **Cần xác nhận** vì use case ghi qua `IOutboxRepository`. Bốn bảng `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` chỉ được đọc qua `IMapVersionReader` trong `ValidateMapSnapshotsAsync`, không bị ghi. Về bất biến, database bảo đảm `events.OrganizationId → organizations(id)` là FK thật với `ON DELETE RESTRICT`, và `shows.EventId → events(Id)` cascade; việc `Status` chỉ đi `Draft → PendingReview → Published`, việc `ApprovedAt` chỉ được đặt khi công bố, cùng yêu cầu mọi show đang hoạt động phải có snapshot hợp lệ là các quy tắc do mã nguồn và aggregate cưỡng chế, không phải ràng buộc cột. Việc công bố và việc ghi outbox phải nằm trong cùng một transaction cũng là bất biến ở mức ứng dụng chứ không phải ở mức database.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/events/{id}/submit`, do `EventsController.SubmitEvent` tiếp nhận rồi chuyển cho `SubmitEventCommandHandler.HandleAsync`. Không có body; `id` nằm trên route và danh tính lấy từ phiên đăng nhập. Quyền truy cập được kiểm bằng `RequirePermission("catalog.events.publish")` và yêu cầu có ngữ cảnh tổ chức. Thành công trả `200 OK` với `ApiResponse<EventDto>` và thông điệp `Event submitted.`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` khi không có ngữ cảnh tổ chức; `404` `EventNotFound` khi không thấy sự kiện trong phạm vi; `409` `EventAlreadyPublished` khi sự kiện đã `Published`; `409` `EventNotPublishable` khi chuyển trạng thái không hợp lệ từ aggregate hoặc snapshot không hợp lệ; `400` `ValidationError`. Về đồng thời, use case dùng khoá bi quan theo hai bước — khoá bản ghi `venues` theo thứ tự id tăng dần rồi mới khoá `events` bằng `FOR UPDATE` — nhằm tránh deadlock với luồng lưu sơ đồ ghế, đồng thời đọc lại và kiểm tra toàn bộ điều kiện bên trong transaction trước khi ghi. Khi PostgreSQL trả `40001` (serialization) hoặc `40P01` (deadlock), hệ thống xoá sạch `ChangeTracker` và thử lại tối đa 2 lần để tránh dùng aggregate cũ; mọi ngoại lệ khác gọi `RollbackAsync`.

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

Luồng bắt đầu khi Quản trị viên gửi `POST /api/catalog/events/{id}/review` kèm `Approve`, `Reason` và `ExpectedUpdatedAt`. `EventsController.ReviewEvent` chuyển cho `ReviewEventCommandHandler.HandleAsync`, và handler đọc aggregate qua `GetEventByIdAsync` để kiểm tra `Status = PendingReview` cũng như so sánh `UpdatedAt` với `ExpectedUpdatedAt` tới microsecond. Nếu `Approve` là `true`, handler kiểm tra sớm snapshot sơ đồ; nếu `false`, bỏ qua bước này. Sau đó handler mở transaction, khoá `venues` rồi `events` bằng `FOR UPDATE`, kiểm tra lại trạng thái và mốc thời gian trên bản ghi đã khoá, rồi gọi `Approve()` hoặc `RejectReview(reason)`. Handler ghi audit log qua `IAuditLogService.WriteInTransactionAsync` và một bản ghi `outbox_messages` bằng cùng connection và transaction, rồi kết thúc bằng `CommitAsync`.

![Sequence UC08-08 — Duyệt hoặc từ chối sự kiện](../../diagrams/sequence/by-usecase/seq-UC08-08.png)

*File nguồn: [seq-UC08-08.drawio](../../diagrams/sequence/by-usecase/seq-UC08-08.drawio) — 103 message.*

### 4. Dữ liệu sử dụng

Use case đọc và cập nhật `events`, chỉ đọc `venues` để lấy khóa, ghi `outbox_messages`, ghi một entry audit qua `IAuditLogService.WriteInTransactionAsync`, và chỉ đọc `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` khi kiểm tra snapshot. Trên `events`, khóa chính `Id` (`uuid`) là điều kiện khoá `FOR UPDATE`; `VenueId` (`uuid`, `NULL`) xác định bản ghi `venues` cần khoá trước; `Status` (`varchar(32)`, `NOT NULL`) được chuyển sang `Published` khi duyệt hoặc `Rejected` khi từ chối; `ApprovedAt` (`timestamptz`, `NULL`) chỉ được đặt khi duyệt; `UpdatedAt` (`timestamptz`, `NOT NULL`) vừa được cập nhật vừa là mốc so sánh `ExpectedUpdatedAt`; `Currency` (`varchar(10)`, `NOT NULL`) được đọc để kiểm tra cấu hình thanh toán; `OrganizerId` (`uuid`, `NOT NULL`) được ghi vào metadata audit. Trên `venues`, use case chỉ đọc khóa chính `Id` (`uuid`) trong câu `SELECT ... FOR UPDATE`; bảng này không bị thay đổi. `outbox_messages` nhận đúng một bản ghi với `Type` là `event.published` hoặc `event.rejected`, gồm `Id`, `ResourceType`, `ResourceId`, `Payload`, `CreatedAt`; danh sách cột đầy đủ **Cần xác nhận**. Entry audit được ghi qua `IAuditLogService.WriteInTransactionAsync` với `actorId = ReviewerId`, action `catalog.event.approve` hoặc `catalog.event.reject`, resource type `event`, resource id là `EventId` dạng không gạch, metadata `organizerId` và `reason`; tên bảng và tên cột của bảng audit **Cần xác nhận** vì use case không đọc trực tiếp bảng này. Bốn bảng `map_versions`, `map_sections`, `map_rows`, `map_seat_definitions` chỉ được đọc khi kiểm tra snapshot, không bị ghi. Về bất biến, database bảo đảm `events.OrganizationId → organizations(id)` là FK thật với `ON DELETE RESTRICT`, và `Status`, `ApprovedAt`, `UpdatedAt` đều `NOT NULL` hoặc có nullable tường minh; còn quy tắc chỉ `PendingReview` mới được duyệt hay từ chối, quy tắc audit và outbox phải nằm trong cùng transaction với thay đổi trạng thái, và quy tắc hạng vé `Unconfigured` bị chặn khi duyệt đều do aggregate và mã nguồn cưỡng chế, không phải do ràng buộc cột.

### 5. API và phân quyền

Use case có một endpoint duy nhất: `POST /api/catalog/events/{id}/review`, do `EventsController.ReviewEvent` tiếp nhận rồi chuyển cho `ReviewEventCommandHandler.HandleAsync`. Quyền truy cập được kiểm bằng `RequirePermission("catalog.events.approve.global")` kết hợp policy `PrivilegedMfa`, tức phiên đăng nhập phải đạt yêu cầu MFA đặc quyền; ngoài ra còn cần xác thực và ngữ cảnh tổ chức. Body là `ReviewEventRequest` gồm `Approve` (bool), `Reason` (string?, có thể rỗng) và `ExpectedUpdatedAt` (DateTime?). Thành công trả `200 OK` với `ApiResponse<EventDto>` và thông điệp `Event approved.` hoặc `Event rejected.`. Các lỗi có thể xảy ra: `401` khi chưa đăng nhập; `403` khi thiếu quyền hoặc phiên chưa qua MFA đặc quyền; `404` `EventNotFound` khi không thấy sự kiện; `409` `EventNotPublishable` khi sự kiện không ở `PendingReview`, khi `ExpectedUpdatedAt` không khớp (thông điệp "Event changed; reload before reviewing."), hoặc khi snapshot không hợp lệ; `400` `ValidationError` khi dữ liệu không hợp lệ hoặc lỗi miền khi duyệt. Về đồng thời, use case dùng optimistic locking ở mức ứng dụng: `ExpectedUpdatedAt` được so sánh với `UpdatedAt` đã làm tròn tới microsecond, và cơ chế khoá bi quan bổ sung bằng cách khoá `venues` trước rồi `events` bằng `FOR UPDATE` để tránh deadlock với luồng lưu sơ đồ. Khi PostgreSQL trả `40001` hoặc `40P01`, hệ thống thử lại tối đa 2 lần; mọi ngoại lệ khác gọi `RollbackAsync`. Use case không hỗ trợ retry ở mức HTTP, nên client phải gửi lại yêu cầu sau khi tải lại bản ghi mới nhất.

---

## Ghi chú chung

- Các câu SQL trong tài liệu là **tương đương/minh hoạ**, không phải SQL được ghi lại từ runtime; project dùng EF Core và truy vấn bằng LINQ/`FromSqlInterpolated`.
- Ràng buộc FK thật sự tồn tại trong database: `events.OrganizationId → organizations(id)`, `venues.OrganizationId → organizations(id)`. Các tham chiếu `VenueId`, `BannerMediaId`, `OrganizerLogoMediaId` là tham chiếu mềm.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.