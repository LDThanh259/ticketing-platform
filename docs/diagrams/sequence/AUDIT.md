# Rà soát sequence theo từng use case

## Kết quả

- Trước rà soát: 7 sequence tổng hợp; không có ánh xạ 1:1 với 284 use case. Không quy đổi tên tương tự thành bằng chứng đã đủ sequence.
- Sau bổ sung: **284/284 UC có đúng một sequence**, **0 UC thiếu**, **0 UC có nhiều sequence trong bộ chuẩn**, **0 sequence mồ côi**.
- 284 file `.drawio`, mỗi file một diagram/page ngang, XML không nén, đúng ID `SEQ-UCxx-yy`, message đánh số liên tục.
- Mọi id/source/target/parent hợp lệ; edge nối vào umlLifeline; shape trong page; mọi căn cứ path/dòng source tồn tại.
- 535 file C# parse không lỗi; dữ liệu lời gọi từ Roslyn đọc trực tiếp source. Caller frontend đối chiếu từ TypeScript AST của 226 file. Không dùng reflection runner hoặc nạp test assembly.

## Phân loại bộ chuẩn

| Nhóm UC | Sequence |
|---|---:|
| UC01 | 8 |
| UC02 | 14 |
| UC03 | 11 |
| UC04 | 15 |
| UC05 | 7 |
| UC06 | 15 |
| UC07 | 10 |
| UC08 | 11 |
| UC09 | 7 |
| UC10 | 6 |
| UC11 | 10 |
| UC12 | 6 |
| UC13 | 2 |
| UC14 | 9 |
| UC15 | 11 |
| UC16 | 5 |
| UC17 | 9 |
| UC18 | 5 |
| UC19 | 7 |
| UC20 | 9 |
| UC21 | 15 |
| UC22 | 11 |
| UC23 | 8 |
| UC24 | 9 |
| UC25 | 12 |
| UC26 | 25 |
| UC27 | 11 |
| UC28 | 16 |

## Giới hạn đã ghi rõ

Đây là mô hình tĩnh có căn cứ source. DI PostgreSQL được chọn khi có implementation phù hợp, nhánh InMemory không nhân thành use case mới. Interface nhiều implementation/provider giữ abstraction nếu chưa xác định chắc. Các callback truyền qua delegate chỉ mở rộng khi giữ được binding từ call site; đích chưa phân giải ghi rõ, không tự đoán. Các call sâu được giữ ở contract kèm source, không xem là đã mô tả mọi dòng implementation.

Nhánh UI, worker, API, integration có entry khác nhau; không thêm API/Database giả vào thao tác chỉ đổi UI. API host và worker health host không bị gộp nhầm. Các use case include có ngữ cảnh caller thay vì bịa route độc lập. Với UC OpenIddict machine token, các bước framework được ghi là abstraction dựa trên cấu hình.

Không sửa source ứng dụng, không gọi provider hay giao dịch thật, không chạy backend/frontend test nghiệp vụ. Các kiểm tra trên không chứng nhận runtime. Bảy file tổng hợp và PNG hiện có được giữ nguyên. **Bộ mới đã export đủ 284 PNG bằng draw.io CLI**; kiểm tra render trực quan theo mẫu, chưa rà bằng mắt toàn bộ ảnh.

## Rà nội dung ngoài kiểm đếm

- Giữ chỗ có CreateHoldHandler → InventoryReservationService → PostgreSQL và HoldStatus.Active.
- Tạo đơn có CreateOrderHandler và OrderStatus.PendingPayment.
- IPN VNPAY đi qua Retry wrapper tới PaymentSettlementService và PaymentStatus.Paid trong nhánh xác minh hợp lệ.
- Worker phát hành vé có TicketIssuer, TicketStatus.Issued và RabbitMQ; không chỉ vẽ ACK queue.
- Hoàn tiền / thu hồi có TicketRevoker và trạng thái Revoked; gửi email vé có NotificationService → EmailService → Brevo.
- Đổi ngôn ngữ UI không có PostgreSQL giả.
- Biểu thức ternary/short-circuit được trích thành nhánh, không coi hai nhánh là hai lời gọi luôn chạy liên tiếp. return; và throw; được giữ trong nhánh kết thúc tương ứng.
- Binding GetRequiredService<T> và generic retry callback lấy từ khai báo syntax khi semantic symbol chưa phân giải được; registration IPaymentSettlementService dùng RetryingPaymentSettlementService theo PaymentModuleExtensions. Default interface implementation không thay thế override cụ thể khi override có trong source.

Đã kiểm tra lại bijection sau khi chèn thuộc tính liên kết hai chiều vào XML và cột Sequence trong bảng use case. Các kiểm tra này tập trung vào nội dung/cấu trúc, không thay cho render bằng draw.io hoặc chạy nghiệp vụ.

## Export PNG — 27/10/2026

- CLI: `F:/Apps/draw.io/draw.io.exe --export --format png --output <thư mục> <thư mục>`.
- Kết quả: **284/284 PNG**, tên file khớp 1:1 với `.drawio`; không thiếu hoặc thừa ảnh trong `by-usecase/`.
- Tất cả ảnh có chữ ký/định dạng PNG, CRC/chunk hợp lệ và kích thước dương; đã decode toàn bộ ảnh và kiểm tra vùng cuối không trắng hoàn toàn để phát hiện lỗi render bị cắt. [PNG-MANIFEST.csv](PNG-MANIFEST.csv) lưu kích thước, dung lượng và SHA-256.
- Đã mở xem mẫu render; kiểm tra file tự động không chứng nhận mọi nhãn/đường nối đều đạt yêu cầu trình bày.
- Lần xuất tỷ lệ 1 dừng tại UC12-05. Sau khi thử tỷ lệ 0,5, kiểm tra vùng cuối tiếp tục phát hiện ảnh bị render thiếu. Đã xuất lại riêng các ảnh có phần cuối trắng bằng --height 3000. Danh sách trong PNG-RESIZED.json và chế độ xuất trong manifest. Các sơ đồ dài sẽ có chữ nhỏ khi xem toàn cảnh; dùng file drawio để đọc chi tiết.
- Chromium báo lỗi GPU cache ở stderr lúc khởi động; kết quả xuất ảnh được kiểm tra độc lập.
