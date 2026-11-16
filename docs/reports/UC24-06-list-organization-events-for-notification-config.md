# UC24-06 — Chọn sự kiện thuộc tổ chức để cấu hình

## Tóm tắt chức năng

Organizer có EventTemplates permission trong organization hiện tại lấy danh sách event để chọn scope event-specific. Notification controller gọi CatalogEventReader theo X-Organization-Id và project EventId/Title. Notification database không bị truy cập; Catalog sắp event theo StartAt tăng dần.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC24-06 |
| Tên | Chọn sự kiện thuộc tổ chức để cấu hình |
| Mô tả | Liệt kê event trong organization hiện hành để chọn cấu hình. |
| Actors | Organizer owner/member có NotificationPermissions.EventTemplates. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Organizer mở lựa chọn event trong notification config. |
| Preconditions | Đã xác thực; X-Organization-Id hợp lệ; có EventTemplates permission trong organization. |
| Postconditions | Trả EventId/Title của event trong organization. |
| Basic flow | 1. Resolve capabilities. 2. Yêu cầu EventTemplates. 3. Lấy organization ID. 4. Gọi CatalogEventReader list-by-organization. 5. Trả EventId/Title. |
| Alternative flow | Không có event thì trả danh sách rỗng. |
| Exception flow | 401 user không xác định; 403 thiếu quyền/header; lỗi Catalog reader qua pipeline. |
| Business rules | Catalog lọc event theo OrganizationId. Event ownership vẫn được kiểm tra lại khi đọc/lưu cấu hình EventSpecific. |
| Non-functional requirements | Read-only qua contract liên module; Notification không truy vấn Catalog trực tiếp. |

## Sequence diagram

![SEQ-UC24-06 — Chọn sự kiện thuộc tổ chức để cấu hình](../diagrams/sequence/by-usecase/seq-UC24-06.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC24-06.drawio)

## Bảng dữ liệu liên quan

Không có bảng Notification được đọc/ghi. CatalogEventReader.ListByOrganizationAsync đọc Catalog Events theo OrganizationId, sắp StartAt, project EventId/Title/OrganizationId/BannerMediaId. Schema vật lý thuộc Catalog; Notification nhận DTO qua ICatalogEventReader. Identity permission check ngoài module.

## Mapping hành động người dùng và database

### 1. Chọn sự kiện thuộc tổ chức để cấu hình

- **Handler:** `NotificationConfigController.GetEvents` → `ICatalogEventReader.ListByOrganizationAsync`.
- **Access:** `[Authorize]`; `NotificationPermissions.EventTemplates` cho organization trong `X-Organization-Id`.
- **Request:** `GET /api/notification-config/events`.
- **Response:** 200 `ApiResponse<List<NotificationConfigEventDto>>` gồm EventId/Title.
- **Errors:** 401 user không xác định; 403 thiếu permission hoặc organization context.
- **Database behavior theo thứ tự:** Resolve permission, lấy organization header, gọi Catalog reader. Query Catalog lọc OrganizationId và sort StartAt; Notification không chạy SQL/DML.

SQL tương đương với query của Catalog adapter:

```sql
SELECT "Id", "Title", "OrganizationId", "BannerMediaId"
FROM "Events" WHERE "OrganizationId" = :organization_id
ORDER BY "StartAt";
```
