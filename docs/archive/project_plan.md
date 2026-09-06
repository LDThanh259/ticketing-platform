# PoC 01: Map Editor bằng Konva.js và ASP.NET Core MVC

> **Phạm vi:** Proof of Concept nhằm kiểm chứng khả năng upload ảnh, vẽ/sửa zone và lưu/khôi phục map definition. Đây không phải project plan tổng thể của nền tảng bán vé và không phải kiến trúc production.

PoC **Map Editor** được xây dựng bằng ASP.NET Core MVC (không dùng database, lưu tạm bằng file JSON), gồm các chức năng: upload ảnh sơ đồ, vẽ/sửa zone, gán metadata và export/import dữ liệu.

PoC dùng Razor và JavaScript thuần để triển khai nhanh. Kiến trúc production là **SPA-first**; không mặc định kế thừa Razor View hoặc cấu trúc frontend của demo. Xem [`architecture/rendering-strategy.md`](architecture/rendering-strategy.md).

---

### Phase 1: Khởi tạo Project & Lưu trữ File (Backend)

**Mục tiêu:** Dựng khung ứng dụng ASP.NET Core MVC, cấu trúc Model và Service đọc/ghi dữ liệu bằng File JSON (không dùng DB).

* **Bước 1.1: Tạo Project ASP.NET Core MVC**
  * Project .NET 9 MVC.
  * Cấu trúc thư mục:
    * `wwwroot/uploads/` (Lưu ảnh sơ đồ mặt bằng)
    * `wwwroot/Data/` (Lưu các file `.json` chứa cấu trúc Zone)

* **Bước 1.2: Định nghĩa Data Models (C#)**
  * `MapConfig.cs`: Chứa thông tin tổng thể bản đồ (Image URL, Canvas Width, Canvas Height, Danh sách Zones).
  * `ZoneModel.cs`: Chứa `Id`, `Name`, `Price`, `Color`, `Points` (mảng double thể hiện tọa độ x, y).

* **Bước 1.3: Viết FileStorageService (JSON Persistence)**
  * Tạo Service `IMapStorageService` xử lý các tác vụ:
    * `SaveMapAsync(MapConfig map)`: Ghi object ra file `wwwroot/Data/map_data.json` dùng `System.Text.Json`.
    * `GetMapAsync()`: Đọc dữ liệu từ file `map_data.json`.
    * `UploadImageAsync(IFormFile file)`: Lưu ảnh mặt bằng vào `wwwroot/uploads/`.

* **Bước 1.4: Viết Controller & API Endpoints**
  * `MapEditorController.cs`:
    * `Index()`: Render View giao diện Editor.
    * `[HttpPost] UploadImage`: Nhận file ảnh từ client, trả về URL.
    * `[HttpGet] GetMapData`: Trả về JSON cấu trúc Map hiện tại.
    * `[HttpPost] SaveMapData`: Nhận JSON từ client và gọi Service ghi xuống file.

---

### Phase 2: Phát triển Konva.js Front-End Engine

**Mục tiêu:** Xây dựng trình vẽ bản đồ tương tác ngay trên Browser bằng JavaScript/Konva.js.

* **Bước 2.1: Tải & Tích hợp Thư viện**
  * Chèn Konva.js CDN (`konva.min.js`) vào View `Index.cshtml`.
  * Thiết kế Layout 2 cột: **Cột trái** (Canvas vẽ), **Cột phải** (Sidebar công cụ, thông tin Zone, danh sách Zone đã vẽ).

* **Bước 2.2: Xử lý Upload & Render Ảnh nền**
  * Bắt sự kiện chọn file ảnh ở client $\rightarrow$ Gọi API `UploadImage` $\rightarrow$ Nhận Image URL $\rightarrow$ Render lên `Konva.Layer` nền.

* **Bước 2.3: Chế độ Vẽ Polygon (Draw Mode)**
  * Bật/Tắt chế độ vẽ qua button.
  * Lắng nghe sự kiện `click` trên Stage để thu thập các cặp tọa độ `[x1, y1, x2, y2, ...]`.
  * Vẽ tạm thời các nét nối `Konva.Line`.
  * Nút **"Hoàn tất Zone"**: Đóng chuỗi điểm thành `Konva.Line` dạng `closed: true` (Polygon hoàn chỉnh).

* **Bước 2.4: Chế độ Chỉnh sửa Đỉnh (Anchor Points Engine)**
  * Khi click vào 1 Polygon:
    * Tạo các hình tròn nhỏ `Konva.Circle` (Anchor Point) tại mỗi đỉnh của Polygon.
    * Cho phép `draggable: true` trên các Anchor Point này.
    * Khi kéo rê Anchor Point: Cập nhật lại mảng `points()` của Polygon tương ứng theo vị trí mới.

* **Bước 2.5: Chế độ Zoom & Pan (Thu phóng/Di chuyển)**
  * Lắng nghe sự kiện `wheel` (cuộn chuột) trên Canvas để `scale` Stage.
  * Giữ phím `Space` hoặc dùng chuột giữa để bật `stage.draggable(true)` giúp di chuyển góc nhìn.

---

### Phase 3: Tích hợp Form Dữ liệu & Lưu File JSON

**Mục tiêu:** Nối dữ liệu giữa Front-end Konva.js với ASP.NET Core Controller.

* **Bước 3.1: Gán Thông tin Metadata cho Zone**
  * Khi chọn 1 Polygon trên Canvas:
    * Highlight Polygon đó (đổi màu/đổi độ trong suốt).
    * Đưa dữ liệu Tên khu vực, Giá vé, Màu sắc vào các thẻ `<input>` ở Sidebar.
    * Thay đổi trên Input $\rightarrow$ Cập nhật trực tiếp thuộc tính của Polygon tương ứng.

* **Bước 3.2: Đồng bộ Danh sách Zone (Sidebar List)**
  * Hiển thị danh sách các Zone đã vẽ dưới dạng bảng hoặc thẻ List.
  * Cho phép Xóa Zone (`polygon.destroy()`) hoặc click vào tên Zone trong List để Focus/Highlight Zone đó trên Canvas.

* **Bước 3.3: Lưu Dữ liệu (Save State)**
  * Nút **"Lưu Bản Đồ"**:
    * Duyệt qua tất cả Node Polygon trong Konva Layer.
    * Trích xuất dữ liệu: `Id`, `Name`, `Price`, `Color`, `Points` (tọa độ mới nhất).
    * Đóng gói thành Payload và `fetch('/MapEditor/SaveMapData', { method: 'POST', ... })`.

* **Bước 3.4: Load Dữ liệu cũ (Restore State)**
  * Khi F5 / Mở trang: Trang web tự động fetch API `GetMapData`.
  * Nếu file `map_data.json` đã tồn tại: Render lại ảnh nền và tự động duyệt mảng JSON để tái tạo các `Konva.Line` và sự kiện đi kèm.

---

### Phase 4: Tối ưu UI/UX & Kiểm thử (Polish)

* **Bước 4.1: Cải thiện Trải nghiệm Người dùng**
  * Thêm Tooltip hiển thị Tên + Giá vé khi rê chuột qua từng Zone.
  * Xử lý phím tắt: `Delete` để xóa Zone đang chọn, `Esc` để hủy chế độ vẽ.

* **Bước 4.2: Validate Dữ liệu**
  * Chặn hoàn tất Zone nếu vẽ dưới 3 điểm (không tạo thành hình đa giác).
  * Cảnh báo người dùng nếu rời trang mà chưa bấm "Lưu".

* **Bước 4.3: Kiểm thử Chức năng**
  * Test quy trình: Upload ảnh $\rightarrow$ Vẽ 3 Zone $\rightarrow$ Chỉnh sửa đỉnh $\rightarrow$ Điền thông tin vé $\rightarrow$ Lưu file JSON.
  * Kiểm tra file `map_data.json` trong thư mục project để xác nhận dữ liệu lưu chuẩn xác.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
