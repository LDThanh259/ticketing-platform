# Đặc tả backend — Nhóm 07: Khám phá sự kiện và chọn vé

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 6 UC của nhóm 07 theo catalog đã đóng băng. Cả 6 UC đều **chỉ đọc** phía server
(không có DML); riêng UC07-08 và UC07-09 là thao tác chọn ở client, chỉ phát sinh một lời gọi
`POST /api/booking/holds` thuộc UC11-01.

## Sơ đồ use case của nhóm

![Use case diagram nhóm 07 — Khám phá sự kiện và chọn vé](uc-07-1-kham-pha-su-kien.png)

*Nguồn: trang `07.1 · Khám phá sự kiện và chọn vé` (trang 12/42) trong [uc-full-he-thong.drawio](../../diagrams/usecase/uc-full-he-thong.drawio).*

---

## UC07-01 — Tìm kiếm, lọc và duyệt danh sách sự kiện

### 1. Tóm tắt chức năng

Use case cho phép khách chưa đăng nhập hoặc người mua vé tra cứu danh sách sự kiện đã công bố, kèm điều kiện lọc theo từ khoá, danh mục, khoảng thời gian và trạng thái nổi bật. Hệ thống chỉ trả về sự kiện ở trạng thái `Published` hoặc `Completed`, phân trang và sắp xếp ngay trong database, không tải toàn bộ danh sách về bộ nhớ. Thao tác là đọc thuần, không ghi dữ liệu và không cần đăng nhập.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-01 |
| Tên | Tìm kiếm, lọc và duyệt danh sách sự kiện |
| Mô tả | Khách tra cứu danh sách sự kiện công khai có hỗ trợ tìm kiếm, lọc danh mục, lọc theo ngày, lọc nổi bật và phân trang phía server. |
| Tác nhân | Khách chưa đăng nhập, Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Không yêu cầu đăng nhập. Không có tiền điều kiện về dữ liệu. |
| Hậu điều kiện | Trả về một trang kết quả `PagedResult<PublicEventDto>` gồm danh sách sự kiện, tổng số bản ghi, số trang và kích thước trang. Không thay đổi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/catalog/events` kèm các tham số lọc tuỳ chọn.<br>2. Controller đọc `q`, `category`, `categories`, `categorySlug`, `from`, `to`, `featured`, `uncategorized`, `sort`, `page`, `pageSize`.<br>3. `ParseCategorySlugs` gộp `categories` (tách theo dấu phẩy), `category`, rồi tới `categorySlug` cũ.<br>4. `PublicEventQueries.SearchPublicEventsAsync` chuẩn hoá: `page = max(1, page)`, `pageSize` giới hạn `[1, 100]`, slug đưa về chữ thường và khử trùng lặp, `sort` đưa về chữ thường; nếu `uncategorized = true` thì bỏ toàn bộ slug danh mục.<br>5. Repository dựng truy vấn trên `events` với `AsNoTracking`, lọc `Status ∈ {Published, Completed}`.<br>6. Áp dụng lần lượt các điều kiện: `q`, danh mục, `uncategorized`, `featured`, `from`, `to`.<br>7. Đếm tổng số bản ghi bằng `LongCountAsync` (chạy trong database).<br>8. Sắp xếp theo `sort`, sau đó `Skip/Take` theo trang.<br>9. Nạp kèm `CategoryAssignments.Category`, `Shows.TicketTypes` bằng `AsSplitQuery`.<br>10. Chuyển sang `PublicEventDto` và trả `200 OK`. |
| Luồng thay thế | A1. `sort = "trending"`: sắp xếp theo mức độ có hạng vé đang mở bán, sau đó theo `StartAt` tăng dần.<br>A2. `sort` rỗng hoặc giá trị khác: sắp xếp `StartAt` giảm dần.<br>A3. `uncategorized = true` và có gửi `category`/`categories`: phần danh mục bị bỏ qua, chỉ lọc "chưa phân loại".<br>A4. `pageSize` > 100: bị giới hạn về 100; `pageSize` < 1: nâng về 1; `page` < 1: nâng về 1.<br>A5. `to` là một ngày: hệ thống chuyển thành mốc kết thúc exclusive là 00:00 của ngày hôm sau. |
| Luồng ngoại lệ | E1. Kết quả rỗng: trả về danh sách rỗng với `totalCount = 0`, không phải lỗi.<br>E2. Tham số sai kiểu (ví dụ `page` không phải số): framework trả 400.<br>E3. Không có ngoại lệ nghiệp vụ nào khác — use case không phụ thuộc phiên đăng nhập và không ghi dữ liệu. |
| Quy tắc nghiệp vụ | R1. Chỉ sự kiện `Published` hoặc `Completed` mới xuất hiện ở API công khai.<br>R2. `pageSize` bị giới hạn cứng 100 bất kể client truyền gì, chống response không giới hạn.<br>R3. Slug danh mục được chuẩn hoá về chữ thường và khử trùng lặp trước khi lọc.<br>R4. `uncategorized = true` loại bỏ mọi điều kiện danh mục.<br>R5. `to` được hiểu là "hết ngày", nên chuyển thành `< ngày_hôm_sau` để bao gồm trọn ngày.<br>R6. Việc lọc, đếm, sắp xếp và phân trang đều chạy trong database; không tải toàn bộ danh sách.<br>R7. `q` là so khớp dạng chứa (contains), không phân biệt hoa thường, trên tiêu đề, slug danh mục và tên danh mục cũ. |
| Yêu cầu phi chức năng | P1. Truy vấn không tracking (`AsNoTracking`) vì là luồng chỉ đọc.<br>P2. Dùng `AsSplitQuery` khi nạp kèm danh mục và hạng vé để tránh explosion của join.<br>P3. Không có cam kết hiệu năng cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC07-01 — Tìm kiếm, lọc và duyệt danh sách sự kiện](../../diagrams/sequence/by-usecase/seq-UC07-01.png)

*File nguồn: [seq-UC07-01.drawio](../../diagrams/sequence/by-usecase/seq-UC07-01.drawio) — 12 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — bảng chính, chỉ đọc.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK, khoá sắp xếp phụ |
| `Title` | `varchar(300)` | NOT NULL, điều kiện `q` |
| `Category` | `varchar(100)` | NULL, tên danh mục cũ, điều kiện `q` và lọc danh mục |
| `Status` | `varchar(32)` | NOT NULL, lọc `Published`/`Completed` |
| `StartAt` | `timestamptz` | NOT NULL, điều kiện `from`/`to` và khoá sắp xếp |
| `IsFeatured` | `boolean` | NOT NULL DEFAULT `false`, điều kiện `featured` |
| `Mode` | `varchar(32)` | NOT NULL |
| `VenueId` | `uuid` | NULL |

**`event_categories`** — danh mục chuẩn, đọc gián tiếp qua quan hệ gán.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `Slug` | `varchar(100)` | NOT NULL, UNIQUE index `IX_event_categories_Slug` |
| `Name` | `varchar(200)` | NOT NULL |
| `IsActive` | `boolean` | NOT NULL |
| `SortOrder` | `integer` | NOT NULL |

**`event_category_assignments`** — bảng nối sự kiện ↔ danh mục.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `EventId` | `uuid` | NOT NULL, PK, FK → `events(Id)` ON DELETE CASCADE |
| `CategoryId` | `uuid` | NOT NULL, PK, FK → `event_categories(Id)` ON DELETE CASCADE |

**`shows`**, **`ticket_types`** — đọc gián tiếp qua `Include` để dựng `PublicEventDto` và để
hàm sắp xếp `trending` kiểm tra hạng vé đang mở bán (`Status = OnSale`).

Quan hệ: `event_category_assignments.EventId → events.Id`, `event_category_assignments.CategoryId → event_categories.Id`.
`events.VenueId` là tham chiếu mềm tới `venues.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/catalog/events

- **Method/đường dẫn:** `GET /api/catalog/events`
- **Handler:** `EventsController.GetPublicEvents` → `PublicEventQueries.SearchPublicEventsAsync` → `CatalogRepository.SearchPublicEventsAsync`
- **Quyền truy cập:** `[AllowAnonymous]` — không yêu cầu đăng nhập.
- **Request (query):** `q`, `category`, `categories`, `categorySlug`, `from`, `to`, `featured`, `uncategorized`, `sort`, `page` (mặc định 1), `pageSize` (mặc định 20).
- **Response:** `200 OK` với `ApiResponse<PagedResult<PublicEventDto>>`.
- **Lỗi:** 400 khi tham số không đúng kiểu. Không có lỗi nghiệp vụ.

Các bước theo thứ tự:

1. **Chuẩn hoá danh mục (trong bộ nhớ).**

```csharp
// Tương đương: bước 1
values = (categories ?? "").Split(',', RemoveEmptyEntries | TrimEntries);
if (category không rỗng) values.Insert(0, category);
if (values.Count == 0 && categorySlug không rỗng) values.Add(categorySlug);
```

2. **Chuẩn hoá tham số.** `page = max(1, page)`; `pageSize = clamp(pageSize, 1, 100)`; slug `trim` + `ToLowerInvariant` + `Distinct`; `sort` = `trim().ToLowerInvariant()`; nếu `uncategorized` thì `CategorySlugs = []`.
3. **Dựng truy vấn nền (chỉ đọc).**

```sql
-- Tương đương: bước 3
SELECT * FROM events
WHERE "Status" IN ('Published', 'Completed');
```

4. **Áp điều kiện `q`.**

```sql
-- Tương đương: bước 4
AND (LOWER(e."Title") LIKE '%' || :q || '%'
     OR EXISTS (SELECT 1 FROM event_category_assignments ea
                JOIN event_categories ec ON ec."Id" = ea."CategoryId"
                WHERE ea."EventId" = e."Id" AND LOWER(ec."Slug") LIKE '%' || :q || '%')
     OR (e."Category" IS NOT NULL AND LOWER(e."Category") LIKE '%' || :q || '%'))
```

5. **Áp điều kiện danh mục.** Mỗi slug được ánh xạ sang tập tên cũ (`LegacyCategoryNames`), sau đó lọc theo slug trong bảng gán hoặc tên cũ trong `events.Category`.

```sql
-- Tương đương: bước 5
AND (EXISTS (SELECT 1 FROM event_category_assignments ea
             WHERE ea."EventId" = e."Id" AND ea."CategoryId" IN
                   (SELECT "Id" FROM event_categories WHERE "Slug" = ANY(:slugs)))
     OR LOWER(e."Category") IN :legacyNames)
```

6. **Áp `uncategorized`, `featured`, `from`, `to`.**

```sql
-- Tương đương: bước 6
AND NOT EXISTS (SELECT 1 FROM event_category_assignments ea WHERE ea."EventId" = e."Id")   -- uncategorized
AND e."IsFeatured" = true                                                                    -- featured
AND e."StartAt" >= :fromUtc                                                                  -- from
AND e."StartAt" <  :toDatePlusOneDayUtc                                                      -- to
```

7. **Đếm tổng.**

```sql
-- Tương đương: bước 7
SELECT count(*) FROM events e WHERE /* toàn bộ điều kiện ở trên */;
```

8. **Sắp xếp.**

```sql
-- Tương đương: bước 8 (mặc định)
ORDER BY e."StartAt" DESC, e."Id" ASC

-- Tương đương: bước 8 (sort = trending)
ORDER BY (EXISTS (SELECT 1 FROM shows s JOIN ticket_types t ON t."ShowId" = s."Id"
                  WHERE s."EventId" = e."Id" AND t."Status" = 'OnSale')) DESC,
         e."StartAt" ASC, e."Id" ASC
```

9. **Phân trang và nạp kèm.**

```sql
-- Tương đương: bước 9
SELECT * FROM events e
WHERE /* điều kiện */
ORDER BY /* sắp xếp */
OFFSET :skip ROWS FETCH NEXT :pageSize ROWS ONLY;

SELECT * FROM event_category_assignments WHERE "EventId" = ANY(:ids);
SELECT * FROM event_categories WHERE "Id" = ANY(:categoryIds);
SELECT * FROM shows WHERE "EventId" = ANY(:ids);
SELECT * FROM ticket_types WHERE "ShowId" = ANY(:showIds);
```

10. **Đóng gói kết quả.** `PagedResult<PublicEventDto>(items, totalCount, page, pageSize)`. Không có lệnh ghi nào trong toàn bộ use case.

---

## UC07-02 — Xem chi tiết sự kiện công khai

### 1. Tóm tắt chức năng

Use case cho phép khách xem đầy đủ thông tin một sự kiện đã công bố: tiêu đề, mô tả, thời gian, địa điểm, hạng vé và suất diễn kèm giá. Hệ thống nạp aggregate sự kiện rồi kiểm tra trạng thái hiển thị công khai; nếu sự kiện không tồn tại hoặc không thuộc `Published`/`Completed`, hệ thống trả về cùng một mã lỗi 404 để không tiết lộ sự tồn tại của bản nháp. Thao tác chỉ đọc.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-02 |
| Tên | Xem chi tiết sự kiện công khai |
| Mô tả | Khách xem thông tin chi tiết của một sự kiện công khai, bao gồm suất diễn và hạng vé kèm giá. |
| Tác nhân | Khách chưa đăng nhập, Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Không yêu cầu đăng nhập. Sự kiện tồn tại và ở trạng thái hiển thị công khai. |
| Hậu điều kiện | Trả về `PublicEventDto` của sự kiện. Không thay đổi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/catalog/events/{id}`.<br>2. `PublicEventQueries.GetPublicEventAsync` gọi repository lấy aggregate theo `id`.<br>3. Không tìm thấy → ném `NotFoundException` với mã `EventNotFound`.<br>4. Kiểm tra `Status.IsPubliclyVisible()`; không hiển thị công khai → ném `NotFoundException` với cùng mã `EventNotFound`.<br>5. Chuyển aggregate sang `PublicEventDto` (gồm `shows` và `ticketTypes`).<br>6. Trả `200 OK` với `ApiResponse<PublicEventDto>`. |
| Luồng thay thế | A1. Sự kiện `Completed` vẫn xem được — trạng thái này vẫn thuộc nhóm hiển thị công khai.<br>A2. Sự kiện `Draft`, `PendingReview`, `Rejected`, `Cancelled` bị trả về 404 giống như không tồn tại. |
| Luồng ngoại lệ | E1. `id` rỗng hoặc không đúng định dạng GUID → 400 do ràng buộc route.<br>E2. Không tồn tại → 404 `EventNotFound`.<br>E3. Tồn tại nhưng không công khai → 404 `EventNotFound` ("Event {id} is not public."). |
| Quy tắc nghiệp vụ | R1. Chỉ sự kiện `Published`/`Completed` mới xem được ở API công khai.<br>R2. Không phân biệt "không tồn tại" và "không công khai" trong phản hồi, tránh lộ thông tin bản nháp.<br>R3. Chi tiết trả về gồm cả danh sách suất diễn và hạng vé để client dựng trang chi tiết trong một request.<br>R4. Giá hiển thị theo tiền tệ của sự kiện; mọi hạng vé trong cùng sự kiện dùng chung một tiền tệ. |
| Yêu cầu phi chức năng | P1. Không yêu cầu xác thực, không đọc phiên đăng nhập.<br>P2. Không có cam kết hiệu năng cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC07-02 — Xem chi tiết sự kiện công khai](../../diagrams/sequence/by-usecase/seq-UC07-02.png)

*File nguồn: [seq-UC07-02.drawio](../../diagrams/sequence/by-usecase/seq-UC07-02.drawio) — 13 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — chỉ đọc, là aggregate gốc.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK, điều kiện tra cứu |
| `Title` | `varchar(300)` | NOT NULL |
| `Description` | `varchar(4000)` | NULL |
| `Category` | `varchar(100)` | NULL |
| `Mode` | `varchar(32)` | NOT NULL — quyết định có dùng sơ đồ ghế hay không |
| `VenueId` | `uuid` | NULL |
| `Status` | `varchar(32)` | NOT NULL — điều kiện hiển thị công khai |
| `StartAt` / `EndAt` | `timestamptz` | NOT NULL |
| `Currency` | `varchar(10)` | NOT NULL DEFAULT `'USD'` |
| `VenueSnapshot` (5 cột `Venue*`) | `varchar` | NULL — snapshot địa điểm |
| `OrganizerName`, `OrganizerInfo`, `OrganizerLogoMediaId` | `varchar` / `uuid` | NULL |
| `BannerMediaId`, `BannerMobileMediaId` | `uuid` | NULL |
| `IsFeatured` | `boolean` | NOT NULL |
| `CreatedAt` / `UpdatedAt` | `timestamptz` | NOT NULL |

**`shows`** — đọc qua aggregate, dùng để dựng danh sách suất diễn.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `EventId` | `uuid` | NOT NULL, FK → `events(Id)` ON DELETE CASCADE |
| `StartAt` / `EndAt` | `timestamptz` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `MapVersionId` | `uuid` | NULL |

**`ticket_types`** — đọc qua aggregate, dùng để dựng hạng vé và giá.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` | `uuid` | NOT NULL, FK → `shows(Id)` |
| `SeatMapSectionId` | `uuid` | NULL |
| `Name` | `varchar(200)` | NOT NULL |
| `Price` | `numeric(18,2)` | NOT NULL |
| `Capacity` | `integer` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL |
| `SaleStartAt` / `SaleEndAt` | `timestamptz` | NOT NULL |

**`event_categories`** / **`event_category_assignments`** — đọc để trả về danh mục của sự kiện.

Quan hệ: `shows.EventId → events.Id`, `ticket_types.ShowId → shows.Id` (FK thật, cascade).

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/catalog/events/{id}

- **Method/đường dẫn:** `GET /api/catalog/events/{id}`
- **Handler:** `EventsController.GetPublicEvent` → `PublicEventQueries.GetPublicEventAsync`
- **Quyền truy cập:** `[AllowAnonymous]` — không yêu cầu đăng nhập.
- **Request (route):** `id` kiểu `Guid`.
- **Response:** `200 OK` với `ApiResponse<PublicEventDto>`.
- **Lỗi:** 400 (GUID không hợp lệ), 404 `EventNotFound`.

Các bước theo thứ tự:

1. **Đọc aggregate (chỉ đọc).**

```sql
-- Tương đương: bước 1
SELECT * FROM events WHERE "Id" = @id;
```

2. **Kiểm tra tồn tại.** `null` → `NotFoundException(EventNotFound, "Event {id} not found.")`.
3. **Kiểm tra hiển thị công khai.**

```csharp
// Tương đương: bước 3
if (!aggregate.Status.IsPubliclyVisible())
    throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {id} is not public.");
```

4. **Nạp quan hệ để dựng DTO.** Aggregate đã nạp kèm `Shows` → `TicketTypes` và `CategoryAssignments` → `Category` khi đọc.
5. **Đóng gói DTO.** `ToPublicDto()` sinh `PublicEventDto`; giá và tiền tệ lấy theo `events.Currency`.
6. **Kết thúc.** Không có lệnh ghi nào trong use case.

---

## UC07-03 — Xem sơ đồ ghế của suất diễn

### 1. Tóm tắt chức năng

Use case cho phép khách xem sơ đồ ghế bất biến đã gán cho một suất diễn, gồm khu vực, hàng, ghế và ảnh nền. Hệ thống chỉ trả sơ đồ khi sự kiện là offline, còn công khai, suất diễn chưa bị huỷ và đã được gán một phiên bản snapshot; nếu bất kỳ điều kiện nào không đạt, hệ thống trả 404 thay vì trả sơ đồ live có thể đang bị chỉnh sửa. Thao tác chỉ đọc.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-03 |
| Tên | Xem sơ đồ ghế của suất diễn |
| Mô tả | Khách xem sơ đồ ghế ở dạng snapshot bất biến của suất diễn, phục vụ chọn ghế trước khi giữ chỗ. |
| Tác nhân | Khách chưa đăng nhập, Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Không yêu cầu đăng nhập. Sự kiện offline, công khai; suất diễn không ở trạng thái `Cancelled`; suất diễn đã gán `MapVersionId`; snapshot tồn tại và thuộc đúng địa điểm của sự kiện. |
| Hậu điều kiện | Trả về `VenueMapDto` của snapshot. Không thay đổi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/catalog/shows/{showId}/map`.<br>2. `PublicEventQueries.GetPublicShowMapAsync` lấy aggregate sự kiện theo `showId`.<br>3. Không có sự kiện → 404 `EventNotFound` ("Show {showId} not found.").<br>4. Sự kiện không hiển thị công khai → 404 `EventNotFound` ("Show {showId} is not public.").<br>5. Không tìm thấy suất diễn trong aggregate → 404 `ShowNotFound`.<br>6. Nếu sự kiện không offline, hoặc thiếu `VenueId`, hoặc suất diễn `Cancelled`, hoặc chưa gán `MapVersionId` → trả `null`.<br>7. Đọc snapshot qua `IMapVersionReader.GetMapAsync(versionId)`.<br>8. Nếu snapshot không tồn tại hoặc `VenueId` của snapshot khác địa điểm của sự kiện → trả `null`.<br>9. Controller: `null` → 404 với mã `NotFound`, thông điệp "Show chưa có sơ đồ được gán.".<br>10. Có sơ đồ → `200 OK` với `ApiResponse<VenueMapDto>`. |
| Luồng thay thế | A1. Suất diễn đã huỷ: 404, không trả sơ đồ.<br>A2. Sự kiện online: 404 vì không có sơ đồ ghế.<br>A3. Suất diễn chưa gán snapshot: 404.<br>A4. Snapshot không còn thuộc địa điểm của sự kiện: 404. |
| Luồng ngoại lệ | E1. `showId` không đúng GUID → 400.<br>E2. Không tồn tại hoặc không công khai → 404 `EventNotFound`.<br>E3. Không có sơ đồ hợp lệ → 404 `NotFound`.<br>E4. Endpoint `/legacy-map` (sơ đồ live, chưa gán snapshot) **nằm ngoài phạm vi** use case này theo catalog (L1 — API thế hệ cũ). |
| Quy tắc nghiệp vụ | R1. Sơ đồ chỉ trả về ở dạng snapshot bất biến; không bao giờ trả sơ đồ live qua route này.<br>R2. Điều kiện bắt buộc: sự kiện `Offline` + có `VenueId` + suất diễn khác `Cancelled` + có `MapVersionId`.<br>R3. Snapshot phải thuộc đúng địa điểm của sự kiện; nếu không, coi như không có sơ đồ.<br>R4. Sự kiện phải hiển thị công khai (`Published`/`Completed`).<br>R5. Việc sinh snapshot thuộc UC09-07, không lặp lại ở đây. |
| Yêu cầu phi chức năng | P1. Đọc qua interface `IMapVersionReader`, không truy vấn trực tiếp bảng của module MapDefinition.<br>P2. Không có cam kết hiệu năng cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC07-03 — Xem sơ đồ ghế của suất diễn](../../diagrams/sequence/by-usecase/seq-UC07-03.png)

*File nguồn: [seq-UC07-03.drawio](../../diagrams/sequence/by-usecase/seq-UC07-03.drawio) — 43 message.*

### 4. Bảng dữ liệu liên quan

**`events`** — đọc để kiểm tra tính công khai và `Mode`.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `Mode` | `varchar(32)` | NOT NULL — phải là `Offline` |
| `VenueId` | `uuid` | NULL — phải có giá trị |
| `Status` | `varchar(32)` | NOT NULL — phải công khai |

**`shows`** — đọc để kiểm tra `MapVersionId` và trạng thái suất diễn.

| Cột | Kiểu | Ràng buộc / phục vụ |
|---|---|---|
| `Id` | `uuid` | PK |
| `EventId` | `uuid` | NOT NULL, FK → `events(Id)` |
| `Status` | `varchar(32)` | NOT NULL — phải khác `Cancelled` |
| `MapVersionId` | `uuid` | NULL — điều kiện bắt buộc để có sơ đồ |

**`map_versions`** — chỉ đọc qua `IMapVersionReader`.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK, là `MapVersionId` |
| `CatalogVenueId` | `uuid` | NOT NULL — phải khớp `events.VenueId` |
| `VersionNumber` | `integer` | NOT NULL |
| `SchemaVersion` | `integer` | NOT NULL |
| `SnapshotJson` | `jsonb` | NOT NULL — toàn bộ sơ đồ |
| `CreatedAt` | `timestamptz` | NOT NULL |
| `SourceEventId` | `uuid` | NULL |

**`map_sections`**, **`map_rows`**, **`map_seat_definitions`** — có thể được đọc tuỳ cách
`IMapVersionReader` dựng `VenueMapDto`; chi tiết **Cần xác nhận** vì use case không truy vấn trực tiếp.

Quan hệ: `shows.EventId → events.Id`; `shows.MapVersionId` và `map_versions.CatalogVenueId` là tham chiếu mềm.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/catalog/shows/{showId}/map

- **Method/đường dẫn:** `GET /api/catalog/shows/{showId}/map`
- **Handler:** `ShowsController.GetPublicShowMap` → `PublicEventQueries.GetPublicShowMapAsync`
- **Quyền truy cập:** `[AllowAnonymous]` — không yêu cầu đăng nhập.
- **Request (route):** `showId` kiểu `Guid`.
- **Response:** `200 OK` với `ApiResponse<VenueMapDto>`; 404 với `ApiResponse<VenueMapDto>.Fail(...)` khi không có sơ đồ.
- **Lỗi:** 400 (GUID sai), 404 `EventNotFound`, 404 `ShowNotFound`, 404 `NotFound`.

Các bước theo thứ tự:

1. **Đọc aggregate theo suất diễn (chỉ đọc).**

```sql
-- Tương đương: bước 1
SELECT e.*, s.*
FROM events e
JOIN shows s ON s."EventId" = e."Id"
WHERE s."Id" = @showId;
```

2. **Kiểm tra tồn tại và hiển thị công khai.** Không có aggregate → 404 `EventNotFound`; `Status` không công khai → 404 `EventNotFound`.
3. **Tìm suất diễn trong aggregate.** Không thấy → 404 `ShowNotFound`.
4. **Kiểm tra điều kiện có sơ đồ.**

```csharp
// Tương đương: bước 4
if (aggregate.Mode != EventMode.Offline
    || aggregate.VenueId is null
    || show.Status == ShowStatus.Cancelled
    || show.MapVersionId is not { } versionId)
{
    return null;   // controller sẽ trả 404
}
```

5. **Đọc snapshot (chỉ đọc).**

```sql
-- Tương đương: bước 5
SELECT "Id", "CatalogVenueId", "VersionNumber", "SchemaVersion", "SnapshotJson", "CreatedAt"
FROM map_versions
WHERE "Id" = @versionId;
```

6. **Kiểm tra snapshot thuộc đúng địa điểm.**

```csharp
// Tương đương: bước 6
var map = await mapVersions.GetMapAsync(versionId, ct);
return map is not null && map.VenueId == aggregate.VenueId ? map : null;
```

7. **Đóng gói phản hồi.** Có map → `200 OK` với `VenueMapDto`. `null` → 404 mã `NotFound`, thông điệp "Show chưa có sơ đồ được gán.".
8. **Kết thúc.** Không có lệnh ghi nào trong use case.

---

## UC07-05 — Xem sức chứa / trạng thái ghế hiện tại

### 1. Tóm tắt chức năng

Use case cung cấp ảnh chụp trạng thái tồn kho hiện tại của một suất diễn: từng ghế (còn trống, đang giữ, đã bán) và từng hạng vé GA (sức chứa còn lại). Hệ thống tính lại các giữ chỗ GA đã hết hạn ngay trong truy vấn để số liệu trả về nhất quán, kèm `snapshotVersion` và `serverTime` để client phát hiện khoảng trống realtime. Thao tác chỉ đọc.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-05 |
| Tên | Xem sức chứa / trạng thái ghế hiện tại |
| Mô tả | Khách xem tồn kho hiện tại của một suất diễn theo hai dạng: ghế có đánh số và bucket vé không đánh số (GA), kèm phiên bản snapshot để đồng bộ với realtime. |
| Tác nhân | Khách chưa đăng nhập, Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Không yêu cầu đăng nhập. Suất diễn tồn tại, trạng thái `Scheduled` hoặc `Ongoing`, và sự kiện mẹ ở trạng thái `Published`. |
| Hậu điều kiện | Trả về snapshot gồm `showId`, `snapshotVersion`, `serverTime`, danh sách ghế và danh sách bucket. Không thay đổi dữ liệu. |
| Luồng chính | 1. Client gửi `GET /api/inventory/shows/{showId}/availability`.<br>2. `IShowAccessibilityChecker.IsSubscribableAsync(showId)` kiểm tra suất diễn tồn tại, trạng thái `Scheduled`/`Ongoing`, sự kiện mẹ `Published`.<br>3. Không thoả → 404, không trả chi tiết.<br>4. Lấy `dbNow` bằng `SELECT NOW()` để mọi phép so sánh dùng cùng một mốc thời gian.<br>5. Tính tổng `Quantity` của các `inventory_bucket_holds` chưa `Released` và đã quá `ExpiresAt`, gom theo `BucketId`.<br>6. Đọc `inventory_units` của suất diễn; ghế `Held` đã quá `HoldExpiresAt` được quy về `Available` ngay trong projection.<br>7. Đọc `inventory_buckets` của suất diễn; `Available = SellableCapacity − SoldQuantity − HeldQuantity`.<br>8. Cộng phần giữ chỗ GA đã hết hạn vào `Available` của từng bucket.<br>9. Tính `snapshotVersion = max(version lớn nhất của ghế, version lớn nhất của bucket)`.<br>10. Trả `200 OK` với `serverTime` là `dbNow` ở nhãn UTC. |
| Luồng thay thế | A1. Suất diễn không có ghế và không có bucket: trả mảng rỗng, `snapshotVersion = 0`.<br>A2. Ghế `Held` đã hết hạn: trả về `Available` nhưng bản ghi trong DB vẫn giữ nguyên trạng thái `Held`.<br>A3. Bucket có giữ chỗ GA đã hết hạn: `Available` được cộng thêm phần đã hết hạn. |
| Luồng ngoại lệ | E1. Suất diễn không tồn tại, đã `Cancelled`/`Completed`, hoặc sự kiện mẹ không `Published` → 404.<br>E2. `showId` không đúng GUID → 400. |
| Quy tắc nghiệp vụ | R1. Chỉ suất diễn `Scheduled`/`Ongoing` thuộc sự kiện `Published` mới xem được tồn kho.<br>R2. Mọi so sánh thời gian dùng cùng một `dbNow` lấy từ database, không dùng đồng hồ ứng dụng.<br>R3. Ghế `Held` quá hạn được hiển thị như `Available`, nhưng use case không giải phóng bản ghi — việc giải phóng thuộc UC11-01/UC11-04.<br>R4. `Available` của bucket = sức chứa bán được − đã bán − đang giữ, sau đó cộng phần giữ chỗ đã hết hạn.<br>R5. `snapshotVersion` là max version của ghế và bucket, dùng để client phát hiện lệch so với realtime.<br>R6. Không có DML ở tầng application. |
| Yêu cầu phi chức năng | P1. Truy vấn không tracking (`AsNoTracking`).<br>P2. Có endpoint realtime đi kèm (`/hubs/availability` và SSE legacy `availability-stream`); cả hai **nằm ngoài phạm vi** use case này theo catalog (L1/L6).<br>P3. Không có cam kết hiệu năng cụ thể trong mã — **Cần xác nhận**. |

### 3. Sequence diagram

![Sequence UC07-05 — Xem sức chứa / trạng thái ghế hiện tại](../../diagrams/sequence/by-usecase/seq-UC07-05.png)

*File nguồn: [seq-UC07-05.drawio](../../diagrams/sequence/by-usecase/seq-UC07-05.drawio) — 16 message.*

### 4. Bảng dữ liệu liên quan

**`inventory_units`** — tồn kho theo từng ghế, chỉ đọc.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` | `uuid` | NOT NULL, index `IX_inventory_units_ShowId_Status` |
| `TicketTypeId` | `uuid` | NOT NULL |
| `SeatDefinitionId` | `uuid` | NOT NULL, UNIQUE `(ShowId, SeatDefinitionId)` |
| `RowLabel` | `varchar(50)` | NOT NULL |
| `SeatNumber` | `varchar(50)` | NOT NULL |
| `Status` | `varchar(32)` | NOT NULL — `Available`/`Held`/`Sold` |
| `ActiveHoldId` | `uuid` | NULL, CHECK `chk_inventory_unit_hold_state` |
| `HoldExpiresAt` | `timestamptz` | NULL, index partial `IX_inventory_units_HoldExpiresAt` |
| `SoldAt` | `timestamptz` | NULL |
| `Version` | `bigint` | NOT NULL |

**`inventory_buckets`** — tồn kho theo hạng vé GA, chỉ đọc.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK |
| `ShowId` | `uuid` | NOT NULL |
| `TicketTypeId` | `uuid` | NOT NULL, UNIQUE `IX_inventory_buckets_TicketTypeId` |
| `SellableCapacity` | `integer` | NOT NULL |
| `SoldQuantity` | `integer` | NOT NULL |
| `HeldQuantity` | `integer` | NOT NULL |
| `Version` | `bigint` | NOT NULL DEFAULT `0` |

CHECK: `HeldQuantity + SoldQuantity <= SellableCapacity` (`chk_bucket_capacity`);
`HeldQuantity >= 0 AND SoldQuantity >= 0 AND SellableCapacity >= 0` (`chk_bucket_nonnegative`).

**`inventory_bucket_holds`** — giữ chỗ GA tạm thời, chỉ đọc.

| Cột | Kiểu | Ràng buộc |
|---|---|---|
| `Id` | `uuid` | PK DEFAULT `gen_random_uuid()` |
| `HoldId` | `uuid` | NOT NULL |
| `BucketId` | `uuid` | NOT NULL, index `IX_inventory_bucket_holds_BucketId` (partial, `Released = false`) |
| `Quantity` | `integer` | NOT NULL, CHECK `Quantity > 0` |
| `ExpiresAt` | `timestamptz` | NOT NULL, index partial `IX_inventory_bucket_holds_ExpiresAt` |
| `Released` | `boolean` | NOT NULL |
| `CreatedAt` | `timestamptz` | NOT NULL DEFAULT `now()` |
| `SoldAt` | `timestamptz` | NULL |

**`shows`** / **`events`** — chỉ đọc qua `CatalogShowAccessibilityChecker` để kiểm tra điều kiện xem.

Quan hệ: `inventory_units.ShowId` và `inventory_buckets.ShowId` tham chiếu mềm tới `shows.Id`;
`inventory_bucket_holds.BucketId` tham chiếu mềm tới `inventory_buckets.Id`.

### 5. Mapping hành động người dùng và database

#### 5.1. GET /api/inventory/shows/{showId}/availability

- **Method/đường dẫn:** `GET /api/inventory/shows/{showId}/availability`
- **Handler:** `InventoryEndpoints` (minimal API) → `InventoryDbContext` + `IShowAccessibilityChecker`
- **Quyền truy cập:** không marc `[Authorize]`/`[AllowAnonymous]` tường minh; nhóm `/api/inventory` không yêu cầu đăng nhập (đã kiểm tra bằng request thật trên stack đang chạy).
- **Request (route):** `showId` kiểu `Guid`.
- **Response:** `200 OK` với `{ showId, snapshotVersion, serverTime, seats[], buckets[] }`; 404 khi không đủ điều kiện.
- **Lỗi:** 400 (GUID sai), 404 (suất diễn không tồn tại / không `Scheduled`/`Ongoing` / sự kiện mẹ không `Published`).

Các bước theo thứ tự:

1. **Kiểm tra điều kiện xem (chỉ đọc).**

```sql
-- Tương đương: bước 1
SELECT (s."Status" IN ('Scheduled', 'Ongoing') AND e."Status" = 'Published')
FROM shows s
JOIN events e ON e."Id" = s."EventId"
WHERE s."Id" = @showId;
```

Không thoả → `404`.

2. **Lấy mốc thời gian dùng chung.**

```sql
-- Tương đương: bước 2
SELECT NOW() AS "Value";
```

3. **Tính giữ chỗ GA đã hết hạn (chỉ đọc).**

```sql
-- Tương đương: bước 3
SELECT "BucketId", SUM("Quantity") AS "Quantity"
FROM inventory_bucket_holds
WHERE NOT "Released" AND "ExpiresAt" <= :dbNow
GROUP BY "BucketId";
```

4. **Đọc ghế (chỉ đọc).**

```sql
-- Tương đương: bước 4
SELECT "Id", "TicketTypeId", "SeatDefinitionId",
       CASE WHEN "Status" = 'Held' AND "HoldExpiresAt" IS NOT NULL AND "HoldExpiresAt" <= :dbNow
            THEN 'Available' ELSE "Status" END AS "Status",
       "Version", "RowLabel", "SeatNumber"
FROM inventory_units
WHERE "ShowId" = @showId;
```

5. **Đọc bucket (chỉ đọc).**

```sql
-- Tương đương: bước 5
SELECT "Id", "TicketTypeId", "Version",
       "SellableCapacity" - "SoldQuantity" - "HeldQuantity" AS "Available"
FROM inventory_buckets
WHERE "ShowId" = @showId;
```

6. **Cộng phần GA đã hết hạn.**

```csharp
// Tương đương: bước 6
foreach (var b in buckets)
    b.Available += expiredGaHolds.GetValueOrDefault(b.Id);
```

7. **Tính phiên bản snapshot.**

```csharp
// Tương đương: bước 7
snapshotVersion = Math.Max(
    seats.Count == 0 ? 0L : seats.Max(s => (long)s.Version),
    buckets.Count == 0 ? 0L : buckets.Max(b => b.Version));
```

8. **Trả kết quả.** `serverTime = DateTime.SpecifyKind(dbNow, DateTimeKind.Utc)`. Không có lệnh ghi nào trong use case.

---

## UC07-08 — Chọn suất diễn để mua vé

### 1. Tóm tắt chức năng

Use case ghi nhận việc người mua vé chọn một suất diễn cụ thể trong trang chi tiết sự kiện. Đây là thao tác ở client: hệ thống giữ trạng thái lựa chọn, nạp tồn kho của suất diễn được chọn, và chỉ khi lựa chọn hợp lệ mới phát sinh lời gọi tạo giữ chỗ. Backend không có endpoint riêng cho việc "chọn suất diễn"; phần máy chủ chỉ tham gia gián tiếp qua các API đọc đã nêu ở UC07-02 và UC07-05, và qua `POST /api/booking/holds` khi bắt đầu thanh toán.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-08 |
| Tên | Chọn suất diễn để mua vé |
| Mô tả | Người mua vé chọn một suất diễn trong danh sách suất diễn của sự kiện, làm cơ sở cho việc tải sơ đồ/tồn kho và tạo giữ chỗ. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Người dùng đang ở trang chi tiết sự kiện công khai; sự kiện có ít nhất một suất diễn hiển thị. |
| Hậu điều kiện | Trạng thái `selectedShow` được đặt; tồn kho của suất diễn đó được nạp; nút/điều khiển mua vé chỉ khả dụng khi có dữ liệu tồn kho hợp lệ. |
| Luồng chính | 1. Client dựng danh sách suất diễn từ `PublicEventDto` (UC07-02).<br>2. Client đặt `selectedShow` theo suất diễn người dùng chọn.<br>3. Khi `event.mode` hoặc `selectedShow.id` thay đổi, client huỷ request tồn kho đang chạy và nạp lại tồn kho của suất diễn mới.<br>4. Client tính `minPrice` từ toàn bộ hạng vé của sự kiện để hiển thị mức giá thấp nhất.<br>5. Nếu chưa chọn suất diễn hoặc chưa có tồn kho, luồng mua vé chưa kích hoạt.<br>6. Khi bắt đầu thanh toán, client kiểm tra `selectedShow` khác `null` và `event.status` bằng giá trị `Published`; nếu không thoả thì dừng.<br>7. Client dựng payload giữ chỗ từ suất diễn đang chọn và gọi `POST /api/booking/holds` (thuộc UC11-01). |
| Luồng thay thế | A1. Đổi suất diễn đang chọn: huỷ request tồn kho cũ (dùng `AbortController`), nạp lại theo suất diễn mới.<br>A2. Sự kiện chỉ có một suất diễn: vẫn phải chọn tường minh, không tự chọn.<br>A3. Suất diễn không còn tồn kho: client nhận `availabilityError`, chặn luồng mua vé. |
| Luồng ngoại lệ | E1. Chưa chọn suất diễn → không gọi API giữ chỗ.<br>E2. Tồn kho tải lỗi → không gọi API giữ chỗ.<br>E3. Sự kiện không còn `Published` → không gọi API giữ chỗ.<br>E4. Chưa đăng nhập → client chuyển hướng tới `/auth?redirect=<đường-dẫn-đặt-vé>`, không gọi API. |
| Quy tắc nghiệp vụ | R1. Việc "chọn suất diễn" là trạng thái ở client; backend không lưu lựa chọn này.<br>R2. Mọi quyết định mua vé phụ thuộc dữ liệu tồn kho đã nạp, không dựa trên dữ liệu tĩnh.<br>R3. Sự kiện chỉ cho mua khi `status` là giá trị `Published` tương ứng.<br>R4. Payload giữ chỗ được tái sử dụng khóa idempotency khi nội dung không đổi, để retry an toàn.<br>R5. Không có bước máy chủ nào khác ngoài các API đã nêu. |
| Yêu cầu phi chức năng | P1. Huỷ request tồn kho khi đổi suất diễn để tránh ghi đè trạng thái cũ.<br>P2. Đặc tả chỉ mô tả hành vi phía máy chủ và hợp đồng dữ liệu; chi tiết trình bày giao diện **nằm ngoài phạm vi** tài liệu này.<br>P3. Ba message trong sequence là cấu trúc tĩnh, không phải trace runtime — **Cần xác nhận** nếu cần đối chiếu chi tiết từng bước. |

### 3. Sequence diagram

![Sequence UC07-08 — Chọn suất diễn để mua vé](../../diagrams/sequence/by-usecase/seq-UC07-08.png)

*File nguồn: [seq-UC07-08.drawio](../../diagrams/sequence/by-usecase/seq-UC07-08.drawio) — 3 message.*

### 4. Bảng dữ liệu liên quan

Use case này **không đọc/ghi trực tiếp** bảng nào ở backend. Dữ liệu đi qua các API đã đặc tả:

| Nguồn dữ liệu | API | UC liên quan |
|---|---|---|
| Danh sách suất diễn + hạng vé + giá | `GET /api/catalog/events/{id}` | UC07-02 |
| Tồn kho của suất diễn đang chọn | `GET /api/inventory/shows/{showId}/availability` | UC07-05 |
| Tạo giữ chỗ (khi bắt đầu thanh toán) | `POST /api/booking/holds` | UC11-01 |

Bảng `shows` và `ticket_types` là nguồn gốc của dữ liệu suất diễn và giá; `inventory_units` và
`inventory_buckets` là nguồn gốc của tồn kho. Chi tiết cột đã nêu ở UC07-02 và UC07-05.

### 5. Mapping hành động người dùng và database

#### 5.1. Không có endpoint riêng — chuỗi gọi API

- **Method/đường dẫn:** không có route riêng cho UC07-08. Chuỗi liên quan:
  - `GET /api/catalog/events/{id}` (UC07-02)
  - `GET /api/inventory/shows/{showId}/availability` (UC07-05)
  - `POST /api/booking/holds` (UC11-01)
- **Handler:** `EventsController.GetPublicEvent`, `InventoryEndpoints` availability, `BookingPublicEndpoints.CreateHoldAsync`.
- **Quyền truy cập:** hai API đọc là public; `POST /api/booking/holds` yêu cầu đăng nhập (`RequireAuthorization` trên nhóm `/api/booking`).
- **Request:** không có body riêng; lựa chọn suất diễn nằm ở trạng thái client và được chuyển thành `showId` trong payload giữ chỗ.
- **Response:** không có phản hồi riêng; kết quả cuối là phản hồi của `POST /api/booking/holds`.
- **Lỗi:** 401 khi tạo giữ chỗ mà chưa đăng nhập (client chuyển hướng đăng nhập trước khi gọi).

Các bước theo thứ tự:

1. **Đọc danh sách suất diễn (chỉ đọc).** Dùng kết quả UC07-02.
2. **Nạp tồn kho theo suất diễn (chỉ đọc).** Gọi UC07-05 với `showId` đang chọn; huỷ request cũ nếu có.
3. **Giữ trạng thái lựa chọn ở client.** `selectedShow` là nguồn dữ liệu cho mọi bước sau.
4. **Gọi API giữ chỗ khi bắt đầu thanh toán.** Nếu `selectedShow` rỗng, tồn kho lỗi, hoặc sự kiện không `Published` → dừng, **không gọi API**.
5. **Không có thao tác ghi nào do UC07-08 thực hiện trực tiếp.** Việc ghi `holds` / `hold_items` / `inventory_*` thuộc UC11-01.

---

## UC07-09 — Chọn ghế hoặc số lượng vé không đánh số

### 1. Tóm tắt chức năng

Use case ghi nhận việc người mua vé chọn ghế cụ thể hoặc chọn số lượng đối với hạng vé không đánh số, sau đó hệ thống kiểm tra lựa chọn có còn hợp lệ so với tồn kho vừa nạp hay không. Nếu lựa chọn rỗng hoặc không hợp lệ, client không phát sinh lời gọi máy chủ. Nếu hợp lệ, client dựng payload giữ chỗ và gọi `POST /api/booking/holds`. Backend không có endpoint riêng cho thao tác chọn.

### 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC07-09 |
| Tên | Chọn ghế hoặc số lượng vé không đánh số |
| Mô tả | Người mua vé chọn ghế cụ thể (hạng vé có ghế) hoặc số lượng vé (hạng vé GA), với kiểm tra hợp lệ dựa trên tồn kho đã nạp trước khi gửi yêu cầu giữ chỗ. |
| Tác nhân | Người mua vé |
| Mức độ ưu tiên | Cao |
| Tiền điều kiện | Đã chọn suất diễn (UC07-08); đã nạp tồn kho của suất diễn; hạng vé thuộc suất diễn có `SeatMapSectionId` (có ghế) hoặc không có (GA). |
| Hậu điều kiện | Lựa chọn ghế/số lượng được giữ ở trạng thái client; nếu hợp lệ và người dùng tiếp tục, payload giữ chỗ được gửi tới `POST /api/booking/holds`. |
| Luồng chính | 1. Client dựng payload giữ chỗ từ: `showId` đang chọn, danh sách `seatIds` đã chọn, `gaQuantities` đã chọn, dữ liệu tồn kho và danh sách hạng vé của suất diễn.<br>2. Hàm dựng payload kiểm tra tính hợp lệ và trả về `reason` nếu không hợp lệ.<br>3. Nếu có `reason`: client dừng, **không gọi API**, hiển thị thông báo tương ứng.<br>4. Nếu hợp lệ: sinh khoá idempotency theo nội dung payload.<br>5. Gọi `POST /api/booking/holds` với payload và khoá idempotency.<br>6. Nếu người dùng chưa đăng nhập: chuyển hướng `/auth?redirect=<đường-dẫn-đặt-vé>`, không gọi API.<br>7. Nếu thành công: lưu `holdId` + `showId` + `eventId` vào bộ nhớ client và chuyển sang trang thanh toán. |
| Luồng thay thế | A1. Hạng vé GA: chọn số lượng theo từng bucket, không chọn ghế lẻ.<br>A2. Hạng vé có ghế: chọn `SeatDefinitionId`; nếu không chọn ghế lẻ thì dùng toàn bộ ghế của section.<br>A3. Nội dung payload không đổi khi retry: tái sử dụng khoá idempotency để backend trả lại kết quả cũ thay vì tạo giữ chỗ mới.<br>A4. Lỗi 401 khi gọi API: client chuyển hướng đăng nhập và giữ đường dẫn quay lại. |
| Luồng ngoại lệ | E1. Lựa chọn rỗng (không ghế, không số lượng) → không gọi API.<br>E2. Ghế đã bị người khác giữ hoặc không còn `Available` → không gọi API, báo lựa chọn không còn hợp lệ.<br>E3. Số lượng vượt `Available` của bucket → không gọi API.<br>E4. Chưa đăng nhập → chuyển hướng `/auth`, không gọi API.<br>E5. Máy chủ trả lỗi giữ chỗ đang tồn tại cho cùng suất diễn → client khôi phục giữ chỗ cũ thay vì tạo mới. |
| Quy tắc nghiệp vụ | R1. Kiểm tra hợp lệ diễn ra ở client dựa trên tồn kho đã nạp; máy chủ vẫn kiểm tra lại khi tạo giữ chỗ.<br>R2. Không gửi request khi lựa chọn rỗng hoặc không hợp lệ.<br>R3. Ghế lẻ chỉ áp dụng cho hạng vé có `SeatMapSectionId` khác `null`; hạng vé GA không được phân bổ ghế lẻ.<br>R4. Khoá idempotency dẫn xuất từ nội dung payload, không phải sinh ngẫu nhiên mỗi lần bấm.<br>R5. Backend không lưu lựa chọn ghế tạm thời ở bước này. |
| Yêu cầu phi chức năng | P1. Dùng `AbortController` khi huỷ request để tránh cập nhật trạng thái cũ.<br>P2. Đặc tả chỉ mô tả hợp đồng dữ liệu và phía máy chủ; chi tiết trình bày giao diện **nằm ngoài phạm vi** tài liệu này.<br>P3. Ba message trong sequence là cấu trúc tĩnh — **Cần xác nhận** nếu cần đối chiếu chi tiết từng bước. |

### 3. Sequence diagram

![Sequence UC07-09 — Chọn ghế hoặc số lượng vé không đánh số](../../diagrams/sequence/by-usecase/seq-UC07-09.png)

*File nguồn: [seq-UC07-09.drawio](../../diagrams/sequence/by-usecase/seq-UC07-09.drawio) — 3 message.*

### 4. Bảng dữ liệu liên quan

Use case này **không đọc/ghi trực tiếp** bảng nào ở backend.

| Nguồn dữ liệu | API | UC liên quan |
|---|---|---|
| Ghế khả dụng theo suất diễn | `GET /api/inventory/shows/{showId}/availability` | UC07-05 |
| Hạng vé và `SeatMapSectionId` của suất diễn | `GET /api/catalog/events/{id}` | UC07-02 |
| Giữ chỗ (ghi) | `POST /api/booking/holds` | UC11-01 |

Các bảng liên quan gián tiếp: `inventory_units` (ghế + trạng thái), `inventory_buckets` /
`inventory_bucket_holds` (GA), `ticket_types` (`SeatMapSectionId` quyết định hạng vé có ghế hay GA).
Chi tiết cột đã nêu ở UC07-05 và UC07-02.

### 5. Mapping hành động người dùng và database

#### 5.1. Không có endpoint riêng — chuỗi gọi API

- **Method/đường dẫn:** không có route riêng cho UC07-09. Chuỗi liên quan:
  - `GET /api/inventory/shows/{showId}/availability` (UC07-05)
  - `POST /api/booking/holds` (UC11-01)
- **Handler:** `InventoryEndpoints` availability, `BookingPublicEndpoints.CreateHoldAsync`.
- **Quyền truy cập:** API đọc là public; `POST /api/booking/holds` yêu cầu đăng nhập.
- **Request:** `CreateHoldBody(guid showId, SeatHoldBody[]? seats, GaHoldBody[]? gaItems)` kèm header `Idempotency-Key` (1..255 ký tự). Mỗi `SeatHoldBody` chứa một `inventoryUnitId`; mỗi `GaHoldBody` chứa `bucketId` và `quantity`.
- **Response:** `201 Created` với `{ holdId, expiresAt, serverTime }`.
- **Lỗi:** 400 (thiếu `showId`, thiếu idempotency key, hoặc không có ghế/GA nào), 401 (chưa đăng nhập), 409 (xung đột giữ chỗ).

Các bước theo thứ tự:

1. **Nạp tồn kho (chỉ đọc).** Dùng kết quả UC07-05: danh sách ghế `Available` và `Available` của từng bucket.
2. **Dựng payload ở client.**
   - Hạng vé có ghế: danh sách `inventoryUnitId` tương ứng các ghế đã chọn.
   - Hạng vé GA: danh sách `{ bucketId, quantity }` cho từng hạng vé đã chọn số lượng.
3. **Kiểm tra hợp lệ.** Nếu không có ghế nào và không có GA nào, hoặc ghế không còn `Available`, hoặc số lượng vượt `Available` → dừng, không gọi API.
4. **Sinh khoá idempotency** từ nội dung payload (JSON đã chuẩn hoá), để retry cùng nội dung trả về cùng kết quả.
5. **Gọi API giữ chỗ (ghi).**

```sql
-- Tương đương: bước 5 (phần máy chủ của UC11-01, chỉ để định vị)
INSERT INTO holds ("Id", "ShowId", "ExpiresAt", "Status", "CreatedAt")
VALUES (@holdId, @showId, @expiresAt, 'Active', @now);

INSERT INTO hold_items ("Id", "HoldId", "InventoryUnitId", ...)
VALUES (@itemId, @holdId, @inventoryUnitId, ...);

UPDATE inventory_units
SET "Status" = 'Held', "ActiveHoldId" = @holdId, "HoldExpiresAt" = @expiresAt, "Version" = "Version" + 1
WHERE "Id" = @inventoryUnitId AND "Status" = 'Available';
```

6. **Kết thúc use case.** Việc ghi tồn kho và tạo đơn thuộc UC11-01/UC11-05, không thuộc UC07-09.

---

## Ghi chú chung

- Cả 6 UC thuộc nhóm 07 đều là **chỉ đọc** phía máy chủ; không có DML nào ở tầng application. Riêng
  UC07-08 và UC07-09 dẫn tới `POST /api/booking/holds` (thuộc UC11-01) và khối SQL ở mục 5.1 của
  UC07-09 chỉ nêu để định vị, không phải hành vi của UC07-09.
- Các câu SQL là **tương đương/minh hoạ**, không phải SQL ghi lại từ runtime; project dùng EF Core.
- Ràng buộc FK thật đã kiểm tra trên database: `event_category_assignments.CategoryId → event_categories(Id)`,
  `event_category_assignments.EventId → events(Id)`, `shows.EventId → events(Id)`,
  `ticket_types.ShowId → shows(Id)`.
- `events.VenueId`, `shows.MapVersionId`, `inventory_units.ShowId`, `inventory_buckets.ShowId`,
  `inventory_bucket_holds.BucketId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.