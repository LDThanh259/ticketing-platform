# Đặc tả backend — Nhóm 07: Khám phá sự kiện và chọn vé

Tài liệu thuộc gói đặc tả use case cốt lõi của báo cáo ĐATN. Danh mục UC chuẩn:
[10-core-usecase-catalog.md](../10-core-usecase-catalog.md). Chỉ dùng sequence có sẵn, không vẽ lại.

Phạm vi: 3 UC cốt lõi của nhóm 07 (UC07-01, UC07-02, UC07-03) theo catalog đã đóng băng. Cả 3 UC đều
**chỉ đọc** phía server (không có DML). Hai bước trung gian ở phía client — chọn suất diễn và chọn ghế
hoặc số lượng vé không đánh số — thuộc UC11-01 nên không đặc tả riêng ở chương này.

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

Tương tác do khách chưa đăng nhập hoặc người mua vé khởi tạo: client gửi `GET /api/catalog/events` kèm các tham số lọc, `EventsController.GetPublicEvents` chuyển cho `PublicEventQueries.SearchPublicEventsAsync`, và lớp truy vấn chuẩn hoá tham số (giới hạn `pageSize` trong `[1, 100]`, chuẩn hoá slug danh mục, bỏ slug khi `uncategorized = true`) trước khi uỷ thác cho `CatalogRepository.SearchPublicEventsAsync`. Repository dựng truy vấn không tracking trên `events`, lọc `Status` thuộc `{Published, Completed}`, áp lần lượt `q`, danh mục, `uncategorized`, `featured`, `from`, `to`, đếm tổng, sắp xếp theo `sort`, phân trang bằng `Skip/Take`, rồi nạp kèm `CategoryAssignments.Category` và `Shows.TicketTypes` bằng `AsSplitQuery`. Các nhánh quyết định nằm ở khâu chuẩn hoá: `uncategorized` loại điều kiện danh mục, `sort = trending` đổi cách sắp xếp. Tương tác kết thúc bằng `200 OK` và không phát sinh lệnh ghi nào.

![Sequence UC07-01 — Tìm kiếm, lọc và duyệt danh sách sự kiện](../../diagrams/sequence/by-usecase/seq-UC07-01.png)

*File nguồn: [seq-UC07-01.drawio](../../diagrams/sequence/by-usecase/seq-UC07-01.drawio) — 12 message.*

### 4. Dữ liệu sử dụng

Use case là luồng đọc thuần: không có câu lệnh ghi nào và không bảng nào bị ghi. Nguồn dữ liệu chính là bảng **events**, được đọc ở chế độ không tracking và giữ vai trò bảng sự kiện với khoá chính `Id` (`uuid`), đồng thời là khoá sắp xếp phụ nhằm bảo đảm thứ tự ổn định. Các cột tham gia trực tiếp vào điều kiện lọc và sắp xếp gồm `Title` (`varchar(300)`, NOT NULL, phục vụ điều kiện `q`), `Category` (`varchar(100)`, nullable, tên danh mục cũ, vừa phục vụ `q` vừa phục vụ lọc danh mục), `Status` (`varchar(32)`, NOT NULL, lọc `Published`/`Completed`), `StartAt` (`timestamptz`, NOT NULL, điều kiện `from`/`to` và khoá sắp xếp), `IsFeatured` (`boolean`, NOT NULL DEFAULT `false`, điều kiện `featured`), `Mode` (`varchar(32)`, NOT NULL) và `VenueId` (`uuid`, nullable, là tham chiếu mềm tới `venues.Id`).

Danh mục chuẩn nằm ở bảng **event_categories**, chỉ được đọc gián tiếp qua quan hệ gán: `Id` (`uuid`) là khoá chính, `Slug` (`varchar(100)`, NOT NULL) mang unique index `IX_event_categories_Slug`, `Name` (`varchar(200)`, NOT NULL), `IsActive` (`boolean`, NOT NULL) và `SortOrder` (`integer`, NOT NULL). Bảng nối **event_category_assignments** gồm `EventId` và `CategoryId`, cả hai NOT NULL và cùng tạo thành khoá chính; mỗi cột là khoá ngoại tới `events(Id)` và `event_categories(Id)` với `ON DELETE CASCADE`, nên cặp (sự kiện, danh mục) là duy nhất và liên kết bị xoá tự động khi sự kiện hoặc danh mục bị xoá.

Cuối cùng, **shows** và **ticket_types** chỉ được đọc qua `Include` để dựng `PublicEventDto` và để nhánh sắp xếp `trending` kiểm tra hạng vé đang mở bán ở trạng thái `OnSale`. Invariant duy nhất do database bảo đảm ở use case này là tính duy nhất của `IX_event_categories_Slug` và của cặp khoá chính ở bảng nối; các điều kiện nghiệp vụ còn lại — trạng thái công khai, `pageSize` tối đa 100, `to` hiểu là hết ngày — do lớp truy vấn áp đặt, không phải ràng buộc cơ sở dữ liệu.

### 5. API và phân quyền

Use case chỉ có một endpoint là `GET /api/catalog/events`, do `EventsController.GetPublicEvents` xử lý, gọi `PublicEventQueries.SearchPublicEventsAsync` rồi `CatalogRepository.SearchPublicEventsAsync`. Hành động của người dùng được đặc tả bằng các tham số truy vấn `q`, `category`, `categories`, `categorySlug`, `from`, `to`, `featured`, `uncategorized`, `sort`, `page` (mặc định 1) và `pageSize` (mặc định 20). Endpoint được đánh dấu `[AllowAnonymous]`, không yêu cầu đăng nhập và không đọc phiên đăng nhập; do đó không có policy phân quyền nào áp dụng cho use case này.

Phản hồi là `200 OK` với `ApiResponse<PagedResult<PublicEventDto>>`. Lỗi duy nhất là `400` khi tham số không đúng kiểu (ví dụ `page` không phải số); không có lỗi nghiệp vụ nào khác vì use case không phụ thuộc phiên đăng nhập và không ghi dữ liệu. Kết quả rỗng không được coi là lỗi: hệ thống trả danh sách rỗng với `totalCount = 0`.

Trước khi truy vấn, `ParseCategorySlugs` gộp `categories` (tách theo dấu phẩy), `category`, rồi tới `categorySlug` cũ; sau đó `page = max(1, page)`, `pageSize` bị giới hạn trong `[1, 100]`, slug được chuẩn hoá về chữ thường và khử trùng lặp, `sort` được đưa về chữ thường, và nếu `uncategorized = true` thì toàn bộ slug danh mục bị loại bỏ. Toàn bộ việc lọc, đếm tổng bằng `LongCountAsync`, sắp xếp và phân trang `Skip/Take` chạy trong database trên truy vấn `AsNoTracking`; danh mục và hạng vé được nạp kèm bằng `AsSplitQuery`. Use case không có cơ chế idempotency hay kiểm soát đồng thời vì không phát sinh lệnh ghi.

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

Tương tác do khách chưa đăng nhập hoặc người mua vé khởi tạo bằng `GET /api/catalog/events/{id}`; `EventsController.GetPublicEvent` chuyển cho `PublicEventQueries.GetPublicEventAsync`, và lớp truy vấn đọc aggregate sự kiện theo `id` với `Shows` → `TicketTypes` và `CategoryAssignments` → `Category` đã nạp kèm. Hai điểm quyết định nằm ngay sau khi đọc: nếu không tìm thấy bản ghi, hệ thống ném `NotFoundException` với mã `EventNotFound`; nếu tìm thấy nhưng `Status.IsPubliclyVisible()` không thoả, hệ thống ném `NotFoundException` với cùng mã `EventNotFound` và thông điệp "Event {id} is not public." nhằm không tiết lộ bản nháp. Khi cả hai kiểm tra đều đạt, aggregate được chuyển sang `PublicEventDto` bằng `ToPublicDto()`, lấy giá và tiền tệ theo `events.Currency`, rồi trả về `200 OK` mà không có lệnh ghi nào.

![Sequence UC07-02 — Xem chi tiết sự kiện công khai](../../diagrams/sequence/by-usecase/seq-UC07-02.png)

*File nguồn: [seq-UC07-02.drawio](../../diagrams/sequence/by-usecase/seq-UC07-02.drawio) — 13 message.*

### 4. Dữ liệu sử dụng

Use case chỉ đọc và không ghi bảng nào. Bảng **events** là aggregate gốc, được tra cứu theo khoá chính `Id` (`uuid`). Các cột được nạp gồm `Title` (`varchar(300)`, NOT NULL), `Description` (`varchar(4000)`, nullable), `Category` (`varchar(100)`, nullable), `Mode` (`varchar(32)`, NOT NULL, quyết định sự kiện có dùng sơ đồ ghế hay không), `VenueId` (`uuid`, nullable), `Status` (`varchar(32)`, NOT NULL, là điều kiện hiển thị công khai), `StartAt` và `EndAt` (`timestamptz`, NOT NULL), `Currency` (`varchar(10)`, NOT NULL DEFAULT `'USD'`), nhóm snapshot địa điểm `VenueSnapshot` gồm 5 cột `Venue*` (`varchar`, nullable), `OrganizerName`, `OrganizerInfo`, `OrganizerLogoMediaId` (nullable), `BannerMediaId` và `BannerMobileMediaId` (`uuid`, nullable), `IsFeatured` (`boolean`, NOT NULL) và `CreatedAt`/`UpdatedAt` (`timestamptz`, NOT NULL).

Bảng **shows** được đọc qua aggregate để dựng danh sách suất diễn: `Id` (`uuid`) là khoá chính, `EventId` (`uuid`, NOT NULL) là khoá ngoại tới `events(Id)` với `ON DELETE CASCADE`, `StartAt`/`EndAt` (`timestamptz`, NOT NULL), `Status` (`varchar(32)`, NOT NULL) và `MapVersionId` (`uuid`, nullable). Bảng **ticket_types** được đọc qua aggregate để dựng hạng vé và giá: `Id` (`uuid`) là khoá chính, `ShowId` (`uuid`, NOT NULL) là khoá ngoại tới `shows(Id)`, `SeatMapSectionId` (`uuid`, nullable), `Name` (`varchar(200)`, NOT NULL), `Price` (`numeric(18,2)`, NOT NULL), `Capacity` (`integer`, NOT NULL), `Status` (`varchar(32)`, NOT NULL) và `SaleStartAt`/`SaleEndAt` (`timestamptz`, NOT NULL). Cuối cùng, **event_categories** và **event_category_assignments** được đọc để trả về danh mục của sự kiện.

Về invariant, database bảo đảm tính duy nhất của các khoá chính, tính toàn vẹn tham chiếu của `shows.EventId → events.Id` và `ticket_types.ShowId → shows.Id` — cả hai là khoá ngoại thật và đều `ON DELETE CASCADE` — cùng với các ràng buộc NOT NULL trên `Price`, `Capacity`, `Status`, `Mode`, `Currency` và mốc thời gian. Việc giới hạn hiển thị ở `Published`/`Completed` là quy tắc nghiệp vụ do lớp truy vấn áp đặt, không phải ràng buộc của bảng; tương tự, quy ước mọi hạng vé trong cùng sự kiện dùng chung một tiền tệ lấy theo `events.Currency` là quy tắc ở tầng ứng dụng.

### 5. API và phân quyền

Use case chỉ có một endpoint là `GET /api/catalog/events/{id}`, do `EventsController.GetPublicEvent` xử lý và gọi `PublicEventQueries.GetPublicEventAsync`; tham số `id` trên route có kiểu `Guid`. Endpoint được đánh dấu `[AllowAnonymous]`, không yêu cầu đăng nhập, không đọc phiên đăng nhập và không áp dụng policy phân quyền nào.

Phản hồi thành công là `200 OK` với `ApiResponse<PublicEventDto>`. Các kết quả lỗi gồm `400` khi `id` rỗng hoặc không đúng định dạng GUID (do ràng buộc route) và `404` với mã `EventNotFound` trong hai trường hợp: không tồn tại bản ghi, hoặc tồn tại nhưng không hiển thị công khai (`Draft`, `PendingReview`, `Rejected`, `Cancelled`), với thông điệp "Event {id} is not public.". Việc dùng chung một mã lỗi cho cả hai trường hợp là chủ ý, nhằm không phân biệt "không tồn tại" và "không công khai" trong phản hồi. Use case không có lệnh ghi, nên không có cơ chế idempotency hay kiểm soát đồng thời nào được áp dụng; toàn bộ chi tiết được đóng gói trong một request duy nhất để client dựng trang chi tiết.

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

Tương tác do khách chưa đăng nhập hoặc người mua vé khởi tạo bằng `GET /api/catalog/shows/{showId}/map`; `ShowsController.GetPublicShowMap` chuyển cho `PublicEventQueries.GetPublicShowMapAsync` để đọc aggregate sự kiện theo `showId`. Chuỗi tương tác gồm nhiều điểm quyết định: aggregate không tồn tại hoặc `Status` không công khai dẫn tới 404 `EventNotFound`; suất diễn không có trong aggregate dẫn tới 404 `ShowNotFound`; sự kiện không `Offline`, thiếu `VenueId`, suất diễn `Cancelled` hoặc chưa gán `MapVersionId` làm truy vấn trả `null`. Khi các điều kiện trên đều thoả, snapshot được đọc qua `IMapVersionReader.GetMapAsync(versionId)` và chỉ được chấp nhận nếu `VenueId` của snapshot khớp `events.VenueId`, ngược lại kết quả vẫn là `null`. Controller biến `null` thành 404 với mã `NotFound` và thông điệp "Show chưa có sơ đồ được gán."; trường hợp hợp lệ trả về `200 OK` với `VenueMapDto`.

![Sequence UC07-03 — Xem sơ đồ ghế của suất diễn](../../diagrams/sequence/by-usecase/seq-UC07-03.png)

*File nguồn: [seq-UC07-03.drawio](../../diagrams/sequence/by-usecase/seq-UC07-03.drawio) — 43 message.*

### 4. Dữ liệu sử dụng

Use case chỉ đọc và không ghi bảng nào. Bảng **events** được đọc để kiểm tra tính công khai và `Mode`, với các cột `Id` (`uuid`, khoá chính), `Mode` (`varchar(32)`, NOT NULL, phải là `Offline`), `VenueId` (`uuid`, nullable nhưng bắt buộc có giá trị để có sơ đồ) và `Status` (`varchar(32)`, NOT NULL, phải công khai). Bảng **shows** được đọc để kiểm tra `MapVersionId` và trạng thái suất diễn, gồm `Id` (`uuid`, khoá chính), `EventId` (`uuid`, NOT NULL, khoá ngoại tới `events(Id)`), `Status` (`varchar(32)`, NOT NULL, phải khác `Cancelled`) và `MapVersionId` (`uuid`, nullable, là điều kiện bắt buộc để có sơ đồ).

Bảng **map_versions** chỉ được đọc gián tiếp qua `IMapVersionReader`, không truy vấn trực tiếp từ use case. Các cột được nạp gồm `Id` (`uuid`, khoá chính và cũng chính là `MapVersionId` của suất diễn), `CatalogVenueId` (`uuid`, NOT NULL, phải khớp `events.VenueId`), `VersionNumber` (`integer`, NOT NULL), `SchemaVersion` (`integer`, NOT NULL), `SnapshotJson` (`jsonb`, NOT NULL, chứa toàn bộ sơ đồ), `CreatedAt` (`timestamptz`, NOT NULL) và `SourceEventId` (`uuid`, nullable). Các bảng **map_sections**, **map_rows**, **map_seat_definitions** có thể được đọc tuỳ cách `IMapVersionReader` dựng `VenueMapDto`; chi tiết này **Cần xác nhận** vì use case không truy vấn trực tiếp.

Về invariant, database bảo đảm tính duy nhất của các khoá chính và tính toàn vẹn tham chiếu của `shows.EventId → events.Id`, cùng các ràng buộc NOT NULL trên `Mode`, `Status`, `VersionNumber`, `SchemaVersion`, `SnapshotJson` và `CreatedAt`. Tính bất biến của sơ đồ không phải ràng buộc cơ sở dữ liệu mà là hệ quả của việc chỉ đọc snapshot qua interface `IMapVersionReader` và không bao giờ trả sơ đồ live qua route này; việc sinh snapshot thuộc UC09-07. Quan hệ `shows.MapVersionId` và `map_versions.CatalogVenueId` là tham chiếu mềm, không có khoá ngoại.

### 5. API và phân quyền

Use case chỉ có một endpoint là `GET /api/catalog/shows/{showId}/map`, do `ShowsController.GetPublicShowMap` xử lý và gọi `PublicEventQueries.GetPublicShowMapAsync`; tham số `showId` trên route có kiểu `Guid`. Endpoint được đánh dấu `[AllowAnonymous]`, không yêu cầu đăng nhập và không áp dụng policy phân quyền nào.

Phản hồi thành công là `200 OK` với `ApiResponse<VenueMapDto>`. Các kết quả lỗi gồm `400` khi `showId` không đúng GUID, `404` với mã `EventNotFound` khi không có aggregate hoặc sự kiện không công khai, `404` với mã `ShowNotFound` khi aggregate không chứa suất diễn, và `404` với mã `NotFound` khi không có sơ đồ hợp lệ — khi đó phản hồi được dựng bằng `ApiResponse<VenueMapDto>.Fail(...)` với thông điệp "Show chưa có sơ đồ được gán.". Endpoint `/legacy-map` (sơ đồ live, chưa gán snapshot) nằm ngoài phạm vi use case này theo catalog (L1 — API thế hệ cũ). Use case không có lệnh ghi, nên không có cơ chế idempotency hay kiểm soát đồng thời nào được áp dụng.

---

## Ghi chú chung

- Cả 3 UC thuộc nhóm 07 đều là **chỉ đọc** phía máy chủ; không có DML nào ở tầng application. Hai bước
  trung gian ở phía client (chọn suất diễn, chọn ghế hoặc số lượng vé không đánh số) thuộc UC11-01 và
  được đặc tả ở nhóm 11, không phải hành vi của nhóm 07.
- Các truy vấn được mô tả bằng lời; project dùng EF Core nên báo cáo không trích lại câu lệnh SQL
  do framework sinh ra.
- Ràng buộc FK thật đã kiểm tra trên database: `event_category_assignments.CategoryId → event_categories(Id)`,
  `event_category_assignments.EventId → events(Id)`, `shows.EventId → events(Id)`,
  `ticket_types.ShowId → shows(Id)`.
- `events.VenueId`, `shows.MapVersionId`, `inventory_units.ShowId`, `inventory_buckets.ShowId`,
  `inventory_bucket_holds.BucketId` là tham chiếu mềm (không có FK) — đã kiểm tra trong database thật.
- Những chỗ chưa đủ căn cứ đã được đánh dấu **Cần xác nhận** thay vì suy diễn.