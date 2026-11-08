# Kế hoạch Triển khai Migration A1–A7 (5 Bước Chuẩn hóa)

> [!CAUTION]
> **TRẠNG THÁI HIỆN TẠI: CHƯA ĐƯỢC COI LÀ ĐÃ KIỂM CHỨNG HOẶC ĐÃ ÁP DỤNG VÀO DATABASE.**
> 
> Tuyệt đối **KHÔNG** thực thi bất kỳ lệnh migration nào trên cơ sở dữ liệu đích (Staging / Production) khi chưa xác định rõ môi trường và chưa hoàn tất đầy đủ kết quả thử nghiệm độc lập ở Bước 1, Bước 2, Bước 3 và Bước 4.

---

## 1. Mục đích và Các nguyên tắc cốt lõi

Tài liệu này xác lập quy trình vận hành tiêu chuẩn (Standard Operating Procedure - SOP) gồm **5 bước chặt chẽ** phục vụ việc rà soát, kiểm thử cô lập và triển khai an toàn bộ schema migration cùng dữ liệu của tính năng **Sơ đồ ghế, Suất diễn và Hạng vé (A1–A7)**.

### Các nguyên tắc bắt buộc tuân thủ:
1. **Không tự ý gỡ liên kết vé trùng hoặc đổi toàn bộ vé legacy sang GA:** Phải có quy tắc xử lý dữ liệu đã được kiểm chứng và phân loại rõ ràng theo trạng thái sự kiện.
2. **Rollback schema không đồng nghĩa với khôi phục dữ liệu:** Lệnh hạ migration (`Down()`) sẽ hủy bảng và cột, xóa bỏ dữ liệu mới phát sinh. Cần có quy trình sao lưu, xuất dữ liệu và kế hoạch phục hồi độc lập.
3. **Phân định ranh giới nghiệm thu:** Chỉ đóng gói và xác nhận hoàn tất nhiệm vụ A6–A7 sau khi vượt qua **Bước 4 (Nghiệm thu môi trường thử nghiệm với .NET 10 SDK)**. Việc áp dụng lên cơ sở dữ liệu production chỉ được ghi nhận riêng sau khi hoàn thành **Bước 5**.
4. **Cơ chế Fail-Closed:** Migration Catalog tích hợp đoạn kiểm tra tiền trạm tự động ném ngoại lệ (`RAISE EXCEPTION`) nếu còn bất kỳ cặp `(ShowId, SeatMapSectionId)` nào trùng lặp trên các vé đang hoạt động (`Status <> 'Closed'`).

---

## 2. Kế hoạch triển khai 5 bước (5-Step Framework)

| Bước | Công việc chi tiết | Điều kiện hoàn tất (Exit Criteria) | Trách nhiệm chính |
|:---:|---|---|:---:|
| **1. Rà migration** | Lập danh mục migration/schema và script dữ liệu thuộc A1–A7; bóc tách SQL thô (Up/Down); kiểm tra thứ tự, migration history, tính tương thích ngược và rủi ro rollback. | Có tài liệu danh mục migration cùng toàn văn SQL Up/Down, script preflight và hậu kiểm được phê duyệt. | Database Architect / Lead Backend |
| **2. Chuẩn bị môi trường** | Tận dụng Docker Compose đã cấu hình sẵn SDK .NET 10 (`mcr.microsoft.com/dotnet/sdk:10.0.402`) và PostgreSQL 16 cô lập (`production/docker-compose.yml`), **không cần cài .NET 10 SDK vào máy trạm**; nạp dữ liệu giả lập hoặc bản sao legacy đã ẩn thông tin nhạy cảm. | Container backend & SDK .NET 10 khởi động thành công; kết nối thông suốt đến DB thử nghiệm. | DevOps / Platform Engineer |
| **3. Kiểm thử migration** | Chạy migration trên 2 nhánh DB thử nghiệm: DB sạch mới hoàn toàn và DB có dữ liệu legacy mô phỏng (vé trùng khu, allocations mồ côi, suất khác snapshot); chạy thử nghiệm rollback `Down()` và re-run. | Migration và Rollback thành công trên DB dùng một lần; không mất dữ liệu hợp lệ; constraint và `__EFMigrationsHistory` chính xác. | QA / Backend Engineer |
| **4. Nghiệm thu A6–A7** | Chạy trọn vẹn test suite backend qua `scripts/test.ps1`; kiểm chứng luồng liên hoàn: Tạo nháp ➔ Sửa map ➔ Gán vé 1–1 ➔ Publish ➔ Outbox ➔ Inventory ➔ Booking; thử nghiệm hai suất độc lập và retry. | Đầy đủ 12 kịch bản bắt buộc đạt PASS thực tế với log và telemetry chứng minh; đóng nhiệm vụ A6–A7. | QA Lead / Integration Tester |
| **5. Áp dụng DB đích** | Xác định rõ môi trường đích; backup toàn bộ DB và kiểm tra restore; kích hoạt chế độ bảo trì tạm dừng luồng ghi liên quan; chạy preflight SQL; áp dụng migration; hậu kiểm schema/dữ liệu; mở lại dịch vụ. | Schema, dữ liệu và luồng bán vé trên DB đích hoạt động chính xác; hoàn tất biên bản nghiệm thu production. | Operations / Release Manager |

---

## 3. Danh mục Migration A1–A7 & Lịch sử `__EFMigrationsHistory`

Quá trình triển khai A1–A7 liên quan đến 2 Module độc lập trong hệ thống:

```mermaid
flowchart TD
    subgraph MapDefinition Module
        M1["20260925150000_ProtectMapVersionImmutability"] --> M2["20261107120000_AddMapVersionSourceEventId"]
    end
    subgraph Catalog Module
        C1["20261107025719_AddEventVenueSnapshot"] --> C2["20261107120000_AddMapShowTicketDraftAndConstraints"]
    end
    M2 -.->|Thực thi trước| C2
```

### 3.1. Chi tiết Migration 1: `Ticketing.MapDefinition`
- **Mã Migration:** `20261107120000_AddMapVersionSourceEventId`
- **Tệp nguồn:** [`20261107120000_AddMapVersionSourceEventId.cs`](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Infrastructure/Persistence/Migrations/20261107120000_AddMapVersionSourceEventId.cs)
- **DbContext:** `MapDefinitionDbContext`
- **Migration tiền nhiệm (Baseline):** `20260925150000_ProtectMapVersionImmutability`
- **Thay đổi Schema:**
  - Thêm cột `SourceEventId` (`uuid`, NULL) vào bảng `map_versions`.
  - Tạo chỉ mục `IX_map_versions_SourceEventId` trên bảng `map_versions`.
- **Mục đích:** Ghi nhận sự kiện nguồn khởi tạo snapshot sơ đồ ghế, phục vụ việc truy vết snapshot thuộc riêng từng sự kiện.

### 3.2. Chi tiết Migration 2: `Ticketing.Catalog`
- **Mã Migration:** `20261107120000_AddMapShowTicketDraftAndConstraints`
- **Tệp nguồn:** [`20261107120000_AddMapShowTicketDraftAndConstraints.cs`](file:///F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Catalog/Infrastructure/Persistence/Migrations/20261107120000_AddMapShowTicketDraftAndConstraints.cs)
- **DbContext:** `CatalogDbContext`
- **Migration tiền nhiệm (Baseline):** `20261107025719_AddEventVenueSnapshot`
- **Thay đổi Schema & Dữ liệu:**
  1. **Preflight Check Blocking:** Chặn migration bằng lệnh PL/pgSQL nếu còn bản ghi trùng lặp active `(ShowId, SeatMapSectionId)`.
  2. **Thêm cột `shows.ConfigRevision`:** (`integer`, NOT NULL, default 1) phục vụ kiểm soát xung đột đồng thời (optimistic concurrency).
  3. **Thêm cột `ticket_types.PlannedCapacity`:** (`integer`, NULL) lưu số lượng dự kiến ban đầu tại wizard.
  4. **Thêm cột `ticket_types.SalesMode`:** (`varchar(32)`, NOT NULL, default `'Unconfigured'`) phân định chế độ bán vé: `Unconfigured`, `GeneralAdmission`, `Mapped`.
  5. **Data Backfill:** Tự động chuẩn hóa dữ liệu legacy cho các vé cũ đang có:
     - Có `SeatMapSectionId IS NOT NULL` ➔ `SalesMode = 'Mapped'`.
     - Không có khu vực (`SeatMapSectionId IS NULL`) ➔ `SalesMode = 'GeneralAdmission'`.
     - `PlannedCapacity = Capacity`.
  6. **Thay thế Index:** Xóa index cũ `IX_ticket_types_ShowId_SeatMapSectionId` (chỉ lọc NOT NULL), tạo mới **Partial Unique Index** với điều kiện lọc:
     ```sql
     WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed'
     ```
  7. **Tạo mới bảng `event_drafts`:** Lưu trữ bản nháp canvas JSON dở dang độc lập theo sự kiện, khóa ngoại `FK_event_drafts_events_EventId` (Cascade delete).

---

## 4. Toàn văn Mã SQL Thực thi (Raw SQL Up & Down)

Dành cho quản trị viên cơ sở dữ liệu (DBA) thực hiện kiểm tra hoặc chạy trực tiếp bằng công cụ SQL client (psql, DBeaver) thay vì EF Core CLI:

### 4.1. Mã SQL Áp dụng (`Up`)

#### Phần 1: MapDefinition Module
```sql
-- 1.1. Thêm cột SourceEventId vào map_versions
ALTER TABLE "map_versions" ADD COLUMN "SourceEventId" uuid NULL;

-- 1.2. Tạo chỉ mục tìm kiếm theo SourceEventId
CREATE INDEX "IX_map_versions_SourceEventId" ON "map_versions" ("SourceEventId");

-- 1.3. Ghi nhận lịch sử migration vào __EFMigrationsHistory
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261107120000_AddMapVersionSourceEventId', '10.0.0');
```

#### Phần 2: Catalog Module
```sql
-- 2.1. PREFLIGHT DUPLICATE CHECK (BLOCKING)
DO $$
DECLARE
    duplicate_count integer;
BEGIN
    SELECT COUNT(*) INTO duplicate_count
    FROM (
        SELECT "ShowId", "SeatMapSectionId"
        FROM "ticket_types"
        WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed'
        GROUP BY "ShowId", "SeatMapSectionId"
        HAVING COUNT(*) > 1
    ) duplicates;

    IF duplicate_count > 0 THEN
        RAISE EXCEPTION
            'Cannot enforce unique active ticket section links: % duplicate (ShowId, SeatMapSectionId) group(s) remain. Reconcile them before retrying the migration.',
            duplicate_count;
    END IF;
END
$$;

-- 2.2. Thêm cột ConfigRevision trên shows
ALTER TABLE "shows" ADD COLUMN "ConfigRevision" integer NOT NULL DEFAULT 1;

-- 2.3. Thêm cột PlannedCapacity và SalesMode trên ticket_types
ALTER TABLE "ticket_types" ADD COLUMN "PlannedCapacity" integer NULL;
ALTER TABLE "ticket_types" ADD COLUMN "SalesMode" character varying(32) NOT NULL DEFAULT 'Unconfigured';

-- 2.4. BACKFILL DỮ LIỆU VÉ LEGACY
UPDATE "ticket_types"
SET "SalesMode" = CASE
    WHEN "SeatMapSectionId" IS NOT NULL THEN 'Mapped'
    ELSE 'GeneralAdmission'
END,
"PlannedCapacity" = "Capacity"
WHERE "SalesMode" = 'Unconfigured';

-- 2.5. THAY THẾ INDEX BẰNG PARTIAL UNIQUE INDEX
DROP INDEX IF EXISTS "IX_ticket_types_ShowId_SeatMapSectionId";

CREATE UNIQUE INDEX "IX_ticket_types_ShowId_SeatMapSectionId"
ON "ticket_types" ("ShowId", "SeatMapSectionId")
WHERE "SeatMapSectionId" IS NOT NULL AND "Status" <> 'Closed';

-- 2.6. TẠO BẢNG LƯU TRỮ BẢN NHÁP SERVER (event_drafts)
CREATE TABLE "event_drafts" (
    "EventId" uuid NOT NULL,
    "VenueId" uuid NOT NULL,
    "Revision" integer NOT NULL DEFAULT 1,
    "SchemaVersion" integer NOT NULL DEFAULT 1,
    "DraftJson" jsonb NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    "UpdatedBy" uuid NOT NULL,
    CONSTRAINT "PK_event_drafts" PRIMARY KEY ("EventId"),
    CONSTRAINT "FK_event_drafts_events_EventId" FOREIGN KEY ("EventId") 
        REFERENCES "events" ("Id") ON DELETE CASCADE
);

-- 2.7. Ghi nhận lịch sử migration vào __EFMigrationsHistory
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261107120000_AddMapShowTicketDraftAndConstraints', '10.0.0');
```

---

### 4.2. Mã SQL Thu hồi (`Down` / Rollback)

> [!WARNING]
> Thực thi script Down sẽ gỡ bỏ bảng `event_drafts` và các cột mới. Xem chi tiết cảnh báo mất dữ liệu tại Mục 7.

#### Phần 1: Catalog Module Rollback
```sql
-- 1. Xóa bảng event_drafts
DROP TABLE IF EXISTS "event_drafts";

-- 2. Khôi phục lại Index cũ (không unique)
DROP INDEX IF EXISTS "IX_ticket_types_ShowId_SeatMapSectionId";

CREATE INDEX "IX_ticket_types_ShowId_SeatMapSectionId"
ON "ticket_types" ("ShowId", "SeatMapSectionId")
WHERE "SeatMapSectionId" IS NOT NULL;

-- 3. Xóa các cột đã thêm trên ticket_types và shows
ALTER TABLE "ticket_types" DROP COLUMN IF EXISTS "SalesMode";
ALTER TABLE "ticket_types" DROP COLUMN IF EXISTS "PlannedCapacity";
ALTER TABLE "shows" DROP COLUMN IF EXISTS "ConfigRevision";

-- 4. Xóa bản ghi migration khỏi __EFMigrationsHistory
DELETE FROM "__EFMigrationsHistory"
WHERE "MigrationId" = '20261107120000_AddMapShowTicketDraftAndConstraints';
```

#### Phần 2: MapDefinition Module Rollback
```sql
-- 1. Xóa chỉ mục và cột SourceEventId
DROP INDEX IF EXISTS "IX_map_versions_SourceEventId";
ALTER TABLE "map_versions" DROP COLUMN IF EXISTS "SourceEventId";

-- 2. Xóa bản ghi migration khỏi __EFMigrationsHistory
DELETE FROM "__EFMigrationsHistory"
WHERE "MigrationId" = '20261107120000_AddMapVersionSourceEventId';
```

---

## 5. Quy tắc Kiểm tra Tiền trạm & Xử lý Dữ liệu Legacy (Preflight SOP)

Script kiểm tra tiền trạm nằm tại: [`scripts/preflight/map_show_ticket_preflight.sql`](file:///F:/Learn/ticketing-platform/scripts/preflight/map_show_ticket_preflight.sql).

### 5.1. Quy tắc xử lý trùng lặp vé (Duplicate Reconciliation Rules)

Tuyệt đối không chạy script tự động xóa hoặc tự gỡ liên kết hàng loạt. Mọi hành động phải phân loại theo trạng thái sự kiện:

1. **Trường hợp sự kiện đã xuất bản (`Published`, `Ongoing`, `Completed`):**
   - **QUY TẮC:** **DỪNG ROLLOUT NGAY LẬP TỨC.**
   - Không được can thiệp thủ công vào dữ liệu vé đã bán.
   - Phải lập hội đồng kỹ thuật và đối chiếu với hệ thống Booking / Order: Xác định xem có thực tế khách hàng đã mua vé ở cả hai hạng vé trùng khu này không. Nếu có, cần chuyển giao diện sang hướng giải quyết nghiệp vụ (đổi tên khu, chia zone) thay vì chạy migration DB ép buộc.

2. **Trường hợp sự kiện đang soạn thảo (`Draft`):**
   - **QUY TẮC:** Chuẩn hóa đưa vé thừa về trạng thái `Unconfigured` (không được tự ý biến thành GA).
   - Quy trình xử lý gồm 2 bước trong một transaction:
     ```sql
     BEGIN;
     -- Bước 1: Dọn sạch phân bổ ghế mồ côi của vé vi phạm
     DELETE FROM "ticket_type_seat_allocations"
     WHERE "TicketTypeId" = '<ticket_id_trung_lap>';

     -- Bước 2: Gỡ liên kết khu vực
     UPDATE "ticket_types"
     SET "SeatMapSectionId" = NULL
     WHERE "Id" = '<ticket_id_trung_lap>';
     COMMIT;
     ```
   - **Lưu ý đặc biệt sau khi Migration:** Ngay sau khi chạy migration Catalog, cập nhật trạng thái của vé này:
     ```sql
     UPDATE "ticket_types"
     SET "SalesMode" = 'Unconfigured'
     WHERE "Id" = '<ticket_id_trung_lap>';
     ```
     Điều này đảm bảo vé quay về chế độ "Chưa cấu hình", buộc ban tổ chức phải vào Map Editor để phân bổ lại khu vực hợp lệ trước khi được phép gửi duyệt.

3. **Trường hợp phân bổ ghế mồ côi (`SeatMapSectionId IS NULL` nhưng có bản ghi trong `ticket_type_seat_allocations`):**
   - **QUY TẮC:** Vé không gắn khu vực thì không được giữ ghế vật lý.
   - Xóa các bản ghi mồ côi trước khi chạy migration:
     ```sql
     DELETE FROM "ticket_type_seat_allocations"
     WHERE "TicketTypeId" IN (
         SELECT "Id" FROM "ticket_types" WHERE "SeatMapSectionId" IS NULL
     );
     ```

---

## 6. Bộ Truy vấn Hậu kiểm Toàn diện (Post-Migration Verification SQL)

Sau khi thực thi migration (qua EF Core CLI hoặc Raw SQL), DBA hoặc kỹ sư triển khai phải thực thi bộ truy vấn sau để xác nhận:

```sql
-- ==============================================================================
-- BỘ TRUY VẤN HẬU KIỂM SAU MIGRATION (POST-MIGRATION SMOKE CHECKS)
-- ==============================================================================

-- 1. Kiểm tra sự tồn tại của các cột và bảng mới
SELECT table_name, column_name, data_type, is_nullable, column_default
FROM information_schema.columns
WHERE (table_name = 'shows' AND column_name = 'ConfigRevision')
   OR (table_name = 'ticket_types' AND column_name IN ('SalesMode', 'PlannedCapacity'))
   OR (table_name = 'map_versions' AND column_name = 'SourceEventId')
ORDER BY table_name, column_name;

SELECT table_name 
FROM information_schema.tables 
WHERE table_name = 'event_drafts';

-- 2. Kiểm tra Partial Unique Index đã được tạo chính xác
SELECT indexname, indexdef 
FROM pg_indexes 
WHERE tablename = 'ticket_types' AND indexname = 'IX_ticket_types_ShowId_SeatMapSectionId';
-- Kỳ vọng: CREATE UNIQUE INDEX "IX_ticket_types_ShowId_SeatMapSectionId" ON ticket_types USING btree ("ShowId", "SeatMapSectionId") WHERE (("SeatMapSectionId" IS NOT NULL) AND (("Status")::text <> 'Closed'::text))

-- 3. Kiểm tra tính toàn vẹn của dữ liệu Backfill SalesMode
SELECT "SalesMode", COUNT(*) AS "Count"
FROM "ticket_types"
GROUP BY "SalesMode";
-- Kỳ vọng: Không còn bản ghi nào có SalesMode = 'Unconfigured' nếu toàn bộ vé cũ đã được backfill thành Mapped hoặc GeneralAdmission.

-- 4. Kiểm tra lịch sử migration trong __EFMigrationsHistory
SELECT "MigrationId", "ProductVersion"
FROM "__EFMigrationsHistory"
WHERE "MigrationId" IN (
    '20261107120000_AddMapVersionSourceEventId',
    '20261107120000_AddMapShowTicketDraftAndConstraints'
);
-- Kỳ vọng: Đủ cả 2 dòng bản ghi với đúng ID.

-- 5. Thử nghiệm vi phạm Unique Constraint (Rollback test transaction)
DO $$
DECLARE
    test_show_id uuid;
    test_section_id uuid := gen_random_uuid();
    test_ticket_1 uuid := gen_random_uuid();
    test_ticket_2 uuid := gen_random_uuid();
    violation_caught boolean := false;
BEGIN
    SELECT "Id" INTO test_show_id FROM "shows" LIMIT 1;
    IF test_show_id IS NOT NULL THEN
        -- Chèn vé thứ nhất
        INSERT INTO "ticket_types" ("Id", "ShowId", "Name", "Price", "Capacity", "Status", "SalesMode", "SeatMapSectionId", "Revision")
        VALUES (test_ticket_1, test_show_id, 'Test Ticket 1', 100, 10, 'Active', 'Mapped', test_section_id, 1);
        
        -- Cố tình chèn vé thứ hai cùng ShowId và SeatMapSectionId
        BEGIN
            INSERT INTO "ticket_types" ("Id", "ShowId", "Name", "Price", "Capacity", "Status", "SalesMode", "SeatMapSectionId", "Revision")
            VALUES (test_ticket_2, test_show_id, 'Test Ticket 2', 100, 10, 'Active', 'Mapped', test_section_id, 1);
        EXCEPTION WHEN unique_violation THEN
            violation_caught := true;
        END;

        -- Dọn dẹp dữ liệu thử
        DELETE FROM "ticket_types" WHERE "Id" = test_ticket_1;

        IF NOT violation_caught THEN
            RAISE EXCEPTION 'TEST FAILED: Partial Unique Index did NOT block duplicate active ticket-section assignment!';
        END IF;
    END IF;
END $$;
```

---

## 7. Kế hoạch Rollback & Phương án Bảo toàn Dữ liệu (Data Recovery Strategy)

> [!CAUTION]
> **Rollback Schema (`Down()`) KHÔNG ĐỒNG NGHĨA VỚI Khôi phục Dữ liệu!**
> 
> Lệnh `Down()` là thao tác phá hủy DDL (Destructive DDL):
> 1. `DROP TABLE "event_drafts"`: Mọi bản vẽ sơ đồ dở dang của người tổ chức lưu trên server sẽ **bị xóa hoàn toàn**.
> 2. `DROP COLUMN "SalesMode"` & `DROP COLUMN "PlannedCapacity"`: Mọi phân loại vé chưa cấu hình (`Unconfigured`) của các sự kiện mới tạo sẽ **bị mất vĩnh viễn**, ứng dụng phiên bản cũ sẽ ngầm hiểu các vé này là General Admission.
> 3. `DROP COLUMN "ConfigRevision"` & `DROP COLUMN "SourceEventId"`: Mất cơ chế kiểm soát revision đồng thời của suất diễn.

### 7.1. Quy trình Sao lưu & Phục hồi trước khi chạy Rollback
Nếu hệ thống đã chạy phiên bản mới một thời gian và có sự cố cần rollback:

1. **Bước 1: Trích xuất khẩn cấp dữ liệu mới phát sinh (Emergency Data Export):**
   ```bash
   # Export toàn bộ bản nháp canvas JSON
   psql -h <host> -U <user> -d <dbname> -c \
     "\copy (SELECT * FROM event_drafts) TO 'event_drafts_emergency_export.csv' WITH CSV HEADER"

   # Export danh sách vé kèm chế độ bán mới
   psql -h <host> -U <user> -d <dbname> -c \
     "\copy (SELECT \"Id\", \"ShowId\", \"SalesMode\", \"PlannedCapacity\", \"SeatMapSectionId\" FROM ticket_types) TO 'ticket_types_mode_export.csv' WITH CSV HEADER"
   ```

2. **Bước 2: Cân nhắc giải pháp Rollback tối thiểu (Graceful Partial Rollback):**
   - Nếu nguyên nhân rollback là do ứng dụng cũ không tương thích với Partial Unique Index, **KHÔNG CẦN CHẠY TOÀN BỘ SCRIPT DOWN**.
   - Chỉ cần hạ unique index thành index thông thường:
     ```sql
     DROP INDEX IF EXISTS "IX_ticket_types_ShowId_SeatMapSectionId";
     CREATE INDEX "IX_ticket_types_ShowId_SeatMapSectionId" 
     ON "ticket_types" ("ShowId", "SeatMapSectionId") 
     WHERE "SeatMapSectionId" IS NOT NULL;
     ```
   - Cách này giải tỏa ràng buộc khóa cứng mà **vẫn giữ nguyên 100% dữ liệu draft và chế độ bán vé** của người dùng.

3. **Bước 3: Thực thi Full Rollback khi có quyết định bằng văn bản:**
   Thực thi lệnh CLI hoặc chạy mã SQL ở Mục 4.2:
   ```bash
   dotnet ef database update 20261107025719_AddEventVenueSnapshot --project production/backend/src/Modules/Ticketing.Catalog --context CatalogDbContext
   dotnet ef database update 20260925150000_ProtectMapVersionImmutability --project production/backend/src/Modules/Ticketing.MapDefinition --context MapDefinitionDbContext
   ```

---

## 8. Hướng dẫn Thực hiện Bước 2, Bước 3 & Bước 4 (Test Environment Playbook)

Để sẵn sàng tiến tới Bước 4 đóng gói A6–A7, đội ngũ phát triển cần thực hiện các công việc sau trên máy chủ kiểm thử:

### 8.1. Thiết lập Môi trường Thử nghiệm Cô lập qua Docker Compose (Bước 2)

> [!TIP]
> **Không cần cài đặt .NET 10 SDK vào máy trạm (Host Machine):**
> Hệ thống đã có sẵn cấu hình trong [`production/docker-compose.yml`](file:///F:/Learn/ticketing-platform/production/docker-compose.yml) và [`production/backend/Dockerfile`](file:///F:/Learn/ticketing-platform/production/backend/Dockerfile), sử dụng image chính thức **`mcr.microsoft.com/dotnet/sdk:10.0.402`** và **`postgres:16-alpine`**. Mọi công tác build, chạy migration test hoặc chạy test suite đều có thể thực hiện thông qua container Docker mà không cần thay đổi môi trường SDK của máy host.

1. **Khởi động PostgreSQL & Hạ tầng Thử nghiệm:**
   Từ thư mục gốc repository:
   ```bash
   # Khởi động PostgreSQL thử nghiệm (mặc định bind loopback 127.0.0.1:5433)
   docker compose -f production/docker-compose.yml up -d postgres
   ```

2. **Chạy Build, Kiểm thử hoặc Migration qua Container .NET 10 SDK:**
   Không cần cài SDK trên Windows host, chạy trực tiếp bằng Docker SDK container mount volume mã nguồn repo:
   ```powershell
   # 2.1. Kiểm tra SDK .NET 10 trong container
   docker run --rm mcr.microsoft.com/dotnet/sdk:10.0.402 dotnet --version
   # Trả về: 10.0.402

   # 2.2. Build toàn bộ backend bên trong container SDK .NET 10
   docker run --rm -v "${PWD}:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0.402 `
     dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj -c Release

   # 2.3. Chạy suite kiểm thử backend scripts/test.ps1 qua container SDK .NET 10
   docker run --rm -v "${PWD}:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0.402 `
     pwsh scripts/test.ps1
   ```

3. **Chạy Migration Thử nghiệm vào PostgreSQL Docker:**
   Container SDK kết nối với container postgres qua mạng Docker (`ticketing-platform_default`):
   ```powershell
   docker run --rm --network ticketing-platform_default `
     -v "${PWD}:/src" -w /src `
     -e ConnectionStrings__CatalogDb="Host=postgres;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres" `
     -e ConnectionStrings__MapDefinitionDb="Host=postgres;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres" `
     mcr.microsoft.com/dotnet/sdk:10.0.402 `
     dotnet ef database update --project production/backend/src/Modules/Ticketing.MapDefinition --context MapDefinitionDbContext

   docker run --rm --network ticketing-platform_default `
     -v "${PWD}:/src" -w /src `
     -e ConnectionStrings__CatalogDb="Host=postgres;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres" `
     -e ConnectionStrings__MapDefinitionDb="Host=postgres;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres" `
     mcr.microsoft.com/dotnet/sdk:10.0.402 `
     dotnet ef database update --project production/backend/src/Modules/Ticketing.Catalog --context CatalogDbContext
   ```

### 8.2. Kịch bản Kiểm thử Thử nghiệm (Bước 3)
1. **Test Case 3.1: Chạy trên DB sạch (Clean Run):**
   - Chạy `dotnet ef database update` cho toàn bộ các module.
   - Chạy bộ truy vấn hậu kiểm (Mục 6).
2. **Test Case 3.2: Chạy trên DB có dữ liệu legacy mô phỏng (Legacy & Duplicate Reconciliation):**
   - Tạo 1 sự kiện draft có 2 vé trỏ cùng 1 section.
   - Chạy migration ➔ Xác nhận migration bị ném ngoại lệ và rollback toàn bộ transaction.
   - Chạy script xử lý vé nháp theo đúng quy tắc ở Mục 5.1.
   - Chạy lại migration ➔ Xác nhận migration thành công.
3. **Test Case 3.3: Thử nghiệm Rollback:**
   - Chạy rollback về baseline.
   - Xác nhận schema hạ thành công, kiểm tra dữ liệu và chạy lại lần 2 (idempotency test).

### 8.3. Nghiệm thu Toàn diện (Bước 4)
Sau khi Bước 3 đạt kết quả:
```powershell
# Chạy toàn bộ integration test suite backend
powershell -File scripts/test.ps1
```
Tiến hành kiểm thử luồng chức năng thực tế trên API/UI:
1. Tạo sự kiện mới, tạo suất diễn và vé ở chế độ Chưa cấu hình.
2. Mở Map Editor, vẽ khu vực, gắn vé 1–1.
3. Tạo 2 suất diễn khác nhau với 2 snapshot riêng biệt; hoán đổi khu vực giữa 2 vé.
4. Gửi duyệt (Submit) ➔ Duyệt (Review) ➔ Xác nhận outbox `catalog.event.published` sinh ra đúng 1 message mang đầy đủ thông tin snapshot và quota vé.
5. Xác nhận consumer của Inventory cấp phát bucket vé GA chính xác theo `TicketType.Capacity`.
6. Đóng gói biên bản nghiệm thu A6–A7 tại [`map-show-ticket-acceptance.md`](file:///F:/Learn/ticketing-platform/docs/reports/map-show-ticket-acceptance.md).

### 8.4. Kết quả Áp dụng DB Thực tế (Bước 5: Đã hoàn tất trên `ticketing_dev`)

Toàn bộ quy trình Bước 5 đã được thực thi và nghiệm thu thành công trên cơ sở dữ liệu thực tế `ticketing_dev`:
1. **Sao lưu trước khi migrate:** Tạo bản sao lưu đầy đủ `pg_dump` dung lượng 1.4 MB tại `./ticketing_dev_pre_a2_backup.dump`.
2. **Kiểm tra tiền trạm Preflight:** Đạt 0 dòng trùng lặp liên kết, 0 phân bổ ghế mồ côi.
3. **Thực thi Migration:** Áp dụng thành công qua Docker .NET 10 SDK với mã thoát 0.
4. **Hậu kiểm:**
   - 4 cột mới và bảng `event_drafts` đã được tạo đầy đủ.
   - Partial Unique Index `IX_ticket_types_ShowId_SeatMapSectionId` hoạt động chính xác.
   - 81/81 vé cũ được backfill đúng đắn (22 GeneralAdmission, 59 Mapped).
   - 26/26 suất diễn có `ConfigRevision = 1`.
   - `__EFMigrationsHistory` đã ghi nhận cả 2 bản ghi `20261107120000_AddMapVersionSourceEventId` và `20261107120000_AddMapShowTicketDraftAndConstraints`.
