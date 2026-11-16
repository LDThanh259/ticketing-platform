# Báo cáo chức năng — UC07-01: Tìm kiếm, lọc và duyệt danh sách sự kiện

## 1. Tóm tắt chức năng

Khách chưa đăng nhập lấy danh sách sự kiện công khai bằng từ khóa, bộ lọc và phân trang. API chỉ trả event `Published` hoặc `Completed`, kèm category, show và ticket type; không ghi database và không gọi dịch vụ ngoài. Mỗi trang tối đa 100 event.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC07-01 |
| UC Name | Tìm kiếm, lọc và duyệt danh sách sự kiện |
| Description | Tìm và lấy một trang event public theo query string. |
| Actor(s) | Khách ẩn danh hoặc hệ thống tích hợp. |
| Priority | Must have |
| Trigger | `GET /api/catalog/events` |
| Pre-Condition(s) | - API Catalog hoạt động.<br>- Database Catalog truy vấn được. |
| Post-Condition(s) | - Trả danh sách và metadata phân trang.<br>- Không thay đổi dữ liệu database. |
| Basic Flow | 1. Client gửi query string tìm kiếm/lọc và thông tin trang.<br>2. API chuẩn hóa filter, clamp `page` từ 1 và `pageSize` trong khoảng 1–100.<br>3. Database lọc event public, đếm kết quả, lấy trang và các quan hệ category/show/ticket type.<br>4. API ánh xạ `PublicEventDto` và trả HTTP 200. |
| Alternative Flow | - Không có kết quả: trả `items=[]`, `totalCount=0`.<br>- `uncategorized=true`: chỉ lấy event chưa có category assignment; bỏ qua filter category.<br>- `sort=trending`: ưu tiên event có ticket type `OnSale`; sau đó `StartAt` tăng dần, `Id` tăng dần.<br>- Sort khác `trending`: `StartAt` giảm dần, `Id` tăng dần. |
| Exception Flow | - `from` hoặc `to` không bind được thành ngày: HTTP 400.<br>- Giá trị `page`/`pageSize` ngoài giới hạn được clamp, không trả lỗi.<br>- Lỗi database: trả lỗi hệ thống; body phụ thuộc cấu hình lỗi chung của API. |
| Business Rule(s) | - Chỉ lấy event `Published` hoặc `Completed`.<br>- `q` tìm chuỗi con trong title, category slug và category legacy.<br>- Hỗ trợ `category`, danh sách `categories` phân cách bằng dấu phẩy và `categorySlug` legacy.<br>- `featured=true` chỉ lấy event featured.<br>- `from` đổi sang UTC rồi lọc `StartAt >= from`; `to` đổi thành đầu ngày kế tiếp UTC rồi lọc `StartAt < toExclusive`.<br>- Response bỏ show `Cancelled`, giữ show `Completed`; ticket type không bị lọc theo trạng thái bán. |
| Non-Functional Requirement | - API cho phép anonymous access.<br>- Filter, count và pagination chạy phía database; dùng `AsNoTracking` và `AsSplitQuery`.<br>- `q` là tìm chuỗi con, không phải full-text search; cần theo dõi query plan khi dữ liệu lớn.<br>- Thời gian gửi không kèm timezone: cần xác nhận cách diễn giải tại runtime. |

## 3. Sequence diagram

![UC07-01 — Tìm kiếm, lọc và duyệt danh sách sự kiện](../diagrams/sequence/by-usecase/seq-UC07-01.png)

File chỉnh sửa: [seq-UC07-01.drawio](../diagrams/sequence/by-usecase/seq-UC07-01.drawio).

## 4. Bảng dữ liệu liên quan

Schema PostgreSQL trong module Catalog. Tên cột giữ theo mapping EF; dấu `NULL` thể hiện cột nullable. API đọc toàn bộ mapped entity cho các bảng dưới đây; không ghi bảng nào.

### `public.events` — thông tin và trạng thái event

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| `Id` | uuid | ID event | PK, NOT NULL |
| `Title` | varchar(300) | Tên event | NOT NULL |
| `Description` | varchar(4000) NULL | Mô tả | NULL được phép |
| `Category` | varchar(100) NULL | Category legacy | NULL được phép |
| `Mode` | varchar(32) | Hình thức tổ chức | NOT NULL; enum lưu dạng chuỗi |
| `VenueId` | uuid NULL | ID venue | NULL được phép; không có FK trong mapping event |
| `BannerMediaId` | uuid NULL | ID banner | NULL được phép; không có FK trong mapping event |
| `BannerMobileMediaId` | uuid NULL | ID banner mobile | NULL được phép; không có FK trong mapping event |
| `DeliveryMode` | varchar(32) NULL | Hình thức giao vé | NULL được phép |
| `RefundPolicy` | varchar(32) NULL | Chính sách hoàn vé | NULL được phép |
| `SupportContactName` | varchar(300) NULL | Tên liên hệ hỗ trợ | NULL được phép |
| `SupportContactPhone` | varchar(50) NULL | Số liên hệ hỗ trợ | NULL được phép |
| `SeoKeywords` | varchar(500) NULL | Từ khóa SEO | NULL được phép |
| `BankName` | varchar(200) NULL | Ngân hàng | NULL được phép |
| `BankAccountNumber` | varchar(100) NULL | Số tài khoản | NULL được phép |
| `BankAccountHolder` | varchar(300) NULL | Chủ tài khoản | NULL được phép |
| `BankBranch` | varchar(300) NULL | Chi nhánh | NULL được phép |
| `OrganizerName` | varchar(300) NULL | Tên ban tổ chức | NULL được phép |
| `OrganizerInfo` | varchar(1000) NULL | Thông tin ban tổ chức | NULL được phép |
| `OrganizerLogoMediaId` | uuid NULL | ID logo | NULL được phép; không có FK trong mapping event |
| `Currency` | varchar(10) | Currency giá vé | NOT NULL; DEFAULT `USD` |
| `OrganizerId` | uuid | ID organizer | NOT NULL; index |
| `OrganizationId` | uuid | ID organization | NOT NULL; index |
| `StartAt` | timestamptz | Thời điểm bắt đầu | NOT NULL; index cùng Status |
| `EndAt` | timestamptz | Thời điểm kết thúc | NOT NULL |
| `Status` | varchar(32) | Trạng thái event | NOT NULL; enum lưu dạng chuỗi; index cùng StartAt và IsFeatured |
| `IsFeatured` | boolean | Event nổi bật | NOT NULL; DEFAULT `false` |
| `ApprovedAt` | timestamptz NULL | Thời điểm duyệt | NULL được phép |
| `CancelReason` | varchar(1000) NULL | Lý do hủy/từ chối | NULL được phép |
| `CreatedAt` | timestamptz | Thời điểm tạo | NOT NULL |
| `UpdatedAt` | timestamptz | Thời điểm cập nhật | NOT NULL |

### `public.event_categories` — danh mục chuẩn hóa

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| `Id` | uuid | ID category | PK, NOT NULL |
| `Slug` | varchar(100) | Mã category | NOT NULL, UNIQUE |
| `Name` | varchar(200) | Tên category | NOT NULL |
| `IsActive` | boolean | Trạng thái sử dụng | NOT NULL |
| `SortOrder` | integer | Thứ tự trong response | NOT NULL; index cùng IsActive |
| `CreatedAt` | timestamptz | Thời điểm tạo | NOT NULL |
| `UpdatedAt` | timestamptz | Thời điểm cập nhật | NOT NULL |

### `public.event_category_assignments` — bảng nối event/category

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| `EventId` | uuid | Event được gán | NOT NULL; PK ghép; FK → `events.Id`, CASCADE |
| `CategoryId` | uuid | Category được gán | NOT NULL; PK ghép; FK → `event_categories.Id`, CASCADE; index |

### `public.shows` — suất diễn của event

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| `Id` | uuid | ID show | PK, NOT NULL |
| `EventId` | uuid | Event sở hữu show | NOT NULL; FK → `events.Id`; index riêng và cùng StartAt |
| `StartAt` | timestamptz | Bắt đầu | NOT NULL |
| `EndAt` | timestamptz | Kết thúc | NOT NULL |
| `Status` | varchar(32) | Trạng thái show | NOT NULL; enum lưu dạng chuỗi |
| `MapVersionId` | uuid NULL | ID map version | NULL được phép; index; không có FK trong mapping Catalog |
| `CreatedAt` | timestamptz | Thời điểm tạo | NOT NULL |
| `UpdatedAt` | timestamptz | Thời điểm cập nhật | NOT NULL |

### `public.ticket_types` — hạng vé của show

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| `Id` | uuid | ID hạng vé | PK, NOT NULL |
| `ShowId` | uuid | Show sở hữu hạng vé | NOT NULL; FK → `shows.Id`; index |
| `SeatMapSectionId` | uuid NULL | Section ghế | NULL được phép; index; UNIQUE cùng ShowId |
| `Name` | varchar(200) | Tên hạng vé | NOT NULL |
| `Price` | numeric(18,2) | Giá | NOT NULL |
| `Capacity` | integer | Sức chứa | NOT NULL |
| `MinPerOrder` | integer | Số lượng tối thiểu mỗi order | NOT NULL |
| `MaxPerOrder` | integer | Số lượng tối đa mỗi order | NOT NULL |
| `Description` | varchar(1000) NULL | Mô tả | NULL được phép |
| `ImageMediaId` | uuid NULL | ID ảnh | NULL được phép; không có FK trong mapping Catalog |
| `SaleStartAt` | timestamptz | Bắt đầu bán | NOT NULL |
| `SaleEndAt` | timestamptz | Kết thúc bán | NOT NULL |
| `Status` | varchar(32) | Trạng thái hạng vé | NOT NULL; enum lưu dạng chuỗi |
| `Revision` | integer | Revision | NOT NULL; DEFAULT `1` |
| `CreatedAt` | timestamptz | Thời điểm tạo | NOT NULL |
| `UpdatedAt` | timestamptz | Thời điểm cập nhật | NOT NULL |

Quan hệ: `events 1—N shows`; `shows 1—N ticket_types`; `events N—N event_categories` qua `event_category_assignments`. API chỉ trả `VenueId`/media IDs, không đọc bảng venue/media. Domain kiểm tra `EndAt > StartAt` và giới hạn giá/số lượng; các kiểm tra này không phải DB CHECK trong mapping Catalog.

## 5. Mapping hành động người dùng và database

### 5.1 Tìm kiếm, lọc và phân trang → `GET /api/catalog/events`

Request mẫu: `GET /api/catalog/events?q=music&categories=live-music,workshop&from=2026-11-01&to=2026-11-30&featured=true&sort=trending&page=1&pageSize=20`.

**Chuẩn hóa:** tách/trim `categories`, thêm `category`, chỉ dùng `categorySlug` khi chưa có category khác; chuyển slug và sort thành chữ thường. `uncategorized=true` xóa filter category. Chưa truy cập DB.

**Đếm kết quả:** đọc `events`; filter category/từ khóa đọc thêm `event_category_assignments` và `event_categories`. Chỉ đếm `Published`/`Completed`.

```sql
SELECT COUNT(*)
FROM public.events AS e
WHERE e."Status" IN ('Published', 'Completed')
  AND (@q IS NULL OR lower(e."Title") LIKE '%' || @q || '%'
    OR EXISTS (
      SELECT 1
      FROM public.event_category_assignments AS a
      JOIN public.event_categories AS c ON c."Id" = a."CategoryId"
      WHERE a."EventId" = e."Id" AND c."Slug" LIKE '%' || @q || '%'
    )
    OR lower(e."Category") LIKE '%' || @q || '%')
  AND (@category_filter_is_empty OR EXISTS (
      SELECT 1
      FROM public.event_category_assignments AS a
      JOIN public.event_categories AS c ON c."Id" = a."CategoryId"
      WHERE a."EventId" = e."Id" AND c."Slug" = ANY(@category_slugs)
    ) OR lower(e."Category") = ANY(@legacy_category_names))
  AND (NOT @uncategorized OR NOT EXISTS (
      SELECT 1 FROM public.event_category_assignments AS a
      WHERE a."EventId" = e."Id"))
  AND (NOT @featured OR e."IsFeatured")
  AND (@from_utc IS NULL OR e."StartAt" >= @from_utc)
  AND (@to_exclusive_utc IS NULL OR e."StartAt" < @to_exclusive_utc);
```

**Lấy trang:** đọc event theo cùng điều kiện, áp dụng sort và `LIMIT/OFFSET`; đọc thêm categories, shows và ticket types bằng split queries.

```sql
-- sort khác "trending"
SELECT e.* FROM public.events AS e
WHERE /* cùng điều kiện lọc ở COUNT(*) */
ORDER BY e."StartAt" DESC, e."Id" ASC
LIMIT @page_size OFFSET (@page - 1) * @page_size;

-- sort="trending"
SELECT e.* FROM public.events AS e
WHERE /* cùng điều kiện lọc ở COUNT(*) */
ORDER BY EXISTS (
  SELECT 1 FROM public.shows AS s
  JOIN public.ticket_types AS t ON t."ShowId" = s."Id"
  WHERE s."EventId" = e."Id" AND t."Status" = 'OnSale'
) DESC, e."StartAt" ASC, e."Id" ASC
LIMIT @page_size OFFSET (@page - 1) * @page_size;

SELECT a.*, c.* FROM public.event_category_assignments AS a
JOIN public.event_categories AS c ON c."Id" = a."CategoryId"
WHERE a."EventId" = ANY(@event_ids);
SELECT s.* FROM public.shows AS s WHERE s."EventId" = ANY(@event_ids);
SELECT t.* FROM public.ticket_types AS t WHERE t."ShowId" = ANY(@show_ids);
```

SQL trên diễn tả điều kiện và các bảng được đọc; EF/Npgsql có thể sinh alias/subquery và cách truyền ID khác. Mapper sắp category theo `SortOrder`, loại show `Cancelled`, giữ show `Completed`, rồi trả `ApiResponse<PagedResult<PublicEventDto>>` gồm `items`, `totalCount`, `pageNumber`, `pageSize`, `totalPages`, `hasNext`, `hasPrevious`.

**Transaction và kết quả:** chỉ SELECT, không có INSERT/UPDATE/DELETE, `SaveChanges`, row lock hay transaction tường minh. Count và lấy trang là các lần đọc riêng; split queries không được code bao bởi một transaction. Thành công trả HTTP 200; lỗi query không để lại thay đổi DB nên không có dữ liệu để rollback.
