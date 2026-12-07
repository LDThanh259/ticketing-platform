# Backend tiếp theo và khác biệt với thiết kế

Đợt hiện tại chỉ thay frontend. Các đề mục dưới đây là nhu cầu dữ liệu để cân nhắc ở đợt backend; chưa thêm endpoint, schema hay migration.

| Nhu cầu | Giới hạn hiện tại và cách frontend xử lý | Công việc tiếp theo |
| --- | --- | --- |
| KPI tổng tài khoản trên dashboard | Route không lấy được nguồn tổng hợp phù hợp; chỉ hiển thị 3 KPI sự kiện từ API sự kiện đang có. | Chốt quyền và phạm vi thống kê, cung cấp aggregate tài khoản thay vì tải toàn bộ danh sách người dùng. |
| KPI toàn bộ đơn / tiền / tình trạng | API đơn có phân trang; một trang không đại diện tổng hệ thống. | Aggregate cùng bộ lọc, tách theo currency, định nghĩa số tiền/status rõ ràng. |
| Tìm ngoại lệ thanh toán theo mã | API chưa hỗ trợ; không đặt ô tìm giả hoặc lọc riêng trang hiện tại. | Search mã đơn/giao dịch ở máy chủ, cùng bộ lọc và phân trang hiện có. |
| Chi tiết đơn nâng cao | Modal chỉ dùng thông tin của bản ghi danh sách; giữ thao tác vận hành có sẵn. | Chốt trường cần thiết và quyền đọc; API chi tiết/lịch sử nếu sản phẩm cần thêm ngoài DTO hiện tại. |
| Trạng thái tài khoản của thành viên | DTO membership không cung cấp trạng thái tài khoản riêng. | Bổ sung trạng thái tài khoản nếu cần cột như frame; không suy ra từ membership. |
| Toàn bộ controls minh họa của Outbox | API hiện có backlog, quarantine theo take/skip và actions; không có tổng quarantine hay search loại/mã/thời gian tương ứng các controls trong frame. | Chốt query và response hỗ trợ filter/total nếu cần; frontend đang giữ phân trang tiến/lùi theo dữ liệu trả về, không giả tổng 47 quarantine từ backlog. |

## Khác biệt được giữ có chủ đích

- **Orders:** giữ pageSize API hiện tại 25. Sáu đơn minh họa nằm cùng một trang, trong khi frame vẽ bốn dòng và hai trang. Không thêm KPI hoặc đổi dữ liệu để giả khớp phân trang.
- **Notifications:** số lượng/tên biến theo metadata, không cố định năm biến trong frame. Giữ thêm lựa chọn phạm vi, sự kiện, ngôn ngữ, kênh và preview cấu hình đã lưu. Draft preview dùng dữ liệu minh họa có nhãn.
- **Identity:** giữ cây/ma trận phân quyền, thao tác quản trị, rowVersion và phạm vi tổ chức; các bộ lọc local chỉ áp dụng trên API trả đầy đủ danh sách. Người dùng vẫn tìm qua API phân trang.
- **Audit:** dùng các bộ lọc máy chủ hiện có và chi tiết từ bản ghi; không dựng filter thời gian/tìm tổng quát chưa có trong request hiện tại.
- **Profile:** dùng hồ sơ thật và form cập nhật hiện có, không giữ dữ liệu demo Esthera. Chưa bịa avatar hoặc vai trò của tài khoản khi DTO không có.
- **Preview:** có banner minh họa, dữ liệu giả có kiểm soát và mọi thao tác ghi bị chặn. Banner không thuộc ứng dụng thật.

Các khác biệt này giữ giới hạn frontend và tính đúng của dữ liệu. Các giá trị minh họa trong `.pen` không được ghi vào ứng dụng hoặc dùng để suy đoán dữ liệu production.
