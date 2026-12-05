# Backend và VPS: kiểm chứng với frontend trên main

Ngày: 2026-12-05. Nhánh: `feat/backend-vps-deploy`.

## Phạm vi

Nhánh bắt đầu từ `feat/checkout-wallet-v2` tại `37146e6102a2a0cdd8f7633d6af8f3916729d558`, tích hợp `origin/main` tại `b78b97836b1da318306f58273852baefee09437f`. Kết quả giữ toàn bộ backend và test của nhánh nguồn, cấu hình VPS/DB ngoài và tài liệu backend liên quan. Các chỉnh sửa bổ sung phục vụ tương thích API cũ và migration an toàn.

Frontend (gồm Dockerfile, dependency lock và generated client), thư mục thiết kế, workflow CI, Compose cơ sở và `docs/api/openapi.yaml` giữ nguyên nội dung trên main. Contract backend mở rộng được lưu riêng tại `docs/api/openapi-show-maps.yaml`. Tài liệu này không thay thế contract sinh client hiện tại.

## Tương thích

- `show_maps` tiếp tục là nguồn map cho Catalog, inventory và checkout. Không đọc mẫu venue làm fallback.
- Editor, preview và response lưu cấu hình trả `MapVersionId` thật, tương ứng snapshot bất biến của map show. Snapshot có nội dung tương đương được tái sử dụng; thay map tạo snapshot mới và giữ bản cũ.
- Endpoint legacy gán map trả 200 và chép snapshot vào map show qua cùng kiểm tra quyền, trạng thái, media, inventory/order và thứ tự khóa. Endpoint này giữ semantics ConfigRevision cũ; API map/configuration mới tiếp tục kiểm tra revision.
- Nhân bản event tạo map show độc lập và snapshot tương thích có SourceEventId của event mới.
- Migration `20261205140000_ProjectShowMapLegacySnapshots` sửa pointer thiếu/cũ từ chính JSON map show, kể cả DB đã chạy bản refactor trước đó. Không thay snapshot lịch sử, map show hoặc revision cấu hình. Chạy với writer đã dừng.

Snapshot tương thích được ghi qua context MapDefinition riêng. Catalog rollback có thể để lại snapshot chưa được tham chiếu; pointer và map show chỉ được công bố khi Catalog commit. Không dọn các snapshot đó khi chưa đối soát tham chiếu.

## Kết quả thực thi

PostgreSQL 16 chạy trong container tạm, chỉ bind `127.0.0.1:55439`. Không kết nối hoặc migrate DB server thật.

| Kiểm tra | Kết quả |
| --- | --- |
| Build Release toàn bộ solution | Thành công, 0 lỗi; 8 cảnh báo có sẵn |
| Catalog, gồm race/FK, migration, API legacy và snapshot thật | 290 qua, 0 bỏ qua |
| Booking/inventory bị ảnh hưởng | 31 qua, 0 bỏ qua |
| API: payment settlement, ticket issuance/QR, Identity stores, audit SQL, OpenIddict, outbox operations, PayPal approval | 166 qua, 0 bỏ qua |
| Media | 140 qua, 0 bỏ qua |
| Bootstrap `--migrate` trên DB trắng, sau đó chạy lại | Cả hai thành công |
| Frontend build từ dependency lock của main | Thành công |
| `npm run check:api` | Thành công, generated client không thay đổi |
| Compose cơ sở, VPS và VPS với PostgreSQL ngoài | Config hợp lệ, dependency hợp lệ, thiếu DB host bị từ chối |
| Ngân sách RAM thường trực: DB local / DB ngoài | 3200 MiB / 2176 MiB |
| 80 file báo cáo UI chưa tracked từ trước | SHA256 giữ nguyên, không đưa vào commit |

Log và TRX nằm tại `.codex-scratch/backend-vps-only-20261205/`; tên thư mục là tên bước kiểm tra ban đầu, kết quả `catalog-full-backend`, `inventory-booking-full-backend`, `api-full-backend` và `backend-full-build` xác minh phạm vi backend đầy đủ cuối cùng.

## Giới hạn và triển khai

Kiểm thử trên DB tạm xác minh migration và các luồng bị ảnh hưởng; chưa phải kiểm thử tải hoặc nghiệm thu end-to-end trên VPS thật. Cần CI đầy đủ trước khi merge và backup/đối soát dữ liệu server trước khi chạy migration production.

Preflight sẽ dừng khi thiếu snapshot lịch sử, dữ liệu user store xung đột hoặc allocation không hợp lệ. Giữ schema mở rộng không bảo đảm binary cũ đọc được allocation mới có MapVersionId null; ưu tiên roll forward hoặc khôi phục backup đã diễn tập. Thông báo downgrade đã được sửa để không khuyên rollback binary vô điều kiện.

Merge không tự kích hoạt cấu hình VPS: workflow hiện tại dùng Compose cơ sở và chỉ publish ba image runtime. Xem `production/vps/README.md` và `external-postgres.md` để áp dụng override và chuẩn bị image QR init.
