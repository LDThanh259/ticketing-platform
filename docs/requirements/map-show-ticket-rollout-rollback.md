# Hướng dẫn Rollout và Rollback: Migration Sơ đồ, Suất diễn và Hạng vé (A2)

- **Mục tiêu:** Cung cấp quy trình vận hành tiêu chuẩn (SOP) cho việc chạy preflight, áp dụng migration và xử lý sự cố / rollback cho đợt 1.
- **Kế hoạch triển khai chuẩn hóa 5 bước:** [`map-show-ticket-migration-deployment-plan.md`](file:///F:/Learn/ticketing-platform/docs/requirements/map-show-ticket-migration-deployment-plan.md)
- **Tài liệu tham chiếu:** [`map-show-ticket-technical-design.md`](file:///F:/Learn/ticketing-platform/docs/requirements/map-show-ticket-technical-design.md)
- **Migration liên quan:**
  - `Ticketing.Catalog`: `20261107120000_AddMapShowTicketDraftAndConstraints`
  - `Ticketing.MapDefinition`: `20261107120000_AddMapVersionSourceEventId`
- **Script kiểm tra tiền trạm:** [`scripts/preflight/map_show_ticket_preflight.sql`](file:///F:/Learn/ticketing-platform/scripts/preflight/map_show_ticket_preflight.sql)

> [!CAUTION]
> **Hiện chưa được coi là đã kiểm chứng hoặc áp dụng migration vào DB.**
> Tuyệt đối không chạy migration trên DB đích cho đến khi xác định rõ môi trường và có kết quả thử nghiệm ở Bước 3 và Bước 4.

---

## 1. Quy trình Rollout (Deployment / Migration)

> [!IMPORTANT]
> **Quy tắc an toàn cốt lõi:**
> 1. KHÔNG áp dụng migration trực tiếp trên database đang phục vụ người dùng thật khi chưa chạy script preflight và sao lưu DB.
> 2. Migration Catalog được thiết kế để tự động `RAISE EXCEPTION` và hủy bỏ (fail-closed) nếu phát hiện dữ liệu vi phạm ràng buộc duy nhất trên các liên kết đang hoạt động (`Status <> 'Closed'`).

### Bước 1: Sao lưu Database (Backup)
Tạo bản sao lưu snapshot đầy đủ của cơ sở dữ liệu PostgreSQL trước khi thực hiện bất kỳ thao tác DDL nào:
```bash
pg_dump -h <host> -p <port> -U <user> -d <dbname> -F c -b -v -f "ticketing_backup_before_map_show_ticket_$(date +%Y%m%d_%H%M%S).dump"
```

### Bước 2: Chạy kiểm tra tiền trạm (Preflight Verification)
Thực thi script preflight trên database để quét dữ liệu legacy:
```bash
psql -h <host> -p <port> -U <user> -d <dbname> -f scripts/preflight/map_show_ticket_preflight.sql
```

**Đánh giá kết quả Bước 1 trong Script (Blocking Check):**
- **Trường hợp A (DuplicateCount = 0):** Dữ liệu hoàn toàn sạch. Đủ điều kiện chuyển sang Bước 3.
- **Trường hợp B (DuplicateCount > 0 trên sự kiện Draft):**
  - Người vận hành phối hợp ban tổ chức xử lý gỡ liên kết vé nháp trùng lặp trong **một transaction duy nhất** để đảm bảo tính toàn vẹn dữ liệu: dọn dẹp các hàng phân bổ ghế trong `ticket_type_seat_allocations` đồng thời gỡ liên kết khu vực.
  - **Lưu ý quan trọng về tính đồng bộ dữ liệu:**
    1. Nếu chỉ cập nhật `SeatMapSectionId = NULL` mà không xóa bản ghi tương ứng trong `ticket_type_seat_allocations`, vé ghế cố định sẽ rơi vào trạng thái bất hợp lệ (có ghế phân bổ mồ côi nhưng không thuộc khu vực nào).
    2. Trong migration ở Bước 3, câu lệnh backfill legacy mặc định gán `SalesMode = 'GeneralAdmission'` cho tất cả vé có `SeatMapSectionId IS NULL`. Do đó, nếu chỉ gỡ khu vực trước migration, vé trùng lặp sẽ bị backfill thành vé GA hợp lệ (không bị chặn khi gửi duyệt), trái với mong muốn đưa vé về trạng thái chờ cấu hình (`Unconfigured`).
    3. Quy trình chuẩn hóa đồng bộ gồm 2 giai đoạn (hoặc thực hiện sau khi cột `SalesMode` được tạo):

    **Giai đoạn 1 (Xử lý tiền trạm trước migration): Dọn sạch allocations và gỡ section trong transaction**
    ```sql
    BEGIN;
    -- 1. Xóa toàn bộ phân bổ ghế mồ côi của các vé trùng lặp
    DELETE FROM "ticket_type_seat_allocations"
    WHERE "TicketTypeId" IN ('<ticket_id_vi_pham_1>', '<ticket_id_vi_pham_2>');

    -- 2. Gỡ liên kết khu vực để vượt qua blocking preflight check
    UPDATE "ticket_types"
    SET "SeatMapSectionId" = NULL
    WHERE "Id" IN ('<ticket_id_vi_pham_1>', '<ticket_id_vi_pham_2>');
    COMMIT;
    ```

    **Giai đoạn 2 (Ngay sau khi áp dụng migration Catalog ở Bước 3): Đồng bộ SalesMode về Unconfigured trong transaction**
    ```sql
    BEGIN;
    -- Đưa các vé nháp này về đúng trạng thái Unconfigured để bắt buộc organizer cấu hình lại trước khi gửi duyệt
    UPDATE "ticket_types"
    SET "SalesMode" = 'Unconfigured'
    WHERE "Id" IN ('<ticket_id_vi_pham_1>', '<ticket_id_vi_pham_2>');
    COMMIT;
    ```

    **Trường hợp chạy trực tiếp trên database đã có schema mới (hoặc sau migration):**
    ```sql
    BEGIN;
    -- Đồng bộ phân bổ ghế, liên kết khu vực và chế độ bán trong một transaction duy nhất
    DELETE FROM "ticket_type_seat_allocations"
    WHERE "TicketTypeId" IN ('<ticket_id_vi_pham_1>', '<ticket_id_vi_pham_2>');

    UPDATE "ticket_types"
    SET "SeatMapSectionId" = NULL,
        "SalesMode" = 'Unconfigured'
    WHERE "Id" IN ('<ticket_id_vi_pham_1>', '<ticket_id_vi_pham_2>');
    COMMIT;
    ```
- **Trường hợp C (DuplicateCount > 0 trên sự kiện Published/Completed):**
  - **DỪNG ROLLOUT NGAY LẬP TỨC.** Tuyệt đối không tự ý gộp hoặc xóa vé của sự kiện đã xuất bản. Cần điều tra nguyên nhân nghiệp vụ và lập phương án xử lý riêng trước khi retry migration.

### Bước 3: Áp dụng Migration (Apply Migrations)
Sau khi Preflight xác nhận không còn trùng lặp vi phạm, thực thi migration:
```bash
# 1. Migration MapDefinition (Thêm SourceEventId và Index)
dotnet ef database update --project production/backend/src/Modules/Ticketing.MapDefinition --context MapDefinitionDbContext

# 2. Migration Catalog (Thêm event_drafts, ConfigRevision, SalesMode, Unique Index)
dotnet ef database update --project production/backend/src/Modules/Ticketing.Catalog --context CatalogDbContext
```

### Bước 4: Kiểm tra sau triển khai (Post-deployment Smoke Test)
1. Kiểm tra bảng mới và cột mới đã tồn tại:
   ```sql
   SELECT column_name, data_type FROM information_schema.columns WHERE table_name = 'shows' AND column_name = 'ConfigRevision';
   SELECT column_name, data_type FROM information_schema.columns WHERE table_name = 'ticket_types' AND column_name = 'SalesMode';
   SELECT table_name FROM information_schema.tables WHERE table_name = 'event_drafts';
   ```
2. Kiểm tra Partial Unique Index đã hoạt động:
   ```sql
   SELECT indexname, indexdef FROM pg_indexes WHERE tablename = 'ticket_types' AND indexname = 'IX_ticket_types_ShowId_SeatMapSectionId';
   ```
3. Kiểm tra backfill `SalesMode`: Không còn dòng nào có `SalesMode = 'Unconfigured'` đối với các vé cũ đã có trước migration:
   ```sql
   SELECT "SalesMode", COUNT(*) FROM "ticket_types" GROUP BY "SalesMode";
   ```

---

## 2. Quy trình Rollback và Rủi ro mất mát dữ liệu

Khi phát sinh sự cố nghiêm trọng sau triển khai (ví dụ: lỗi ứng dụng hoặc xung đột không thể khắc phục), thực hiện rollback theo các bước dưới đây.

### 2.1. Lệnh Rollback Migration
Để hạ migration về phiên bản trước đó:
```bash
# Hạ Catalog về migration trước (AddEventVenueSnapshot)
dotnet ef database update 20261107025719_AddEventVenueSnapshot --project production/backend/src/Modules/Ticketing.Catalog --context CatalogDbContext

# Hạ MapDefinition về migration trước (ProtectMapVersionImmutability)
dotnet ef database update 20260925150000_ProtectMapVersionImmutability --project production/backend/src/Modules/Ticketing.MapDefinition --context MapDefinitionDbContext
```

### 2.2. Đánh giá rủi ro mất mát dữ liệu khi Rollback (Data Loss Warning)

> [!CAUTION]
> **Các dữ liệu MỚI phát sinh trong thời gian chạy phiên bản mới SẼ BỊ MẤT VĨNH VIỄN khi chạy lệnh Rollback:**
>
> 1. **Bản nháp server (`event_drafts`):**
>    - Thao tác `Down()` thực hiện `DROP TABLE "event_drafts"`.
>    - Mọi bản vẽ canvas dở dang của ban tổ chức được lưu lên server kể từ lúc deploy sẽ bị xóa hoàn toàn.
>
> 2. **Chế độ bán vé (`SalesMode`) và Số lượng dự kiến (`PlannedCapacity`):**
>    - Thao tác `Down()` thực hiện `DROP COLUMN "SalesMode"` và `DROP COLUMN "PlannedCapacity"`.
>    - Các vé mới tạo ở chế độ `Unconfigured` sẽ mất phân loại này và bị ứng dụng cũ coi ngầm định là General Admission.
>    - Con số `PlannedCapacity` nhập ban đầu tại wizard bị mất (chỉ còn lại `Capacity`).
>
> 3. **Revision cấu hình suất (`ConfigRevision`):**
>    - Thao tác `Down()` thực hiện `DROP COLUMN "ConfigRevision"`.
>    - Lịch sử đếm revision của suất diễn bị xóa, quay về trạng thái không kiểm soát concurrency cấu hình.
>
> 4. **Nguồn gốc snapshot (`SourceEventId`):**
>    - Thao tác `Down()` trên MapDefinition thực hiện `DROP COLUMN "SourceEventId"`.
>    - Mất liên kết đánh dấu snapshot nào được sinh riêng cho sự kiện nào (nhưng bản thân `SnapshotJson` vẫn còn nguyên).

### 2.3. Khuyến nghị giảm thiểu rủi ro khi Rollback
Nếu hệ thống đã chạy và ban tổ chức đã lưu nhiều bản nháp mới, trước khi chạy `Down()`:
1. Export dữ liệu bảng `event_drafts` ra file JSON/CSV dự phòng:
   ```bash
   psql -h <host> -U <user> -d <dbname> -c "COPY event_drafts TO STDOUT WITH (FORMAT CSV, HEADER)" > event_drafts_backup.csv
   ```
2. Nếu chỉ muốn tạm thời bỏ qua unique constraint mà không làm mất cột/bảng mới: Cân nhắc chỉ chạy lệnh drop unique index thủ công thay vì rollback toàn bộ migration:
   ```sql
   DROP INDEX IF EXISTS "IX_ticket_types_ShowId_SeatMapSectionId";
   CREATE INDEX "IX_ticket_types_ShowId_SeatMapSectionId" ON "ticket_types" ("ShowId", "SeatMapSectionId") WHERE "SeatMapSectionId" IS NOT NULL;
   ```
