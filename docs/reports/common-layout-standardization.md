# Chuẩn layout cho giao diện người mua

## Cơ sở đối chiếu

- Bộ ảnh Docker ban đầu: `design/reference/common-layout/`.
- Bộ ảnh Docker sau khi sửa: `design/reference/common-layout/normalized/`.
- Mỗi bộ có `capture-manifest.json`, ghi kích thước, vị trí, font và tình trạng tràn ngang.
- Ảnh lấy từ frontend Nginx tại `http://localhost:3000`, kết nối backend local, không giả lập API.

## Quy tắc dùng chung

| Thành phần | Chuẩn áp dụng |
| --- | --- |
| Khung ngoài | `PublicLayout` trong `src/App.tsx` sở hữu một header và một footer của website. Checkout và trang quay về từ nhà cung cấp thanh toán nằm trong layout này và vẫn yêu cầu đăng nhập. |
| Header chính | `components/layout/Header.tsx`: thanh cao 64px, logo có biểu tượng vé, ô tìm kiếm nền xanh, nút tạo sự kiện và các thao tác tài khoản giống trang chủ. Catalog không tự đổi kiểu. |
| Hàng danh mục | Hiện trên desktop cho các trang duyệt sự kiện. Khu tài khoản, checkout và trang kết quả thanh toán dùng cùng thanh chính, ẩn hàng danh mục. Mobile sử dụng menu của header chung. |
| Footer | `components/layout/Footer.tsx`, giữ nguyên các cột thông tin, hỗ trợ và liên kết của website. Checkout không tạo footer thương hiệu riêng. |
| Chiều rộng | Dùng chuẩn `max-w-page` 1200px và lề trong 16px. Khung tài khoản và checkout thẳng hàng với nội dung header/footer. |
| Font, màu | Kế thừa font Inter của website và các token `--tbx-*`. Bỏ lớp `font-sans` riêng ở checkout. |
| Khung tài khoản | Một `AccountSettingsLayout` cho hồ sơ, bảo mật, thiết bị và ví vé. Sidebar desktop 240px, khoảng cách tới nội dung 48px, phần nội dung co giãn trong khung chung. |
| Điều hướng tài khoản mobile | Dưới 1024px, các trang tài khoản dùng cùng menu thu gọn, có `aria-expanded`/`aria-controls`; đóng menu sau khi chọn trang. |
| Nội dung ví vé | Dùng `account-settings-page` và `account-page-heading`. Danh sách nhóm theo `orderId`, giữ riêng các lần mua cùng sự kiện. Mặc định mở đơn đầu, có mở rộng/thu gọn từng đơn hoặc tất cả. Trang chi tiết kết hợp đầy đủ thông tin vé và QR, không mở panel bên phải; điều hướng vé giới hạn trong cùng đơn. Link `/qr` cũ chuyển về trang tích hợp, giữ bộ lọc trong URL. |
| Nội dung checkout | `CheckoutChrome.tsx` chỉ chứa nội dung trang, ghi chú bảo mật và điều khoản. Khối tóm tắt đơn cố định dưới header chung, cách đỉnh 88px trên desktop. |

Trang đăng nhập giữ bố cục xác thực gọn đang có; trang chọn vé giữ ngoại lệ ẩn footer để dành không gian cho quá trình chọn chỗ. Các khu quản trị và tổ chức sự kiện tiếp tục dùng layout nghiệp vụ riêng.

## Kiểm tra

- Unit test xác nhận checkout vẫn được bảo vệ bởi phiên đăng nhập; trang quay về từ thanh toán có đúng một header/footer chung.
- Bộ E2E hiện có kiểm tra tạo đơn, chuyển hướng VNPay/PayPal, ví vé, bộ lọc và trình QR.
- Kiểm tra layout ở 320, 390, 768, 1024 và 1440px: không tràn ngang; vị trí/chiều rộng khung và sidebar tài khoản giống nhau; menu mobile hoạt động; font/header của checkout giống khu tài khoản.
- Đối chiếu lại bằng bộ ảnh Docker thực ở 1440 và 390px, giữ bộ ảnh ban đầu để so sánh.
- E2E thanh toán sử dụng API giả lập; việc chụp Docker chỉ tạo tài khoản/giữ chỗ local tạm thời, không tạo đơn hoặc thực hiện thanh toán.
- Bản Docker local có lỗi tải báo giá phí ở checkout, xuất hiện cả trong ảnh trước và sau khi chuẩn hóa. Việc sửa bố cục không xử lý lỗi nghiệp vụ/API này.

Kết quả ngày 27/11/2026: 637/637 unit test đạt với `--maxWorkers=2`; 10/10 E2E desktop/mobile đạt; typecheck, lint và production build trong image Docker đều đạt. Lượt unit test đầu chạy đồng thời với các tác vụ khác có một test hiệu năng bản đồ vượt ngưỡng 10ms; lượt chạy lại toàn bộ với hai worker đạt, không thay mã bản đồ hoặc ngưỡng test.

Luồng ví vé sau khi gộp chi tiết và QR: 24 unit test ví vé đạt; các test route của App đạt; E2E kiểm tra danh sách 3 đơn / 5 vé, hai đơn cùng sự kiện, mở/thu gọn từng đơn và tất cả, bộ lọc, link `/qr` cũ, QR và điều hướng trong cùng đơn. Đối chiếu bản build Docker tại 320, 390, 768, 1024 và 1440px bằng API giả lập, không tạo đơn thực. Typecheck, lint và Docker production build đạt. Design có các trạng thái danh sách mặc định, thu gọn tất cả, mở rộng nhiều đơn và chi tiết + QR, cho cả desktop và mobile.
