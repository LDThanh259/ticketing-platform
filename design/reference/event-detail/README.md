# Chi tiết sự kiện — ảnh Docker và design

Nguồn: http://localhost:3000/event/c1100000-0000-0000-0000-000000000001

Sự kiện: **Đêm Mộc: Giai Điệu Thành Phố**. Chụp ngày 27/11/2026, múi giờ Asia/Ho_Chi_Minh, dữ liệu API thật, không giả lập và không đặt vé.

- Desktop: 1440 × 1000.
- Mobile: 390 × 844.
- `collapsed`: cả ba hạng vé thu gọn.
- `expanded`: mở thông tin hạng VIP - Khán đài A.
- `*-viewport.png`: vùng nhìn ban đầu; `*-full.png`: toàn trang; `*-content.png`: nội dung chính, bỏ header cố định khỏi ảnh cắt để không che phần đầu.
- `capture-manifest.json`: nguồn dữ liệu, kích thước và tọa độ từng phần, nội dung, ảnh banner, trạng thái vé.

Design chỉnh sửa được nằm trong `design/ticketing.pen`, gồm:

| Frame | ID |
| --- | --- |
| Chi tiết sự kiện / Desktop / Mặc định | WekQx |
| Chi tiết sự kiện / Desktop / Mở thông tin vé | BV6Xu |
| Chi tiết sự kiện / Mobile / Mặc định | XihaF |
| Chi tiết sự kiện / Mobile / Mở thông tin vé | B9MPf7 |
| Chi tiết sự kiện / UI Kit / Docker | EYGdr |

Các khối hero, ban tổ chức, mô tả và thông tin hạng vé là component có text, icon, ảnh và bố cục chỉnh sửa được. Header, danh mục và footer dùng component chung. Banner tham chiếu ảnh sẵn có tại `design/assets/docker-home/f1100000-0000-0000-0000-000000000001.png`.

Hai browser trên canvas mở cùng sự kiện ở Docker để đối chiếu trực tiếp. Trên mobile (dưới 768px), banner nằm trên phần thông tin sự kiện trong cả code và component design dùng chung cho hai trạng thái vé. Desktop giữ bố cục thông tin bên trái, banner bên phải. Các ảnh tham chiếu đã được chụp lại sau khi cập nhật frontend Docker.
