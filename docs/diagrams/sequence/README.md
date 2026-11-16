# Sequence diagram — ánh xạ 1:1 với use case

Bộ chuẩn hiện tại gồm **284 use case ↔ 284 sequence riêng**, mỗi file `.drawio` đúng một diagram, đặt trong [by-usecase/](by-usecase/). Mã `seq-UCxx-yy.drawio` trùng mã ellipse `UCxx-yy` trong [bộ use case đầy đủ](../usecase/uc-full-he-thong.drawio). Bảy sequence tổng hợp ở thư mục gốc được giữ làm ngữ cảnh, không tính vào độ bao phủ 1:1.

- [UC-SEQUENCE-MAP.csv](UC-SEQUENCE-MAP.csv): bảng đối chiếu hai chiều, số message/participant và source.
- [TRACEABILITY.md](TRACEABILITY.md): entry point, implementation đã phân giải, lời gọi được gộp và căn cứ từng UC.
- [AUDIT.md](AUDIT.md): kết quả rà thiếu, kiểm tra bijection và giới hạn kiểm chứng.

Mở file theo mã bằng diagrams.net / draw.io Desktop → File → Open From → Device. XML không nén; lifeline, message đánh số, fragment và nhãn đều chỉnh sửa được. Trang ngang tùy chỉnh tăng theo độ dài luồng; dùng Fit Page để xem tổng quan rồi zoom đọc chi tiết.

## Quy ước và độ chi tiết

Lời gọi và guard được trích từ source hiện tại, không lặp một kịch bản CRUD giả cho mọi UC. API có caller frontend xác định được sẽ có lane UI/API helper; endpoint không tìm được caller UI được gọi trực tiếp từ actor. UC chỉ có UI giữ đúng browser state/Clipboard/IndexedDB, không thêm PostgreSQL. Worker bắt đầu từ timer/startup/queue/NOTIFY thực của worker.

Mũi tên đặc: call đồng bộ/await; nét đứt: return/throw; mũi tên mở: messaging. `alt/loop/opt` giữ điều kiện trong code; catch/finally được đánh rõ là đoạn phục hồi/cleanup có điều kiện. Guard return/throw đặt phần tiếp tục trong nhánh còn hoạt động. Helper DTO/log/metric và biến đổi collection thuần được gộp để tập trung vào tương tác.

Với interface có implementation PostgreSQL duy nhất sau khi loại fallback InMemory/test, sơ đồ dùng implementation đó và ghi quyết định ở TRACEABILITY. **Giả định cấu hình PostgreSQL** chỉ dùng khi cần chọn nhánh persistence; provider/configuration chưa xác định vẫn giữ interface, không bịa đích. Các lời gọi sâu hơn 2 tầng khác lớp, sau ngân sách 8 lần mở rộng thông thường, hoặc helper hạ tầng được giữ thành call theo contract có source; không tự tạo Repository hoặc SQL không thấy trong code. Wrapper retry và các lời gọi nghiệp vụ trọng tâm được ưu tiên mở rộng tới 3 tầng khi cần; wrapper không tự thay thế handler phía trong. Những lời gọi gộp không có nghĩa method không làm gì; xem source đã dẫn để đọc implementation. Tham số/return quá dài được rút gọn trên nhãn nhưng giữ nguyên source/tooltip.

Một số sequence dài vì giữ nhánh lỗi và method nguồn, không cắt bỏ use case để đạt số lượng. Đây là tài liệu tĩnh về cấu trúc gọi; không phải trace runtime hoặc chứng nhận mọi nhánh đã chạy. Framework nội bộ (OpenIddict/Identity/EF) được ghi đúng abstraction hoặc cấu hình, không đặt tên method framework không có căn cứ.

**Đã export đủ 284/284 PNG bằng draw.io CLI** tại `F:/Apps/draw.io/draw.io.exe`, cùng thư mục và cùng tên với file `.drawio`. Các ảnh dài bị lỗi render ở kích thước gốc đã được xuất lại với chiều cao 3.000 pixel để giữ đủ nội dung; xem chế độ xuất trong manifest. Mở ảnh bằng liên kết PNG trong mục lục bên dưới. Đã kiểm tra định dạng, CRC/chunk PNG, kích thước và ánh xạ đủ 284 file; xem [PNG-MANIFEST.csv](PNG-MANIFEST.csv). Đã xem ảnh mẫu; chưa rà trực quan từng ảnh trong toàn bộ bộ sơ đồ. Bảy PNG tổng hợp cũ được giữ nguyên.

Thuộc tính XML `useCaseId/useCasePage` của sequence và `sequenceId/sequenceFile` của use case lưu liên kết hai chiều. Bảng use case TRACEABILITY cũng có cột mở sequence tương ứng.

## Mục lục theo mã use case

| Use case | Chức năng | Sequence riêng | PNG | Message |
|---|---|---|---|---:|
| **UC01-01** | Đăng ký tài khoản | [SEQ-UC01-01](by-usecase/seq-UC01-01.drawio) | [PNG](by-usecase/seq-UC01-01.png) | 44 |
| **UC01-02** | Xác nhận địa chỉ email | [SEQ-UC01-02](by-usecase/seq-UC01-02.drawio) | [PNG](by-usecase/seq-UC01-02.png) | 23 |
| **UC01-03** | Gửi lại email xác nhận | [SEQ-UC01-03](by-usecase/seq-UC01-03.drawio) | [PNG](by-usecase/seq-UC01-03.png) | 27 |
| **UC01-04** | Yêu cầu đặt lại mật khẩu | [SEQ-UC01-04](by-usecase/seq-UC01-04.drawio) | [PNG](by-usecase/seq-UC01-04.png) | 19 |
| **UC01-05** | Đặt lại mật khẩu | [SEQ-UC01-05](by-usecase/seq-UC01-05.drawio) | [PNG](by-usecase/seq-UC01-05.png) | 38 |
| **UC01-06** | Đăng nhập bằng email và mật khẩu | [SEQ-UC01-06](by-usecase/seq-UC01-06.drawio) | [PNG](by-usecase/seq-UC01-06.png) | 12 |
| **UC01-07** | Xác thực đăng nhập bằng OTP / recovery code | [SEQ-UC01-07](by-usecase/seq-UC01-07.drawio) | [PNG](by-usecase/seq-UC01-07.png) | 28 |
| **UC01-08** | Đăng nhập qua OpenIddict và tạo phiên BFF | [SEQ-UC01-08](by-usecase/seq-UC01-08.drawio) | [PNG](by-usecase/seq-UC01-08.png) | 62 |
| **UC02-01** | Xem hồ sơ cá nhân | [SEQ-UC02-01](by-usecase/seq-UC02-01.drawio) | [PNG](by-usecase/seq-UC02-01.png) | 16 |
| **UC02-02** | Cập nhật hồ sơ cá nhân | [SEQ-UC02-02](by-usecase/seq-UC02-02.drawio) | [PNG](by-usecase/seq-UC02-02.png) | 42 |
| **UC02-03** | Đổi mật khẩu | [SEQ-UC02-03](by-usecase/seq-UC02-03.drawio) | [PNG](by-usecase/seq-UC02-03.png) | 41 |
| **UC02-04** | Xem trạng thái xác thực hai bước | [SEQ-UC02-04](by-usecase/seq-UC02-04.drawio) | [PNG](by-usecase/seq-UC02-04.png) | 20 |
| **UC02-05** | Thiết lập khóa xác thực hai bước | [SEQ-UC02-05](by-usecase/seq-UC02-05.drawio) | [PNG](by-usecase/seq-UC02-05.png) | 19 |
| **UC02-06** | Xác nhận bật xác thực hai bước | [SEQ-UC02-06](by-usecase/seq-UC02-06.drawio) | [PNG](by-usecase/seq-UC02-06.png) | 28 |
| **UC02-07** | Tắt xác thực hai bước | [SEQ-UC02-07](by-usecase/seq-UC02-07.drawio) | [PNG](by-usecase/seq-UC02-07.png) | 28 |
| **UC02-08** | Tạo lại mã khôi phục MFA | [SEQ-UC02-08](by-usecase/seq-UC02-08.drawio) | [PNG](by-usecase/seq-UC02-08.png) | 25 |
| **UC02-09** | Đăng xuất và thu hồi phiên hiện tại | [SEQ-UC02-09](by-usecase/seq-UC02-09.drawio) | [PNG](by-usecase/seq-UC02-09.png) | 69 |
| **UC02-10** | Xem trạng thái phiên đăng nhập | [SEQ-UC02-10](by-usecase/seq-UC02-10.drawio) | [PNG](by-usecase/seq-UC02-10.png) | 84 |
| **UC02-11** | Làm mới phiên đăng nhập | [SEQ-UC02-11](by-usecase/seq-UC02-11.drawio) | [PNG](by-usecase/seq-UC02-11.png) | 94 |
| **UC02-12** | Đổi ngôn ngữ giao diện tài khoản | [SEQ-UC02-12](by-usecase/seq-UC02-12.drawio) | [PNG](by-usecase/seq-UC02-12.png) | 4 |
| **UC02-13** | Sao chép mã khôi phục MFA | [SEQ-UC02-13](by-usecase/seq-UC02-13.drawio) | [PNG](by-usecase/seq-UC02-13.png) | 4 |
| **UC02-14** | Tải tệp mã khôi phục MFA | [SEQ-UC02-14](by-usecase/seq-UC02-14.drawio) | [PNG](by-usecase/seq-UC02-14.png) | 4 |
| **UC03-01** | Tra cứu danh sách người dùng | [SEQ-UC03-01](by-usecase/seq-UC03-01.drawio) | [PNG](by-usecase/seq-UC03-01.png) | 13 |
| **UC03-02** | Xem chi tiết người dùng | [SEQ-UC03-02](by-usecase/seq-UC03-02.drawio) | [PNG](by-usecase/seq-UC03-02.png) | 11 |
| **UC03-03** | Cập nhật thông tin người dùng | [SEQ-UC03-03](by-usecase/seq-UC03-03.drawio) | [PNG](by-usecase/seq-UC03-03.png) | 32 |
| **UC03-04** | Khóa tài khoản tạm thời | [SEQ-UC03-04](by-usecase/seq-UC03-04.drawio) | [PNG](by-usecase/seq-UC03-04.png) | 51 |
| **UC03-05** | Mở khóa tài khoản | [SEQ-UC03-05](by-usecase/seq-UC03-05.drawio) | [PNG](by-usecase/seq-UC03-05.png) | 32 |
| **UC03-06** | Cấm tài khoản | [SEQ-UC03-06](by-usecase/seq-UC03-06.drawio) | [PNG](by-usecase/seq-UC03-06.png) | 51 |
| **UC03-07** | Gỡ cấm tài khoản | [SEQ-UC03-07](by-usecase/seq-UC03-07.drawio) | [PNG](by-usecase/seq-UC03-07.png) | 32 |
| **UC03-08** | Vô hiệu hóa tài khoản | [SEQ-UC03-08](by-usecase/seq-UC03-08.drawio) | [PNG](by-usecase/seq-UC03-08.png) | 51 |
| **UC03-09** | Kích hoạt lại tài khoản | [SEQ-UC03-09](by-usecase/seq-UC03-09.drawio) | [PNG](by-usecase/seq-UC03-09.png) | 38 |
| **UC03-10** | Thu hồi toàn bộ phiên của người dùng | [SEQ-UC03-10](by-usecase/seq-UC03-10.drawio) | [PNG](by-usecase/seq-UC03-10.png) | 26 |
| **UC03-11** | Phát lại đồng bộ hồ sơ người dùng | [SEQ-UC03-11](by-usecase/seq-UC03-11.drawio) | [PNG](by-usecase/seq-UC03-11.png) | 11 |
| **UC04-01** | Xem danh sách vai trò | [SEQ-UC04-01](by-usecase/seq-UC04-01.drawio) | [PNG](by-usecase/seq-UC04-01.png) | 13 |
| **UC04-02** | Tạo vai trò | [SEQ-UC04-02](by-usecase/seq-UC04-02.drawio) | [PNG](by-usecase/seq-UC04-02.png) | 18 |
| **UC04-03** | Cập nhật vai trò | [SEQ-UC04-03](by-usecase/seq-UC04-03.drawio) | [PNG](by-usecase/seq-UC04-03.png) | 27 |
| **UC04-04** | Xóa vai trò | [SEQ-UC04-04](by-usecase/seq-UC04-04.drawio) | [PNG](by-usecase/seq-UC04-04.png) | 24 |
| **UC04-05** | Xem danh mục quyền | [SEQ-UC04-05](by-usecase/seq-UC04-05.drawio) | [PNG](by-usecase/seq-UC04-05.png) | 13 |
| **UC04-06** | Tạo quyền | [SEQ-UC04-06](by-usecase/seq-UC04-06.drawio) | [PNG](by-usecase/seq-UC04-06.png) | 18 |
| **UC04-07** | Xem quyền của vai trò | [SEQ-UC04-07](by-usecase/seq-UC04-07.drawio) | [PNG](by-usecase/seq-UC04-07.png) | 17 |
| **UC04-08** | Gán quyền cho vai trò | [SEQ-UC04-08](by-usecase/seq-UC04-08.drawio) | [PNG](by-usecase/seq-UC04-08.png) | 31 |
| **UC04-09** | Gỡ quyền khỏi vai trò | [SEQ-UC04-09](by-usecase/seq-UC04-09.drawio) | [PNG](by-usecase/seq-UC04-09.png) | 50 |
| **UC04-10** | Xem vai trò của người dùng | [SEQ-UC04-10](by-usecase/seq-UC04-10.drawio) | [PNG](by-usecase/seq-UC04-10.png) | 15 |
| **UC04-11** | Gán vai trò cho người dùng | [SEQ-UC04-11](by-usecase/seq-UC04-11.drawio) | [PNG](by-usecase/seq-UC04-11.png) | 59 |
| **UC04-12** | Gỡ vai trò của người dùng | [SEQ-UC04-12](by-usecase/seq-UC04-12.drawio) | [PNG](by-usecase/seq-UC04-12.png) | 56 |
| **UC04-13** | Xem quyền trực tiếp của người dùng | [SEQ-UC04-13](by-usecase/seq-UC04-13.drawio) | [PNG](by-usecase/seq-UC04-13.png) | 15 |
| **UC04-14** | Gán quyền trực tiếp cho người dùng | [SEQ-UC04-14](by-usecase/seq-UC04-14.drawio) | [PNG](by-usecase/seq-UC04-14.png) | 64 |
| **UC04-15** | Gỡ quyền trực tiếp của người dùng | [SEQ-UC04-15](by-usecase/seq-UC04-15.drawio) | [PNG](by-usecase/seq-UC04-15.png) | 62 |
| **UC05-01** | Tra cứu danh sách tổ chức | [SEQ-UC05-01](by-usecase/seq-UC05-01.drawio) | [PNG](by-usecase/seq-UC05-01.png) | 34 |
| **UC05-02** | Xem chi tiết tổ chức | [SEQ-UC05-02](by-usecase/seq-UC05-02.drawio) | [PNG](by-usecase/seq-UC05-02.png) | 28 |
| **UC05-03** | Tìm người có thể làm chủ tổ chức | [SEQ-UC05-03](by-usecase/seq-UC05-03.drawio) | [PNG](by-usecase/seq-UC05-03.png) | 13 |
| **UC05-04** | Tạo tổ chức | [SEQ-UC05-04](by-usecase/seq-UC05-04.drawio) | [PNG](by-usecase/seq-UC05-04.png) | 55 |
| **UC05-05** | Gán / khôi phục chủ tổ chức | [SEQ-UC05-05](by-usecase/seq-UC05-05.drawio) | [PNG](by-usecase/seq-UC05-05.png) | 81 |
| **UC05-06** | Cập nhật thông tin tổ chức | [SEQ-UC05-06](by-usecase/seq-UC05-06.drawio) | [PNG](by-usecase/seq-UC05-06.png) | 39 |
| **UC05-07** | Vô hiệu hóa tổ chức | [SEQ-UC05-07](by-usecase/seq-UC05-07.drawio) | [PNG](by-usecase/seq-UC05-07.png) | 38 |
| **UC06-01** | Xem các tổ chức đang tham gia | [SEQ-UC06-01](by-usecase/seq-UC06-01.drawio) | [PNG](by-usecase/seq-UC06-01.png) | 14 |
| **UC06-02** | Xem thành viên tổ chức | [SEQ-UC06-02](by-usecase/seq-UC06-02.drawio) | [PNG](by-usecase/seq-UC06-02.png) | 40 |
| **UC06-03** | Tìm người để thêm vào tổ chức | [SEQ-UC06-03](by-usecase/seq-UC06-03.drawio) | [PNG](by-usecase/seq-UC06-03.png) | 28 |
| **UC06-04** | Thêm thành viên vào tổ chức | [SEQ-UC06-04](by-usecase/seq-UC06-04.drawio) | [PNG](by-usecase/seq-UC06-04.png) | 62 |
| **UC06-05** | Cập nhật trạng thái thành viên | [SEQ-UC06-05](by-usecase/seq-UC06-05.drawio) | [PNG](by-usecase/seq-UC06-05.png) | 69 |
| **UC06-06** | Loại thành viên khỏi tổ chức | [SEQ-UC06-06](by-usecase/seq-UC06-06.drawio) | [PNG](by-usecase/seq-UC06-06.png) | 73 |
| **UC06-07** | Xem vai trò thành viên | [SEQ-UC06-07](by-usecase/seq-UC06-07.drawio) | [PNG](by-usecase/seq-UC06-07.png) | 34 |
| **UC06-08** | Gán vai trò thành viên | [SEQ-UC06-08](by-usecase/seq-UC06-08.drawio) | [PNG](by-usecase/seq-UC06-08.png) | 64 |
| **UC06-09** | Gỡ vai trò thành viên | [SEQ-UC06-09](by-usecase/seq-UC06-09.drawio) | [PNG](by-usecase/seq-UC06-09.png) | 62 |
| **UC06-10** | Xem quyền trực tiếp của thành viên | [SEQ-UC06-10](by-usecase/seq-UC06-10.drawio) | [PNG](by-usecase/seq-UC06-10.png) | 34 |
| **UC06-11** | Gán quyền trực tiếp cho thành viên | [SEQ-UC06-11](by-usecase/seq-UC06-11.drawio) | [PNG](by-usecase/seq-UC06-11.png) | 68 |
| **UC06-12** | Gỡ quyền trực tiếp của thành viên | [SEQ-UC06-12](by-usecase/seq-UC06-12.drawio) | [PNG](by-usecase/seq-UC06-12.png) | 65 |
| **UC06-13** | Xem danh mục vai trò tổ chức | [SEQ-UC06-13](by-usecase/seq-UC06-13.drawio) | [PNG](by-usecase/seq-UC06-13.png) | 17 |
| **UC06-14** | Xem danh mục quyền tổ chức | [SEQ-UC06-14](by-usecase/seq-UC06-14.drawio) | [PNG](by-usecase/seq-UC06-14.png) | 17 |
| **UC06-15** | Chọn tổ chức đang hoạt động trên giao diện | [SEQ-UC06-15](by-usecase/seq-UC06-15.drawio) | [PNG](by-usecase/seq-UC06-15.png) | 4 |
| **UC07-01** | Tìm kiếm, lọc và duyệt danh sách sự kiện | [SEQ-UC07-01](by-usecase/seq-UC07-01.drawio) | [PNG](by-usecase/seq-UC07-01.png) | 12 |
| **UC07-02** | Xem chi tiết sự kiện công khai | [SEQ-UC07-02](by-usecase/seq-UC07-02.drawio) | [PNG](by-usecase/seq-UC07-02.png) | 13 |
| **UC07-03** | Xem sơ đồ ghế của suất diễn | [SEQ-UC07-03](by-usecase/seq-UC07-03.drawio) | [PNG](by-usecase/seq-UC07-03.png) | 43 |
| **UC07-04** | Xem sơ đồ suất diễn qua API legacy | [SEQ-UC07-04](by-usecase/seq-UC07-04.drawio) | [PNG](by-usecase/seq-UC07-04.png) | 24 |
| **UC07-05** | Xem sức chứa / trạng thái ghế hiện tại | [SEQ-UC07-05](by-usecase/seq-UC07-05.drawio) | [PNG](by-usecase/seq-UC07-05.png) | 16 |
| **UC07-06** | Theo dõi thay đổi tồn kho qua SSE legacy | [SEQ-UC07-06](by-usecase/seq-UC07-06.drawio) | [PNG](by-usecase/seq-UC07-06.png) | 11 |
| **UC07-07** | Theo dõi thay đổi ghế và sức chứa theo thời gian thực | [SEQ-UC07-07](by-usecase/seq-UC07-07.drawio) | [PNG](by-usecase/seq-UC07-07.png) | 9 |
| **UC07-08** | Chọn suất diễn để mua vé | [SEQ-UC07-08](by-usecase/seq-UC07-08.drawio) | [PNG](by-usecase/seq-UC07-08.png) | 3 |
| **UC07-09** | Chọn ghế hoặc số lượng vé không đánh số | [SEQ-UC07-09](by-usecase/seq-UC07-09.drawio) | [PNG](by-usecase/seq-UC07-09.png) | 3 |
| **UC07-10** | Xem điều khoản sử dụng / mua vé | [SEQ-UC07-10](by-usecase/seq-UC07-10.drawio) | [PNG](by-usecase/seq-UC07-10.png) | 3 |
| **UC08-01** | Tra cứu sự kiện toàn hệ thống | [SEQ-UC08-01](by-usecase/seq-UC08-01.drawio) | [PNG](by-usecase/seq-UC08-01.png) | 14 |
| **UC08-02** | Xem sự kiện với quyền quản trị | [SEQ-UC08-02](by-usecase/seq-UC08-02.drawio) | [PNG](by-usecase/seq-UC08-02.png) | 11 |
| **UC08-03** | Tra cứu sự kiện của ban tổ chức | [SEQ-UC08-03](by-usecase/seq-UC08-03.drawio) | [PNG](by-usecase/seq-UC08-03.png) | 30 |
| **UC08-04** | Xem chi tiết / bản nháp sự kiện của tổ chức | [SEQ-UC08-04](by-usecase/seq-UC08-04.drawio) | [PNG](by-usecase/seq-UC08-04.png) | 23 |
| **UC08-05** | Tạo sự kiện nháp | [SEQ-UC08-05](by-usecase/seq-UC08-05.drawio) | [PNG](by-usecase/seq-UC08-05.png) | 76 |
| **UC08-06** | Cập nhật sự kiện nháp | [SEQ-UC08-06](by-usecase/seq-UC08-06.drawio) | [PNG](by-usecase/seq-UC08-06.png) | 83 |
| **UC08-07** | Gửi duyệt / công bố sự kiện theo cấu hình | [SEQ-UC08-07](by-usecase/seq-UC08-07.drawio) | [PNG](by-usecase/seq-UC08-07.png) | 95 |
| **UC08-08** | Duyệt hoặc từ chối sự kiện | [SEQ-UC08-08](by-usecase/seq-UC08-08.drawio) | [PNG](by-usecase/seq-UC08-08.png) | 103 |
| **UC08-09** | Hủy sự kiện | [SEQ-UC08-09](by-usecase/seq-UC08-09.drawio) | [PNG](by-usecase/seq-UC08-09.png) | 48 |
| **UC08-10** | Nhân bản sự kiện thành bản nháp | [SEQ-UC08-10](by-usecase/seq-UC08-10.drawio) | [PNG](by-usecase/seq-UC08-10.png) | 19 |
| **UC08-11** | Sao chép liên kết mua vé của sự kiện | [SEQ-UC08-11](by-usecase/seq-UC08-11.drawio) | [PNG](by-usecase/seq-UC08-11.png) | 4 |
| **UC09-01** | Tạo địa điểm tổ chức | [SEQ-UC09-01](by-usecase/seq-UC09-01.drawio) | [PNG](by-usecase/seq-UC09-01.png) | 31 |
| **UC09-02** | Cập nhật địa điểm tổ chức | [SEQ-UC09-02](by-usecase/seq-UC09-02.drawio) | [PNG](by-usecase/seq-UC09-02.png) | 54 |
| **UC09-03** | Xem địa điểm tổ chức | [SEQ-UC09-03](by-usecase/seq-UC09-03.drawio) | [PNG](by-usecase/seq-UC09-03.png) | 11 |
| **UC09-04** | Đọc sơ đồ đang chỉnh sửa | [SEQ-UC09-04](by-usecase/seq-UC09-04.drawio) | [PNG](by-usecase/seq-UC09-04.png) | 58 |
| **UC09-05** | Xem snapshot phiên bản sơ đồ | [SEQ-UC09-05](by-usecase/seq-UC09-05.drawio) | [PNG](by-usecase/seq-UC09-05.png) | 92 |
| **UC09-06** | Thiết kế và lưu khu vực, hàng, ghế, ảnh nền | [SEQ-UC09-06](by-usecase/seq-UC09-06.drawio) | [PNG](by-usecase/seq-UC09-06.png) | 52 |
| **UC09-07** | Tạo phiên bản snapshot của sơ đồ | [SEQ-UC09-07](by-usecase/seq-UC09-07.drawio) | [PNG](by-usecase/seq-UC09-07.png) | 81 |
| **UC10-01** | Tạo suất diễn | [SEQ-UC10-01](by-usecase/seq-UC10-01.drawio) | [PNG](by-usecase/seq-UC10-01.png) | 50 |
| **UC10-02** | Hủy suất diễn | [SEQ-UC10-02](by-usecase/seq-UC10-02.drawio) | [PNG](by-usecase/seq-UC10-02.png) | 49 |
| **UC10-03** | Gán phiên bản sơ đồ cho suất diễn | [SEQ-UC10-03](by-usecase/seq-UC10-03.drawio) | [PNG](by-usecase/seq-UC10-03.png) | 49 |
| **UC10-04** | Tạo hạng vé | [SEQ-UC10-04](by-usecase/seq-UC10-04.drawio) | [PNG](by-usecase/seq-UC10-04.png) | 91 |
| **UC10-05** | Cập nhật giá, sức chứa và quy tắc hạng vé | [SEQ-UC10-05](by-usecase/seq-UC10-05.drawio) | [PNG](by-usecase/seq-UC10-05.png) | 70 |
| **UC10-06** | Đóng bán hạng vé | [SEQ-UC10-06](by-usecase/seq-UC10-06.drawio) | [PNG](by-usecase/seq-UC10-06.png) | 52 |
| **UC11-01** | Giữ chỗ ghế / vé GA | [SEQ-UC11-01](by-usecase/seq-UC11-01.drawio) | [PNG](by-usecase/seq-UC11-01.png) | 165 |
| **UC11-02** | Xem giữ chỗ và thời hạn còn lại | [SEQ-UC11-02](by-usecase/seq-UC11-02.drawio) | [PNG](by-usecase/seq-UC11-02.png) | 21 |
| **UC11-03** | Xem báo giá, phí và tổng tiền máy chủ | [SEQ-UC11-03](by-usecase/seq-UC11-03.drawio) | [PNG](by-usecase/seq-UC11-03.png) | 97 |
| **UC11-04** | Hủy giữ chỗ | [SEQ-UC11-04](by-usecase/seq-UC11-04.drawio) | [PNG](by-usecase/seq-UC11-04.png) | 106 |
| **UC11-05** | Tạo đơn mua vé từ giữ chỗ | [SEQ-UC11-05](by-usecase/seq-UC11-05.drawio) | [PNG](by-usecase/seq-UC11-05.png) | 144 |
| **UC11-06** | Hủy đơn chưa thanh toán | [SEQ-UC11-06](by-usecase/seq-UC11-06.drawio) | [PNG](by-usecase/seq-UC11-06.png) | 115 |
| **UC11-07** | Xem lịch sử đơn mua vé | [SEQ-UC11-07](by-usecase/seq-UC11-07.drawio) | [PNG](by-usecase/seq-UC11-07.png) | 21 |
| **UC11-08** | Xem trạng thái / chi tiết đơn mua vé | [SEQ-UC11-08](by-usecase/seq-UC11-08.drawio) | [PNG](by-usecase/seq-UC11-08.png) | 18 |
| **UC11-09** | Xem biên nhận của đơn đã thanh toán | [SEQ-UC11-09](by-usecase/seq-UC11-09.drawio) | [PNG](by-usecase/seq-UC11-09.png) | 13 |
| **UC11-10** | Nhập thông tin người mua và chấp thuận điều khoản | [SEQ-UC11-10](by-usecase/seq-UC11-10.drawio) | [PNG](by-usecase/seq-UC11-10.png) | 8 |
| **UC12-01** | Tạo yêu cầu thanh toán VNPAY | [SEQ-UC12-01](by-usecase/seq-UC12-01.drawio) | [PNG](by-usecase/seq-UC12-01.png) | 103 |
| **UC12-02** | Tiếp nhận và xác minh IPN VNPAY | [SEQ-UC12-02](by-usecase/seq-UC12-02.drawio) | [PNG](by-usecase/seq-UC12-02.png) | 156 |
| **UC12-03** | Tạo checkout PayPal | [SEQ-UC12-03](by-usecase/seq-UC12-03.drawio) | [PNG](by-usecase/seq-UC12-03.png) | 121 |
| **UC12-04** | Yêu cầu capture giao dịch PayPal | [SEQ-UC12-04](by-usecase/seq-UC12-04.drawio) | [PNG](by-usecase/seq-UC12-04.png) | 53 |
| **UC12-05** | Tiếp nhận và xác minh webhook PayPal | [SEQ-UC12-05](by-usecase/seq-UC12-05.drawio) | [PNG](by-usecase/seq-UC12-05.png) | 223 |
| **UC12-06** | Xem kết quả trở về từ cổng và trạng thái máy chủ | [SEQ-UC12-06](by-usecase/seq-UC12-06.drawio) | [PNG](by-usecase/seq-UC12-06.png) | 13 |
| **UC13-01** | Xem ví vé và chi tiết vé đã mua | [SEQ-UC13-01](by-usecase/seq-UC13-01.drawio) | [PNG](by-usecase/seq-UC13-01.png) | 38 |
| **UC13-02** | Xem mã QR của vé thuộc sở hữu | [SEQ-UC13-02](by-usecase/seq-UC13-02.drawio) | [PNG](by-usecase/seq-UC13-02.png) | 62 |
| **UC14-01** | Xem suất diễn để cấu hình vận hành cổng | [SEQ-UC14-01](by-usecase/seq-UC14-01.drawio) | [PNG](by-usecase/seq-UC14-01.png) | 22 |
| **UC14-02** | Phân công nhân viên cho suất và cổng | [SEQ-UC14-02](by-usecase/seq-UC14-02.drawio) | [PNG](by-usecase/seq-UC14-02.png) | 96 |
| **UC14-03** | Xem danh sách phân công | [SEQ-UC14-03](by-usecase/seq-UC14-03.drawio) | [PNG](by-usecase/seq-UC14-03.png) | 35 |
| **UC14-04** | Thu hồi phân công soát vé | [SEQ-UC14-04](by-usecase/seq-UC14-04.drawio) | [PNG](by-usecase/seq-UC14-04.png) | 54 |
| **UC14-05** | Tạo cổng soát vé | [SEQ-UC14-05](by-usecase/seq-UC14-05.drawio) | [PNG](by-usecase/seq-UC14-05.png) | 60 |
| **UC14-06** | Tra cứu nhân viên thuộc tổ chức | [SEQ-UC14-06](by-usecase/seq-UC14-06.drawio) | [PNG](by-usecase/seq-UC14-06.png) | 33 |
| **UC14-07** | Xem danh sách cổng của suất diễn | [SEQ-UC14-07](by-usecase/seq-UC14-07.drawio) | [PNG](by-usecase/seq-UC14-07.png) | 35 |
| **UC14-08** | Vô hiệu hóa cổng soát vé | [SEQ-UC14-08](by-usecase/seq-UC14-08.drawio) | [PNG](by-usecase/seq-UC14-08.png) | 49 |
| **UC14-09** | Kích hoạt lại cổng soát vé | [SEQ-UC14-09](by-usecase/seq-UC14-09.drawio) | [PNG](by-usecase/seq-UC14-09.png) | 49 |
| **UC15-01** | Quét QR và ghi nhận check-in trực tuyến | [SEQ-UC15-01](by-usecase/seq-UC15-01.drawio) | [PNG](by-usecase/seq-UC15-01.png) | 139 |
| **UC15-02** | Xem suất / cổng được phân công | [SEQ-UC15-02](by-usecase/seq-UC15-02.drawio) | [PNG](by-usecase/seq-UC15-02.png) | 12 |
| **UC15-03** | Tải bundle vé phục vụ soát ngoại tuyến | [SEQ-UC15-03](by-usecase/seq-UC15-03.drawio) | [PNG](by-usecase/seq-UC15-03.png) | 53 |
| **UC15-04** | Cập nhật thay đổi vé trong bundle ngoại tuyến | [SEQ-UC15-04](by-usecase/seq-UC15-04.drawio) | [PNG](by-usecase/seq-UC15-04.png) | 31 |
| **UC15-05** | Đồng bộ các lượt soát vé ngoại tuyến | [SEQ-UC15-05](by-usecase/seq-UC15-05.drawio) | [PNG](by-usecase/seq-UC15-05.png) | 97 |
| **UC15-06** | Tra cứu kết quả đồng bộ / xử lý xung đột | [SEQ-UC15-06](by-usecase/seq-UC15-06.drawio) | [PNG](by-usecase/seq-UC15-06.png) | 13 |
| **UC15-07** | Kiểm tra chữ ký QR và trạng thái vé | [SEQ-UC15-07](by-usecase/seq-UC15-07.drawio) | [PNG](by-usecase/seq-UC15-07.png) | 54 |
| **UC15-08** | Kiểm tra cổng và quyền phân công tại thời điểm quét | [SEQ-UC15-08](by-usecase/seq-UC15-08.drawio) | [PNG](by-usecase/seq-UC15-08.png) | 42 |
| **UC15-09** | Quét và lưu lượt soát khi mất mạng | [SEQ-UC15-09](by-usecase/seq-UC15-09.drawio) | [PNG](by-usecase/seq-UC15-09.png) | 7 |
| **UC15-10** | Cấu hình máy chủ cho ứng dụng Android scanner | [SEQ-UC15-10](by-usecase/seq-UC15-10.drawio) | [PNG](by-usecase/seq-UC15-10.png) | 5 |
| **UC15-11** | Cho phép camera và quét vé trong Android WebView | [SEQ-UC15-11](by-usecase/seq-UC15-11.drawio) | [PNG](by-usecase/seq-UC15-11.png) | 5 |
| **UC16-01** | Tra cứu đơn theo phạm vi quản trị / sự kiện | [SEQ-UC16-01](by-usecase/seq-UC16-01.drawio) | [PNG](by-usecase/seq-UC16-01.png) | 42 |
| **UC16-02** | Tra cứu đơn trên các sự kiện của tổ chức | [SEQ-UC16-02](by-usecase/seq-UC16-02.drawio) | [PNG](by-usecase/seq-UC16-02.png) | 27 |
| **UC16-03** | Xác nhận biên nhận thanh toán thủ công | [SEQ-UC16-03](by-usecase/seq-UC16-03.drawio) | [PNG](by-usecase/seq-UC16-03.png) | 43 |
| **UC16-04** | Phát hành / khôi phục vé cho đơn đã đủ điều kiện | [SEQ-UC16-04](by-usecase/seq-UC16-04.drawio) | [PNG](by-usecase/seq-UC16-04.png) | 50 |
| **UC16-05** | Đối soát thanh toán của đơn | [SEQ-UC16-05](by-usecase/seq-UC16-05.drawio) | [PNG](by-usecase/seq-UC16-05.png) | 202 |
| **UC17-01** | Xem tồn kho và tỷ lệ lấp đầy sự kiện | [SEQ-UC17-01](by-usecase/seq-UC17-01.drawio) | [PNG](by-usecase/seq-UC17-01.png) | 30 |
| **UC17-02** | Xem diễn biến bán vé theo thời gian | [SEQ-UC17-02](by-usecase/seq-UC17-02.drawio) | [PNG](by-usecase/seq-UC17-02.png) | 32 |
| **UC17-03** | Xem các đơn mua gần đây | [SEQ-UC17-03](by-usecase/seq-UC17-03.drawio) | [PNG](by-usecase/seq-UC17-03.png) | 46 |
| **UC17-04** | Xem tổng hợp vận hành check-in | [SEQ-UC17-04](by-usecase/seq-UC17-04.drawio) | [PNG](by-usecase/seq-UC17-04.png) | 44 |
| **UC17-05** | Xem tổng quan toàn bộ sự kiện của tổ chức | [SEQ-UC17-05](by-usecase/seq-UC17-05.drawio) | [PNG](by-usecase/seq-UC17-05.png) | 55 |
| **UC17-06** | Tra cứu người tham dự trên nhiều sự kiện | [SEQ-UC17-06](by-usecase/seq-UC17-06.drawio) | [PNG](by-usecase/seq-UC17-06.png) | 47 |
| **UC17-07** | Xem tổng quan bán vé của một sự kiện | [SEQ-UC17-07](by-usecase/seq-UC17-07.drawio) | [PNG](by-usecase/seq-UC17-07.png) | 41 |
| **UC17-08** | Tra cứu người tham dự của một sự kiện | [SEQ-UC17-08](by-usecase/seq-UC17-08.drawio) | [PNG](by-usecase/seq-UC17-08.png) | 48 |
| **UC17-09** | Xem báo cáo doanh thu sự kiện | [SEQ-UC17-09](by-usecase/seq-UC17-09.drawio) | [PNG](by-usecase/seq-UC17-09.png) | 46 |
| **UC18-01** | Tra cứu ngoại lệ thanh toán | [SEQ-UC18-01](by-usecase/seq-UC18-01.drawio) | [PNG](by-usecase/seq-UC18-01.png) | 12 |
| **UC18-02** | Đối soát ngoại lệ với provider | [SEQ-UC18-02](by-usecase/seq-UC18-02.drawio) | [PNG](by-usecase/seq-UC18-02.png) | 196 |
| **UC18-03** | Ghi nhận / bỏ ghi nhận đã xem ngoại lệ | [SEQ-UC18-03](by-usecase/seq-UC18-03.drawio) | [PNG](by-usecase/seq-UC18-03.png) | 21 |
| **UC18-04** | Yêu cầu hoàn toàn bộ giao dịch | [SEQ-UC18-04](by-usecase/seq-UC18-04.drawio) | [PNG](by-usecase/seq-UC18-04.png) | 245 |
| **UC18-05** | Xem báo cáo hoàn tiền theo ngày | [SEQ-UC18-05](by-usecase/seq-UC18-05.drawio) | [PNG](by-usecase/seq-UC18-05.png) | 9 |
| **UC19-01** | Xem danh sách chính sách phí | [SEQ-UC19-01](by-usecase/seq-UC19-01.drawio) | [PNG](by-usecase/seq-UC19-01.png) | 9 |
| **UC19-02** | Xem chi tiết chính sách phí | [SEQ-UC19-02](by-usecase/seq-UC19-02.drawio) | [PNG](by-usecase/seq-UC19-02.png) | 9 |
| **UC19-03** | So sánh hai phiên bản chính sách phí | [SEQ-UC19-03](by-usecase/seq-UC19-03.drawio) | [PNG](by-usecase/seq-UC19-03.png) | 14 |
| **UC19-04** | Tạo bản nháp chính sách phí | [SEQ-UC19-04](by-usecase/seq-UC19-04.drawio) | [PNG](by-usecase/seq-UC19-04.png) | 45 |
| **UC19-05** | Chỉnh sửa bản nháp chính sách phí | [SEQ-UC19-05](by-usecase/seq-UC19-05.drawio) | [PNG](by-usecase/seq-UC19-05.png) | 42 |
| **UC19-06** | Kiểm tra tính hợp lệ chính sách phí | [SEQ-UC19-06](by-usecase/seq-UC19-06.drawio) | [PNG](by-usecase/seq-UC19-06.png) | 25 |
| **UC19-07** | Công bố chính sách phí | [SEQ-UC19-07](by-usecase/seq-UC19-07.drawio) | [PNG](by-usecase/seq-UC19-07.png) | 41 |
| **UC20-01** | Tra cứu sự kiện để đối soát / chi trả | [SEQ-UC20-01](by-usecase/seq-UC20-01.drawio) | [PNG](by-usecase/seq-UC20-01.png) | 12 |
| **UC20-02** | Xem bảng kê chi trả theo sự kiện | [SEQ-UC20-02](by-usecase/seq-UC20-02.drawio) | [PNG](by-usecase/seq-UC20-02.png) | 30 |
| **UC20-03** | Đối soát khoản phải trả theo sự kiện | [SEQ-UC20-03](by-usecase/seq-UC20-03.drawio) | [PNG](by-usecase/seq-UC20-03.png) | 46 |
| **UC20-04** | Lên lịch chi trả theo sự kiện | [SEQ-UC20-04](by-usecase/seq-UC20-04.drawio) | [PNG](by-usecase/seq-UC20-04.png) | 46 |
| **UC20-05** | Xác nhận khoản chi trả theo sự kiện | [SEQ-UC20-05](by-usecase/seq-UC20-05.drawio) | [PNG](by-usecase/seq-UC20-05.png) | 46 |
| **UC20-06** | Xem bảng kê chi trả theo đơn | [SEQ-UC20-06](by-usecase/seq-UC20-06.drawio) | [PNG](by-usecase/seq-UC20-06.png) | 11 |
| **UC20-07** | Đối soát khoản phải trả theo đơn | [SEQ-UC20-07](by-usecase/seq-UC20-07.drawio) | [PNG](by-usecase/seq-UC20-07.png) | 35 |
| **UC20-08** | Lên lịch chi trả theo đơn | [SEQ-UC20-08](by-usecase/seq-UC20-08.drawio) | [PNG](by-usecase/seq-UC20-08.png) | 35 |
| **UC20-09** | Xác nhận khoản chi trả theo đơn | [SEQ-UC20-09](by-usecase/seq-UC20-09.drawio) | [PNG](by-usecase/seq-UC20-09.png) | 33 |
| **UC21-01** | Tải trực tiếp ảnh / tệp media | [SEQ-UC21-01](by-usecase/seq-UC21-01.drawio) | [PNG](by-usecase/seq-UC21-01.png) | 53 |
| **UC21-02** | Tạo URL upload có chữ ký | [SEQ-UC21-02](by-usecase/seq-UC21-02.drawio) | [PNG](by-usecase/seq-UC21-02.png) | 42 |
| **UC21-03** | Xác nhận upload qua URL đã ký | [SEQ-UC21-03](by-usecase/seq-UC21-03.drawio) | [PNG](by-usecase/seq-UC21-03.png) | 47 |
| **UC21-04** | Xem thông tin media thuộc quyền truy cập | [SEQ-UC21-04](by-usecase/seq-UC21-04.drawio) | [PNG](by-usecase/seq-UC21-04.png) | 29 |
| **UC21-05** | Tải / xem media được phép truy cập | [SEQ-UC21-05](by-usecase/seq-UC21-05.drawio) | [PNG](by-usecase/seq-UC21-05.png) | 63 |
| **UC21-06** | Xem thumbnail công khai | [SEQ-UC21-06](by-usecase/seq-UC21-06.drawio) | [PNG](by-usecase/seq-UC21-06.png) | 36 |
| **UC21-07** | Xóa mềm media | [SEQ-UC21-07](by-usecase/seq-UC21-07.drawio) | [PNG](by-usecase/seq-UC21-07.png) | 60 |
| **UC21-08** | Upload bytes qua URL local có chữ ký | [SEQ-UC21-08](by-usecase/seq-UC21-08.drawio) | [PNG](by-usecase/seq-UC21-08.png) | 87 |
| **UC21-09** | Tải bytes qua URL local có chữ ký | [SEQ-UC21-09](by-usecase/seq-UC21-09.drawio) | [PNG](by-usecase/seq-UC21-09.png) | 87 |
| **UC21-10** | Khởi tạo phiên upload tệp lớn | [SEQ-UC21-10](by-usecase/seq-UC21-10.drawio) | [PNG](by-usecase/seq-UC21-10.png) | 41 |
| **UC21-11** | Upload một phần của tệp lớn | [SEQ-UC21-11](by-usecase/seq-UC21-11.drawio) | [PNG](by-usecase/seq-UC21-11.png) | 39 |
| **UC21-12** | Xem các phần đã upload để tiếp tục phiên | [SEQ-UC21-12](by-usecase/seq-UC21-12.drawio) | [PNG](by-usecase/seq-UC21-12.png) | 33 |
| **UC21-13** | Hoàn tất ghép các phần upload | [SEQ-UC21-13](by-usecase/seq-UC21-13.drawio) | [PNG](by-usecase/seq-UC21-13.png) | 41 |
| **UC21-14** | Hủy phiên upload tệp lớn | [SEQ-UC21-14](by-usecase/seq-UC21-14.drawio) | [PNG](by-usecase/seq-UC21-14.png) | 33 |
| **UC21-15** | Tra cứu danh sách media theo quyền / tổ chức | [SEQ-UC21-15](by-usecase/seq-UC21-15.drawio) | [PNG](by-usecase/seq-UC21-15.png) | 26 |
| **UC22-01** | Đăng ký / cập nhật thiết bị nhận push | [SEQ-UC22-01](by-usecase/seq-UC22-01.drawio) | [PNG](by-usecase/seq-UC22-01.png) | 13 |
| **UC22-02** | Hủy kích hoạt thiết bị nhận push của mình | [SEQ-UC22-02](by-usecase/seq-UC22-02.drawio) | [PNG](by-usecase/seq-UC22-02.png) | 13 |
| **UC22-03** | Xem thiết bị nhận push đang hoạt động | [SEQ-UC22-03](by-usecase/seq-UC22-03.drawio) | [PNG](by-usecase/seq-UC22-03.png) | 10 |
| **UC22-04** | Xem tùy chọn nhận thông báo | [SEQ-UC22-04](by-usecase/seq-UC22-04.drawio) | [PNG](by-usecase/seq-UC22-04.png) | 19 |
| **UC22-05** | Cập nhật kênh và tùy chọn nhận thông báo | [SEQ-UC22-05](by-usecase/seq-UC22-05.drawio) | [PNG](by-usecase/seq-UC22-05.png) | 17 |
| **UC22-06** | Tìm kiếm / lọc thông báo của mình | [SEQ-UC22-06](by-usecase/seq-UC22-06.drawio) | [PNG](by-usecase/seq-UC22-06.png) | 12 |
| **UC22-07** | Xem số thông báo chưa đọc | [SEQ-UC22-07](by-usecase/seq-UC22-07.drawio) | [PNG](by-usecase/seq-UC22-07.png) | 8 |
| **UC22-08** | Xem danh sách thông báo của mình | [SEQ-UC22-08](by-usecase/seq-UC22-08.drawio) | [PNG](by-usecase/seq-UC22-08.png) | 14 |
| **UC22-09** | Đánh dấu thông báo đã đọc | [SEQ-UC22-09](by-usecase/seq-UC22-09.drawio) | [PNG](by-usecase/seq-UC22-09.png) | 21 |
| **UC22-10** | Xem thống kê thông báo cá nhân | [SEQ-UC22-10](by-usecase/seq-UC22-10.drawio) | [PNG](by-usecase/seq-UC22-10.png) | 20 |
| **UC22-11** | Nhận thông báo realtime trong phiên đăng nhập | [SEQ-UC22-11](by-usecase/seq-UC22-11.drawio) | [PNG](by-usecase/seq-UC22-11.png) | 5 |
| **UC23-01** | Xem danh sách template hệ thống | [SEQ-UC23-01](by-usecase/seq-UC23-01.drawio) | [PNG](by-usecase/seq-UC23-01.png) | 9 |
| **UC23-02** | Xem template theo định danh | [SEQ-UC23-02](by-usecase/seq-UC23-02.drawio) | [PNG](by-usecase/seq-UC23-02.png) | 10 |
| **UC23-03** | Tra cứu template theo mã | [SEQ-UC23-03](by-usecase/seq-UC23-03.drawio) | [PNG](by-usecase/seq-UC23-03.png) | 8 |
| **UC23-04** | Tạo template thông báo hệ thống | [SEQ-UC23-04](by-usecase/seq-UC23-04.drawio) | [PNG](by-usecase/seq-UC23-04.png) | 15 |
| **UC23-05** | Cập nhật thông tin / kênh của template | [SEQ-UC23-05](by-usecase/seq-UC23-05.drawio) | [PNG](by-usecase/seq-UC23-05.png) | 12 |
| **UC23-06** | Xem lịch sử phiên bản template | [SEQ-UC23-06](by-usecase/seq-UC23-06.drawio) | [PNG](by-usecase/seq-UC23-06.png) | 12 |
| **UC23-07** | Xem một phiên bản template | [SEQ-UC23-07](by-usecase/seq-UC23-07.drawio) | [PNG](by-usecase/seq-UC23-07.png) | 8 |
| **UC23-08** | Tạo phiên bản nội dung template mới | [SEQ-UC23-08](by-usecase/seq-UC23-08.drawio) | [PNG](by-usecase/seq-UC23-08.png) | 21 |
| **UC24-01** | Tạo và gửi thông báo thủ công cho chính mình | [SEQ-UC24-01](by-usecase/seq-UC24-01.drawio) | [PNG](by-usecase/seq-UC24-01.png) | 81 |
| **UC24-02** | Xem trước nội dung thông báo | [SEQ-UC24-02](by-usecase/seq-UC24-02.drawio) | [PNG](by-usecase/seq-UC24-02.png) | 18 |
| **UC24-03** | Lên lịch gửi thông báo cho chính mình | [SEQ-UC24-03](by-usecase/seq-UC24-03.drawio) | [PNG](by-usecase/seq-UC24-03.png) | 28 |
| **UC24-04** | Hủy lịch gửi thông báo của mình | [SEQ-UC24-04](by-usecase/seq-UC24-04.drawio) | [PNG](by-usecase/seq-UC24-04.png) | 27 |
| **UC24-05** | Xem danh mục khóa cấu hình thông báo | [SEQ-UC24-05](by-usecase/seq-UC24-05.drawio) | [PNG](by-usecase/seq-UC24-05.png) | 21 |
| **UC24-06** | Chọn sự kiện thuộc tổ chức để cấu hình | [SEQ-UC24-06](by-usecase/seq-UC24-06.drawio) | [PNG](by-usecase/seq-UC24-06.png) | 30 |
| **UC24-07** | Xem cấu hình thông báo theo scope | [SEQ-UC24-07](by-usecase/seq-UC24-07.drawio) | [PNG](by-usecase/seq-UC24-07.png) | 48 |
| **UC24-08** | Lưu cấu hình thông báo theo scope | [SEQ-UC24-08](by-usecase/seq-UC24-08.drawio) | [PNG](by-usecase/seq-UC24-08.png) | 57 |
| **UC24-09** | Xem trước cấu hình thông báo theo scope | [SEQ-UC24-09](by-usecase/seq-UC24-09.drawio) | [PNG](by-usecase/seq-UC24-09.png) | 51 |
| **UC25-01** | Tra cứu nhật ký audit hệ thống | [SEQ-UC25-01](by-usecase/seq-UC25-01.drawio) | [PNG](by-usecase/seq-UC25-01.png) | 19 |
| **UC25-02** | Xem số sự kiện outbox còn tồn | [SEQ-UC25-02](by-usecase/seq-UC25-02.drawio) | [PNG](by-usecase/seq-UC25-02.png) | 10 |
| **UC25-03** | Tra cứu sự kiện bị cách ly | [SEQ-UC25-03](by-usecase/seq-UC25-03.drawio) | [PNG](by-usecase/seq-UC25-03.png) | 9 |
| **UC25-04** | Phát lại sự kiện bị cách ly | [SEQ-UC25-04](by-usecase/seq-UC25-04.drawio) | [PNG](by-usecase/seq-UC25-04.png) | 14 |
| **UC25-05** | Bỏ xử lý sự kiện bị cách ly kèm lý do | [SEQ-UC25-05](by-usecase/seq-UC25-05.drawio) | [PNG](by-usecase/seq-UC25-05.png) | 14 |
| **UC25-06** | Xem lịch sử thao tác trên sự kiện cách ly | [SEQ-UC25-06](by-usecase/seq-UC25-06.drawio) | [PNG](by-usecase/seq-UC25-06.png) | 9 |
| **UC25-07** | Kiểm tra API còn hoạt động | [SEQ-UC25-07](by-usecase/seq-UC25-07.drawio) | [PNG](by-usecase/seq-UC25-07.png) | 4 |
| **UC25-08** | Xem phiên bản triển khai | [SEQ-UC25-08](by-usecase/seq-UC25-08.drawio) | [PNG](by-usecase/seq-UC25-08.png) | 2 |
| **UC25-09** | Kiểm tra độ sẵn sàng API và dependency | [SEQ-UC25-09](by-usecase/seq-UC25-09.drawio) | [PNG](by-usecase/seq-UC25-09.png) | 3 |
| **UC25-10** | Kiểm tra sức khỏe outbox | [SEQ-UC25-10](by-usecase/seq-UC25-10.drawio) | [PNG](by-usecase/seq-UC25-10.png) | 2 |
| **UC25-11** | Kiểm tra worker phát hành vé còn hoạt động | [SEQ-UC25-11](by-usecase/seq-UC25-11.drawio) | [PNG](by-usecase/seq-UC25-11.png) | 2 |
| **UC25-12** | Kiểm tra worker phát hành vé sẵn sàng | [SEQ-UC25-12](by-usecase/seq-UC25-12.drawio) | [PNG](by-usecase/seq-UC25-12.png) | 1 |
| **UC26-01** | Trả ghế được giữ quá hạn | [SEQ-UC26-01](by-usecase/seq-UC26-01.drawio) | [PNG](by-usecase/seq-UC26-01.png) | 32 |
| **UC26-02** | Trả sức chứa GA được giữ quá hạn | [SEQ-UC26-02](by-usecase/seq-UC26-02.drawio) | [PNG](by-usecase/seq-UC26-02.png) | 31 |
| **UC26-03** | Đánh dấu đơn quá hạn thanh toán | [SEQ-UC26-03](by-usecase/seq-UC26-03.drawio) | [PNG](by-usecase/seq-UC26-03.png) | 4 |
| **UC26-04** | Cập nhật vòng đời suất diễn và lịch mở / đóng bán | [SEQ-UC26-04](by-usecase/seq-UC26-04.drawio) | [PNG](by-usecase/seq-UC26-04.png) | 28 |
| **UC26-05** | Khởi tạo tồn kho khi sự kiện được công bố | [SEQ-UC26-05](by-usecase/seq-UC26-05.drawio) | [PNG](by-usecase/seq-UC26-05.png) | 106 |
| **UC26-06** | Ghi nhận đã xử lý sự kiện vòng đời catalog | [SEQ-UC26-06](by-usecase/seq-UC26-06.drawio) | [PNG](by-usecase/seq-UC26-06.png) | 2 |
| **UC26-07** | Đối soát thanh toán / hoàn tiền đang chờ xác minh | [SEQ-UC26-07](by-usecase/seq-UC26-07.drawio) | [PNG](by-usecase/seq-UC26-07.png) | 89 |
| **UC26-08** | Đưa khoản thu vào luồng hoàn tiền khi hủy sự kiện / suất | [SEQ-UC26-08](by-usecase/seq-UC26-08.drawio) | [PNG](by-usecase/seq-UC26-08.png) | 77 |
| **UC26-09** | Chuyển yêu cầu phát hành vé vào queue chuyên dụng | [SEQ-UC26-09](by-usecase/seq-UC26-09.drawio) | [PNG](by-usecase/seq-UC26-09.png) | 26 |
| **UC26-10** | Phát hành vé sau khi xác minh thanh toán | [SEQ-UC26-10](by-usecase/seq-UC26-10.drawio) | [PNG](by-usecase/seq-UC26-10.png) | 84 |
| **UC26-11** | Khôi phục phát hành vé còn thiếu của đơn đã trả tiền | [SEQ-UC26-11](by-usecase/seq-UC26-11.drawio) | [PNG](by-usecase/seq-UC26-11.png) | 49 |
| **UC26-12** | Thu hồi vé sau hoàn tiền đã được xác minh | [SEQ-UC26-12](by-usecase/seq-UC26-12.drawio) | [PNG](by-usecase/seq-UC26-12.png) | 54 |
| **UC26-13** | Đối chiếu số liệu tài chính của đơn theo tác vụ nền | [SEQ-UC26-13](by-usecase/seq-UC26-13.drawio) | [PNG](by-usecase/seq-UC26-13.png) | 20 |
| **UC26-14** | Đối chiếu giữ chỗ, đơn và tồn kho theo tác vụ nền | [SEQ-UC26-14](by-usecase/seq-UC26-14.drawio) | [PNG](by-usecase/seq-UC26-14.png) | 18 |
| **UC26-15** | Phân phối thay đổi tồn kho tới các phiên đang xem | [SEQ-UC26-15](by-usecase/seq-UC26-15.drawio) | [PNG](by-usecase/seq-UC26-15.png) | 5 |
| **UC26-16** | Dọn dữ liệu idempotency / audit Admission quá hạn | [SEQ-UC26-16](by-usecase/seq-UC26-16.drawio) | [PNG](by-usecase/seq-UC26-16.png) | 21 |
| **UC26-17** | Dọn ngân sách rate limit Admission hết hạn | [SEQ-UC26-17](by-usecase/seq-UC26-17.drawio) | [PNG](by-usecase/seq-UC26-17.png) | 10 |
| **UC26-18** | Dọn bản ghi idempotency Booking hết hạn | [SEQ-UC26-18](by-usecase/seq-UC26-18.drawio) | [PNG](by-usecase/seq-UC26-18.png) | 5 |
| **UC26-19** | Dọn ngân sách rate limit Booking hết hạn | [SEQ-UC26-19](by-usecase/seq-UC26-19.drawio) | [PNG](by-usecase/seq-UC26-19.png) | 6 |
| **UC26-20** | Dọn token / authorization OpenIddict hết hạn | [SEQ-UC26-20](by-usecase/seq-UC26-20.drawio) | [PNG](by-usecase/seq-UC26-20.png) | 4 |
| **UC26-21** | Khởi tạo tài khoản quản trị bootstrap theo cấu hình | [SEQ-UC26-21](by-usecase/seq-UC26-21.drawio) | [PNG](by-usecase/seq-UC26-21.png) | 69 |
| **UC26-22** | Nhập tài khoản Keycloak legacy theo cấu hình chuyển đổi | [SEQ-UC26-22](by-usecase/seq-UC26-22.drawio) | [PNG](by-usecase/seq-UC26-22.png) | 39 |
| **UC26-23** | Giao sự kiện outbox và retry theo chính sách | [SEQ-UC26-23](by-usecase/seq-UC26-23.drawio) | [PNG](by-usecase/seq-UC26-23.png) | 28 |
| **UC26-24** | Dọn lịch sử outbox theo retention | [SEQ-UC26-24](by-usecase/seq-UC26-24.drawio) | [PNG](by-usecase/seq-UC26-24.png) | 7 |
| **UC26-25** | Chuyển bản sao sự kiện thanh toán tới feed tùy chọn | [SEQ-UC26-25](by-usecase/seq-UC26-25.drawio) | [PNG](by-usecase/seq-UC26-25.png) | 22 |
| **UC27-01** | Kiểm tra truy cập tài nguyên thành viên (API mẫu) | [SEQ-UC27-01](by-usecase/seq-UC27-01.drawio) | [PNG](by-usecase/seq-UC27-01.png) | 6 |
| **UC27-02** | Kiểm tra tài nguyên có che giấu kết quả từ chối (API mẫu) | [SEQ-UC27-02](by-usecase/seq-UC27-02.drawio) | [PNG](by-usecase/seq-UC27-02.png) | 14 |
| **UC27-03** | Gửi thông báo realtime qua API tích hợp | [SEQ-UC27-03](by-usecase/seq-UC27-03.drawio) | [PNG](by-usecase/seq-UC27-03.png) | 13 |
| **UC27-04** | Tạo sự kiện demo để kiểm thử outbox | [SEQ-UC27-04](by-usecase/seq-UC27-04.drawio) | [PNG](by-usecase/seq-UC27-04.png) | 42 |
| **UC27-05** | Chốt hold trực tiếp qua API vận hành nội bộ | [SEQ-UC27-05](by-usecase/seq-UC27-05.drawio) | [PNG](by-usecase/seq-UC27-05.png) | 77 |
| **UC27-06** | Mô phỏng webhook PayPal trên môi trường thử nghiệm | [SEQ-UC27-06](by-usecase/seq-UC27-06.drawio) | [PNG](by-usecase/seq-UC27-06.png) | 154 |
| **UC27-07** | Thử tạo giao dịch từ trang kiểm thử thanh toán | [SEQ-UC27-07](by-usecase/seq-UC27-07.drawio) | [PNG](by-usecase/seq-UC27-07.png) | 173 |
| **UC27-08** | Thử hiển thị sơ đồ ghế benchmark | [SEQ-UC27-08](by-usecase/seq-UC27-08.drawio) | [PNG](by-usecase/seq-UC27-08.png) | 3 |
| **UC27-09** | Xem trang mẫu và thử nghiệm theme quản trị | [SEQ-UC27-09](by-usecase/seq-UC27-09.drawio) | [PNG](by-usecase/seq-UC27-09.png) | 2 |
| **UC27-10** | Mô phỏng kênh SMS qua Telegram hoặc log | [SEQ-UC27-10](by-usecase/seq-UC27-10.drawio) | [PNG](by-usecase/seq-UC27-10.png) | 9 |
| **UC27-11** | Cấp token cho dịch vụ tích hợp được ủy quyền | [SEQ-UC27-11](by-usecase/seq-UC27-11.drawio) | [PNG](by-usecase/seq-UC27-11.png) | 3 |
| **UC28-01** | Gửi email vé QR sau khi phát hành đủ vé | [SEQ-UC28-01](by-usecase/seq-UC28-01.drawio) | [PNG](by-usecase/seq-UC28-01.png) | 106 |
| **UC28-02** | Thông báo khoản thanh toán đến muộn cần xử lý | [SEQ-UC28-02](by-usecase/seq-UC28-02.drawio) | [PNG](by-usecase/seq-UC28-02.png) | 8 |
| **UC28-03** | Thông báo hủy sự kiện cho người liên quan | [SEQ-UC28-03](by-usecase/seq-UC28-03.drawio) | [PNG](by-usecase/seq-UC28-03.png) | 16 |
| **UC28-04** | Gửi email xác nhận tài khoản | [SEQ-UC28-04](by-usecase/seq-UC28-04.drawio) | [PNG](by-usecase/seq-UC28-04.png) | 48 |
| **UC28-05** | Gửi email đặt lại mật khẩu | [SEQ-UC28-05](by-usecase/seq-UC28-05.drawio) | [PNG](by-usecase/seq-UC28-05.png) | 47 |
| **UC28-06** | Gửi thông báo mật khẩu đã thay đổi | [SEQ-UC28-06](by-usecase/seq-UC28-06.drawio) | [PNG](by-usecase/seq-UC28-06.png) | 44 |
| **UC28-07** | Đồng bộ hồ sơ người nhận thông báo | [SEQ-UC28-07](by-usecase/seq-UC28-07.drawio) | [PNG](by-usecase/seq-UC28-07.png) | 18 |
| **UC28-08** | Thông báo yêu cầu / kết quả hoàn tiền | [SEQ-UC28-08](by-usecase/seq-UC28-08.drawio) | [PNG](by-usecase/seq-UC28-08.png) | 11 |
| **UC28-09** | Xử lý yêu cầu thông báo từ queue và retry | [SEQ-UC28-09](by-usecase/seq-UC28-09.drawio) | [PNG](by-usecase/seq-UC28-09.png) | 89 |
| **UC28-10** | Gửi thông báo khi đến lịch | [SEQ-UC28-10](by-usecase/seq-UC28-10.drawio) | [PNG](by-usecase/seq-UC28-10.png) | 70 |
| **UC28-11** | Khởi tạo template / cấu hình thông báo mặc định | [SEQ-UC28-11](by-usecase/seq-UC28-11.drawio) | [PNG](by-usecase/seq-UC28-11.png) | 46 |
| **UC28-12** | Ghi nhận media đã sẵn sàng theo sự kiện | [SEQ-UC28-12](by-usecase/seq-UC28-12.drawio) | [PNG](by-usecase/seq-UC28-12.png) | 2 |
| **UC28-13** | Xóa object / variant sau khi media bị xóa | [SEQ-UC28-13](by-usecase/seq-UC28-13.drawio) | [PNG](by-usecase/seq-UC28-13.png) | 4 |
| **UC28-14** | Hủy / dọn phiên upload hết hạn | [SEQ-UC28-14](by-usecase/seq-UC28-14.drawio) | [PNG](by-usecase/seq-UC28-14.png) | 15 |
| **UC28-15** | Chuyển mã video và tạo variant | [SEQ-UC28-15](by-usecase/seq-UC28-15.drawio) | [PNG](by-usecase/seq-UC28-15.png) | 49 |
| **UC28-16** | Gửi push notification tới thiết bị đã đăng ký | [SEQ-UC28-16](by-usecase/seq-UC28-16.drawio) | [PNG](by-usecase/seq-UC28-16.png) | 21 |

## Xuất lại PNG

Chạy `& ./docs/diagrams/sequence/export-png.ps1` từ root repository. Script gọi draw.io CLI cho toàn bộ thư mục và kiểm tra file PNG tương ứng. Tham số `-DrawioPath` cho phép đổi đường dẫn executable; `-Height` mặc định 3.000 pixel để tránh lỗi render ảnh khổ lớn.
