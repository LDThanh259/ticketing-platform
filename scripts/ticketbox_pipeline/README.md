# Ticketbox Pipeline

Xem [hướng dẫn P7](P7.md) để lên lịch crawl, chuẩn bị batch, tạo Draft và đối soát tồn kho theo giờ Việt Nam.

Trong Admin, mở [Nhập từ Ticketbox](P6.md) để theo dõi từng đợt, xem lỗi tồn kho và tải báo cáo.

Xem [hướng dẫn P5](P5.md) để chạy CLI hợp nhất, tạo HTML, tiếp tục batch hoặc đối soát tồn kho. Các lệnh P0, P1 và P4 cũ vẫn dùng được.

P5 cũng hướng dẫn `audit` để kiểm tra toàn bộ Draft và `configure` để gắn map đã duyệt sau import, kèm đối soát và điều kiện quyền backend.

## P0 — kiểm tra ImportBundle offline

Chạy từ thư mục gốc với Python 3.10 trở lên. CLI chỉ đọc bundle, policy và file media trong workspace. Không cần key, API hay PostgreSQL.

```powershell
python -m venv .tmp/p0env
$python = ".tmp/p0env/Scripts/python.exe"
& $python -m pip install -r scripts/ticketbox_pipeline/requirements.txt
& $python -m unittest scripts.tests.test_ticketbox_pipeline
$workspace = "data/ticketbox/import-workspaces/events-2026-12-13-events2-audit-01"
& $python -m scripts.ticketbox_pipeline "$workspace/09-operational-v1/bundle.json" --workspace $workspace --policy scripts/ticketbox_pipeline/policy.json
```

Nếu bỏ --workspace, các đường dẫn media được tính từ thư mục chứa bundle. Chỉ định thư mục gốc đáng tin cậy. JSON trả về trên stdout. Mã thoát 1 khi dữ liệu lỗi, 0 khi đạt kiểm tra offline, kể cả khi còn mục cần duyệt. Không dùng mã thoát để cấp quyền publish.

## Hợp đồng v1

- [bundle.schema.json](bundle.schema.json) dùng JSON Schema 2020-12. Giữ cấu trúc bundle v1 của skill với events[].shows[].tickets[], showMaps riêng theo showClientId và assets theo SHA-256. Metadata mở rộng được giữ để tương thích. Không chuyển thẳng metadata hay sourceRecord vào API.
- [policy.schema.json](policy.schema.json) kiểm tra [policy.json](policy.json). Tổng tỷ lệ phải bằng 100. Đây là gợi ý cho khâu lựa chọn P1. Chỉ nhận Draft Offline, USD, giá VND nguyên dạng chuỗi, làm tròn USD hai chữ số theo ROUND_HALF_UP. Kiểm tra hết hạn theo asOf để có thể chạy lại cùng snapshot. Khi import cần kiểm tra lại thời gian thực.
- graph.py kiểm tra định danh, liên kết, file, lịch, giới hạn và allocation. validation.py kiểm tra thêm policy và lập expectedInventory. Lỗi cấu trúc hoặc quan hệ làm vô hiệu kế hoạch cả batch. Schema riêng lẻ chưa đủ để xác nhận bundle.
- GeneralAdmission không gắn section. Mapped với section type 0 dùng bucket riêng có gaCapacity khớp vé. Mapped với type 1 dùng tập seatDefinitionIds đúng bằng ghế active trong section. Mỗi show Offline ngoài draftOnly phải có map. Unconfigured chỉ dành cho draftOnly.
- events[].mapStatus nhận Approved, SourceVerified, Estimated hoặc Proposal. tickets[].capacitySource nhận ba giá trị đầu. Production đưa dữ liệu thiếu bằng chứng hoặc ước tính vào needsReview. Các nhãn là khai báo cần được backend xác nhận. Proposal hoặc sourceId nằm trong proposalOnly bắt buộc draftOnly ở cả hai môi trường. Giữ bản thiết kế đề xuất tách khỏi cấu hình bán.
- expectedInventory chứa nhu cầu theo clientId cho cả các mục đang chờ xác nhận, loại trừ draftOnly. Sau import phải ánh xạ ID thực và đối chiếu riêng từng bucket, capacity, seat ID. inventoryVerified luôn false ở P0.
- blockers giữ cảnh báo từ bundle gốc. pendingChecks cần API để xác nhận trùng nguồn với các đợt trước, quyền sở hữu, Media Ready và inventory. Backend vẫn chịu trách nhiệm kiểm tra snapshot đầy đủ và duyệt.
