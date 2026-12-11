# Home và Catalog — tối ưu UX và tốc độ

Đo trên production build local ngày 11/12/2026. Không deploy hoặc thay đổi VPS.

| Tài nguyên | Trước | Sau | Giảm |
| --- | ---: | ---: | ---: |
| JavaScript chính, minified | 1.557,81 KB | 299,19 KB | 80,8% |
| JavaScript chính, gzip | 432,02 KB | 91,81 KB | 78,8% |
| CSS tải đầu, minified | 329,72 KB | 144,05 KB | 56,3% |
| CSS tải đầu, gzip | 55,35 KB | 25,96 KB | 53,1% |

Đây là kích thước bundle, không phải số đo LCP/INP ngoài thực tế. JavaScript tải đầu còn có React (143,19 KB minified / 45,90 KB gzip). Trình duyệt xác nhận Home chỉ tải chunk chính và React; không tải Konva, editor, checkout hay các trang quản trị. Cảnh báo build còn lại thuộc editor tạo sự kiện được tải riêng.

## Thay đổi

- Tách các trang ngoài Home/Catalog và CSS liên quan theo route. Sửa manual chunks để dependency React không kéo thư viện bản đồ vào lượt tải đầu. Giữ header/footer trong lúc tải trang chi tiết.
- Home không gọi lại các API section khi phân trang; từng section hiển thị độc lập, không phải chờ section chậm nhất. Giảm preview danh mục từ 20 xuống 8 sự kiện; có liên kết xem thêm.
- Home tải tự động tối đa hai lượt, sau đó dùng nút tải thêm. Chặn gọi trùng, giữ sự kiện đã tải khi lỗi và retry đúng trang lỗi. Có nút thay thế khi thiếu IntersectionObserver.
- Catalog có ô tìm kiếm trực tiếp, debounce 350 ms và chờ hoàn tất IME. Thay đổi từ khóa dùng replace để tránh một history entry cho mỗi lượt gõ. Giữ filter, URL và khả năng khôi phục danh sách khi Back.
- Thẻ Catalog dùng liên kết thật, hỗ trợ bàn phím và mở tab mới. Ưu tiên ảnh đầu tiên; ảnh hàng đầu tải eager, ảnh phía dưới tải lazy. Bổ sung kích thước ảnh và giải mã async.
- Skeleton Home/Catalog giữ sẵn vùng ảnh; bỏ nút video không hoạt động và tự chuyển slide trên hero. Bộ lọc ngày không tràn màn hình 320 px; input mobile đủ 16 px. Nút xóa toàn bộ lọc xuất hiện trực tiếp.
- Giới hạn việc đo vị trí thẻ khi cuộn Catalog xuống một lần mỗi animation frame.

Áp dụng Modern Web Guidance về performance, ưu tiên ảnh, biểu mẫu và nhập liệu IME.

## Xác minh

- Typecheck, lint và production build thành công.
- Toàn bộ frontend: **72 files, 731 tests passed**; thêm 6 ca kiểm tra tốc độ/UX, cập nhật assertions cho route bất đồng bộ và thẻ liên kết.
- Chrome headless với API và poster giả lập tại 1440, 390, 320 px: không lỗi JavaScript, không tràn ngang; search/reset hoạt động, bộ lọc trong viewport, ảnh hero eager/high, không tải chunk ngoài phạm vi.
- Ảnh `home-*.png`, `catalog-*.png`, `catalog-dates-*.png` dùng dữ liệu giả lập để kiểm tra bố cục; không phải ảnh production. Kết quả trình duyệt nằm trong `browser-verification.json`.

Chạy lại browser verification sau `npm run build` và preview local tại port 5178:

```powershell
# Chỉ cần đặt biến này nếu Playwright không có trong module search path.
$env:PLAYWRIGHT_MODULE_PATH = '<path-to-playwright>'
node scripts/verify-discovery.cjs
```

Chưa đo Core Web Vitals trên production hoặc tốc độ API thực tế. Các thông báo jsdom về `window.scrollTo` và stderr từ ca kiểm tra error boundary vẫn xuất hiện trong bộ test; toàn bộ assertions đều qua.
