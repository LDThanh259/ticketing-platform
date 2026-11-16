# Phân công agent: map, suất diễn và loại vé

Ngày: 2026-11-07. Trạng thái: kế hoạch giao việc, chưa khởi chạy agent triển khai.

## Nguồn nghiệp vụ

Đọc toàn bộ [báo cáo gốc](map-show-ticket-business-ux-source-2026-11-07.txt) trước khi thực hiện. Tài liệu này chia công việc, không thay thế báo cáo. Nếu phát hiện mâu thuẫn, ghi rõ trong đầu ra thiết kế trước khi code.

## Ràng buộc chung

- Một loại vé tối đa một khu; một khu tối đa một loại vé có hiệu lực trong mỗi suất.
- GA lấy số lượng bán từ loại vé; không nhập capacity GA riêng trong editor.
- Ghế cố định lấy toàn bộ ghế hoạt động của khu; không chia ghế giữa các loại vé.
- Tạo sự kiện, suất và loại vé trước; lưu nháp rồi mở editor. Sau đó mọi cấu hình thực hiện được ngay trong editor.
- Map sự kiện độc lập map mẫu địa điểm. Các suất giữ snapshot và liên kết riêng.
- Lưu nháp cho phép thiếu cấu hình; lưu cấu hình kiểm tra trạng thái cuối và ghi nhất quán.
- Không tự sửa dữ liệu legacy đang bán hoặc xuất bản để ép về mô hình mới.
- Tuân thủ AGENTS.md. Có .codegraph thì dùng CodeGraph trước khi tìm hiểu code. Coding áp dụng ponytail; UI áp dụng ui-ux-pro-max, query --stack react. Không tự bật live preview.
- Backend test dùng scripts/test.ps1, một process mỗi suite. Kiểm tra SDK trước khi chạy; không báo pass nếu môi trường chặn test.
- Không triển khai lên môi trường đang dùng hoặc áp dụng migration vào DB thật trong các nhiệm vụ này.
- Không mở rộng nhiều vé/khu, nhiều khu/vé, realtime cộng tác hoặc merge UI.

## Điều phối

| Agent | Nhiệm vụ | Phụ thuộc | Phạm vi sở hữu chính |
|---|---|---|---|
| A1 | Chốt thiết kế và hợp đồng | Không | Tài liệu thiết kế, contract đề xuất |
| A2 | Domain, persistence, migration | A1 | Entity, DbContext, migration |
| A3 | API editor và lưu nhất quán | A2 | Application, controller, contract API |
| A4 | Map Editor hợp nhất | Contract A1; tích hợp sau A3 | Frontend map, component liên quan |
| A5 | Nối wizard tạo/edit sự kiện | A3 và A4 | Frontend createEvent, điều hướng |
| A6 | Publish, inventory, booking | A3 | Các luồng downstream backend/public reader |
| A7 | Kiểm thử tích hợp, nghiệm thu | A2–A6 | Kiểm thử tích hợp và báo cáo nghiệm thu |

Thứ tự chính: A1 → A2 → A3 → A4 → A5 → A7. A6 có thể chạy cùng A4 sau A3. A4 chỉ chuẩn bị UI độc lập sau khi contract A1 đã chốt; không tự giả định contract.

Không để hai agent cùng sửa migration của một DbContext, MapEditorPage hoặc một handler. Agent cần sửa ngoài phạm vi phải phối hợp với chủ sở hữu trước. Điều phối viên tích hợp thay đổi, kiểm tra contract và giải quyết xung đột; không giao các gói phụ thuộc khi đầu vào chưa sẵn sàng.

## A1 — Khảo sát, chốt thiết kế và hợp đồng

**Prompt giao việc:** Đọc báo cáo gốc và đối chiếu với code hiện tại. Thiết kế giải pháp tối thiểu đáp ứng nghiệp vụ. Chỉ tạo tài liệu thiết kế, chưa sửa code nghiệp vụ hoặc tạo migration.

Phải chốt:

1. Dạng bản nháp theo sự kiện nhưng giữ được map khác nhau theo suất; nguồn khởi tạo và quy tắc đổi suất.
2. Nguồn dữ liệu chính thức và thay đổi đang chờ trong DraftJson; revision, giới hạn kích thước và schema version.
3. Snapshot riêng sự kiện, quyền đọc và cách bỏ phụ thuộc revision live địa điểm.
4. Transaction Catalog/MapDefinition trên hạ tầng hiện có; phương án snapshot chưa được tham chiếu nếu không chung transaction.
5. Chế độ Unconfigured/GA chung/Mapped; số dự kiến so với số chính thức.
6. Unique index cho liên kết có hiệu lực: trạng thái nào được tính, xử lý đóng vé và dữ liệu legacy vi phạm.
7. Nguồn giới hạn vật lý nếu đang có; không tự suy diễn GaCapacity cũ là giới hạn an toàn bất biến.
8. Ma trận trạng thái/quyền cho tạo, sửa, xóa, hủy suất và loại vé. Kiểm tra downstream trước khi cho xóa.
9. Contract tải editor, lưu nháp, CRUD suất/vé, lưu cấu hình suất và preview; danh sách liên kết vẫn ép 1–1.
10. Retry khi commit thành công nhưng mất phản hồi; cách phát hiện xung đột.

**Đầu ra:** docs/requirements/map-show-ticket-technical-design.md, gồm decision, API payload/mã lỗi, schema/index, ma trận trạng thái, caller ảnh hưởng và test matrix. Chỉ rõ phần xác minh từ code và phần chưa kiểm chứng trên DB chạy thật.

**Hoàn thành:** không còn mâu thuẫn về map chung/map riêng suất; transaction, constraint và legacy có phương án cụ thể. Không đưa ước lượng hệ số chưa có căn cứ vào thiết kế.

## A2 — Domain, persistence và migration

**Prompt giao việc:** Theo thiết kế A1, triển khai entity, EF mapping và migration tối thiểu. Giữ ID và lõi Show → MapVersion → TicketType → khu/ghế. Không áp dụng migration vào DB thật.

Phạm vi:

- Lưu bản nháp server, revision/schema version và dữ liệu theo suất.
- Chế độ bán loại vé; revision cấu hình suất; nguồn gốc snapshot nếu thiết kế yêu cầu.
- Domain sửa giờ suất và liên kết toàn khu theo trạng thái được phép.
- Constraint một khu/một vé có hiệu lực; kiểm tra duplicate trước khi siết constraint.
- Backfill legacy, không tự gộp/xóa hoặc chuyển map đang dùng sang map live mới nhất.
- Giữ bảng phân bổ ghế nếu downstream còn cần; server là bên sinh từ toàn khu.

**Đầu ra:** code, migration/model snapshot, truy vấn/công cụ preflight, hướng dẫn rollout/rollback và test persistence có ý nghĩa.

**Hoàn thành:** schema nhất quán; duplicate và legacy có đường xử lý; migration không mặc định thành công khi còn dữ liệu vi phạm. Nêu rõ thao tác rollback nào có thể mất dữ liệu mới.

## A3 — Backend editor và lưu cấu hình

**Prompt giao việc:** Xây API theo A1 trên model A2. Backend điều phối lưu cấu hình suất, frontend không tự nối chuỗi lưu map/snapshot/suất/vé.

Phạm vi:

- Tải dữ liệu editor và khôi phục draft; lưu draft có validation quyền/schema/kích thước/revision.
- CRUD suất và loại vé theo ma trận trạng thái, giữ ID ổn định và xử lý retry.
- Lưu trạng thái cuối của map và toàn bộ liên kết suất: kiểm tra 1–1, quyền, revision và loại vé thuộc suất.
- GA lấy TicketType.Capacity; ghế cố định tự lấy toàn bộ ghế hoạt động, đồng bộ capacity và allocation.
- Tạo snapshot bất biến và commit cấu hình theo phương án transaction A1.
- Hoán đổi khu giữa vé không phụ thuộc thứ tự SQL; snapshot khác và suất khác giữ nguyên.
- Trả dữ liệu đã lưu và revision mới, mã lỗi xác định được suất/vé/khu cần sửa.
- Cập nhật OpenAPI/generated types theo quy trình repo.

**Đầu ra:** API và integration test cho commit/rollback, concurrent save, lost response/retry và quyền truy cập.

**Hoàn thành:** không lưu dở liên kết, không tạo trùng khi retry; draft chưa hoàn tất không thay cấu hình đang có hiệu lực.

## A4 — Map Editor hợp nhất

**Prompt giao việc:** Theo báo cáo và contract A1/A3, cải tổ Map Editor để thiết kế map, quản lý suất/loại vé và gắn toàn khu ngay trong cùng trang. Đọc skill UI, dùng --stack react.

Phạm vi:

- Hai chế độ Thiết kế map/Gắn vé dùng chung canvas.
- Bộ chọn suất luôn rõ ngày/giờ/trạng thái; panel/modal tạo/sửa suất.
- Danh sách vé theo đúng suất; tạo/sửa vé trong editor.
- Panel khu với loại khu, loại vé, số lượng, chênh lệch dự kiến/chính thức và cảnh báo.
- Gắn/đổi/bỏ liên kết toàn khu; không chọn thêm vé/khu trái 1–1.
- Bỏ capacity GA riêng và UI phân ghế riêng cho vé trong luồng mới.
- Chú giải, tên vé và trạng thái chưa gắn/không sử dụng; hỗ trợ bàn phím và phản hồi lỗi rõ ràng.
- Lưu draft/lưu cấu hình; đổi suất khi chưa lưu; conflict giữ bản chỉnh; mở lại draft.
- Preview đúng suất; bỏ hướng dẫn dùng ID kỹ thuật.

**Đầu ra:** UI tích hợp API và test tương tác theo các kịch bản nghiệp vụ. Không thêm live preview nếu chưa yêu cầu.

**Hoàn thành:** tạo khu → tạo suất → tạo vé → gắn → lưu → đổi suất → mở lại mà không rời editor; không dùng dữ liệu mock để báo hoàn tất tích hợp.

## A5 — Wizard tạo/edit sự kiện

**Prompt giao việc:** Nối form tạo sự kiện với editor mới. Cho phép tạo suất/vé và lưu nháp trước khi có map. Loại bỏ hành vi cũ xung đột.

Phạm vi:

- Lưu vé chưa cấu hình, không tự chuyển thành GA chung.
- Nút Lưu nháp và mở map, giữ đúng event/show và khôi phục điều hướng.
- Hiển thị tiến độ cấu hình và đường vào editor.
- Bỏ tự đồng bộ map cho mọi suất khi lưu form sự kiện.
- Không giữ hai cơ chế lưu map/liên kết song song. Nếu form còn sửa thông tin vé thì dùng chung nguồn dữ liệu/API/revision.
- Quay lại wizard không ghi đè dữ liệu đã sửa ở editor.

**Đầu ra:** tích hợp wizard và test lưu nháp/mở editor/quay lại.

**Hoàn thành:** không bắt tạo map trước lịch/vé; không âm thầm sửa snapshot hoặc các suất khác.

## A6 — Publish, inventory và booking

**Prompt giao việc:** Rà mọi caller GaCapacity, SeatMapSectionId, SeatAllocations, MapVersionId và đồng bộ downstream với mô hình mới. Không thay đổi hành vi legacy đang bán ngoài phương án đã chốt.

Phạm vi:

- Submit/review/publish kiểm tra cấu hình và snapshot sự kiện, không bắt khớp map live địa điểm.
- Inventory GA dùng capacity vé; ghế cố định dùng toàn bộ ghế hoạt động đã gắn.
- Public map/availability/giá/booking theo đúng suất và snapshot; khu chưa gắn không được bán.
- Quyền đọc snapshot và khóa chỉnh sửa sau xuất bản/giao dịch.
- Idempotency provisioning và giữ hành vi legacy.

**Đầu ra:** caller cập nhật, test publish → inventory → availability/booking và danh sách đường legacy còn giữ.

**Hoàn thành:** số lượng/giá/ghế giữa editor, inventory và booking khớp; hai suất bán độc lập, retry không sinh inventory trùng.

## A7 — Kiểm thử tích hợp và nghiệm thu

**Prompt giao việc:** Rà implementation theo báo cáo gốc và thiết kế A1. Kiểm chứng từ UI/API đến DB/downstream, ghi pass/fail/blocked rõ ràng. Không coi UI mock là bằng chứng transaction hoặc migration.

Kịch bản bắt buộc:

1. Tạo event/show/ticket trước map, lưu nháp và mở editor.
2. Dùng mẫu hoặc tạo map mới; sửa không ảnh hưởng địa điểm/sự kiện khác.
3. Gắn 1–1, chặn hai vé một khu và một vé nhiều khu.
4. GA đổi số lượng theo vé, không nhập capacity riêng.
5. Ghế cố định lấy toàn khu; bật/tắt ghế cập nhật capacity khi lưu.
6. Hai suất giữ map và liên kết độc lập; hoán đổi khu giữa vé trong một lần lưu.
7. Draft chưa hoàn tất được khôi phục ở phiên khác; conflict không ghi đè.
8. Mất mạng trước/sau commit, retry không trùng hoặc lưu dở.
9. Chặn truy cập trái quyền và chỉnh sau trạng thái bị khóa.
10. Migration với duplicate, allocation legacy và snapshot khác nhau giữa suất; chạy trên DB thử nghiệm.
11. Publish/inventory/booking và public map khớp cấu hình; map mẫu đổi không làm hỏng sự kiện cũ.
12. Thao tác editor trên màn hình nhỏ và map lớn; báo số đo, không tự tuyên bố đạt ngưỡng chưa được thống nhất.

**Đầu ra:** docs/reports/map-show-ticket-acceptance.md, ghi môi trường, test, lỗi tái hiện được, rủi ro, hướng dẫn rollout/rollback và giới hạn.

**Hoàn thành:** không còn lỗi chặn các kịch bản chính; phần chưa kiểm chứng được nêu rõ. Môi trường từng thiếu SDK .NET 10: kiểm tra lại, không đổi target framework để né lỗi môi trường.

## Mẫu bàn giao chung

Mỗi agent báo:

1. Hành vi và file đã đổi.
2. Contract/schema và caller bị ảnh hưởng.
3. Lệnh kiểm chứng, kết quả và phần bị chặn.
4. Rủi ro hoặc việc chưa hoàn tất.
5. Đầu vào cụ thể cho agent kế tiếp.

Chưa giao sao chép liên kết giữa các suất trong đợt lõi. Thực hiện sau khi các kịch bản chính đã đạt nghiệm thu.
