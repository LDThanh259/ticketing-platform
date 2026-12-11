# Đồng bộ giá, nhãn và nhóm Home/Catalog

Thay đổi local ngày 11/12/2026, theo quyết định của người dùng; chưa deploy.

- Chỉ vé `OnSale` còn trong khoảng mở bán, thuộc suất chưa kết thúc/không bị hủy, mới tham gia tính giá hiện tại. Giá dương hiện `Từ …` với đúng tiền tệ; giá 0 hiện nhãn `Miễn phí` ở góc.
- Chưa mở bán, hết vé, ngừng bán, thiếu giá và đã kết thúc đều dùng nhãn góc. Không còn dòng `Từ Đang cập nhật` hoặc đổi giá thiếu thành 0. Mỗi thẻ chỉ có tối đa một nhãn trạng thái: `Đã kết thúc` ưu tiên cao nhất, sau đó đến nhãn bán vé/miễn phí, cuối cùng mới là `Đang diễn ra`. Ví dụ đang diễn ra nhưng đóng bán chỉ hiện `Đã ngừng bán`; sự kiện đang diễn ra còn vé trả phí hiện `Đang diễn ra`.
- Home dùng chung logic với Catalog cho thẻ danh mục, cuối tuần, xu hướng, banner và poster đặc biệt. Sửa việc callback `map(toHomeEvent)` vô tình đưa chỉ số mảng vào `rank` của thẻ danh mục.
- Ngày thẻ lấy suất đang diễn ra, hoặc suất sắp tới gần nhất; khi đã kết thúc lấy suất cuối. Không dùng ngày bắt đầu lịch sử của sự kiện nhiều suất để quảng bá suất sắp tới.
- Backend sắp nhóm đang diễn ra → còn suất sắp tới → đã kết thúc trước `Skip/Take`. Trong nhóm sắp tới ưu tiên suất gần nhất; các khóa phụ giữ thứ tự xác định. API chung phục vụ cả Home và Catalog.
- Frontend tạo mỗi nhóm một lần, giữ thứ tự API trong nhóm và dùng khóa nhóm ổn định. Với trang API đúng thứ tự mới, phân trang chỉ nối vào nhóm cuối hoặc bắt đầu nhóm kế tiếp. Session cache đổi phiên bản để không khôi phục dữ liệu theo quy tắc cũ.

Áp dụng Modern Web Guidance cho nội dung/thứ tự của card, liên kết gốc và nhãn có chữ để truyền đạt trạng thái.

## Kiểm tra

- Sau cập nhật ưu tiên một nhãn: **79/79** test liên quan Home/Catalog/presentation qua; typecheck qua production build, lint đạt; kiểm tra lại Chrome tại ba kích thước bên dưới đều đạt.
- Frontend đầy đủ: **73 files, 745 tests passed**.
- Backend Catalog đầy đủ qua `scripts/test.ps1`, PostgreSQL 16 riêng trên máy local: **311 passed, 0 failed, 0 skipped**. Gồm ca nhiều suất, Completed/Cancelled, ranh giới phân trang và dịch LINQ sang SQL thực tế cho cả mặc định/trending.
- Typecheck, lint và production build đạt. Cảnh báo bundle >500 KB còn thuộc trang tạo sự kiện tải riêng.
- Chrome headless, fixture cố định 11/12/2030, tại 1440/390/320 px: nhãn và giá đồng bộ Home/Catalog, không tràn ngang/lỗi JS; thẻ nhiều suất hiện 17/12; nhóm không lặp sau phân trang; thẻ cũ giữ DOM khi nối trang.
- Regression trình duyệt cho tìm kiếm, reset, bộ lọc, ưu tiên ảnh và không tải chunk ngoài phạm vi cũng đạt ở ba kích thước.

Ảnh tại thư mục này và `browser-verification.json` dùng dữ liệu giả lập. Không phải ảnh production hoặc số đo tốc độ API thực tế. `verify-discovery-status.cjs` tắt IntersectionObserver để kiểm tra phân trang thủ công xác định; tự tải và Back/Forward được kiểm tra trong bộ test và script regression.

Chạy lại với production preview local tại port 5178, đặt `PLAYWRIGHT_MODULE_PATH` nếu cần:

```powershell
node production/frontend/scripts/verify-discovery-status.cjs
```

Cần phát hành backend và frontend cùng nhau để thứ tự nhóm đúng xuyên trang. Không thay đổi giá, tiền tệ hoặc trạng thái trong database.
