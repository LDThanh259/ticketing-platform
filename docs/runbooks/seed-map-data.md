# Runbook — Seed dữ liệu MapDefinition

> **Ghi chú:** MapDefinition đã có Map Editor/API để tạo và xuất bản sơ đồ. Runbook
> SQL này vẫn dùng cho seed venue mới hoặc recovery có kiểm soát khi cần tạo dữ liệu
> ngoài UI. Script mẫu: [`scripts/seed-map-data.sample.sql`](../../scripts/seed-map-data.sample.sql)

## Khi nào cần chạy

Muốn tạo **TicketType loại Reserved Seating** (có `SeatMapSectionId`) mà DB chưa có
section tương ứng. Từ khi `ISeatMapReader` chuyển sang đọc DB (fix F2), section thiếu =
Catalog **sẽ từ chối tạo TicketType** với lỗi *"Seat map section … does not exist or has
no published capacity"* — đây là hành vi đúng, không phải bug.

⚠️ **Release note bắt buộc truyền đạt cho team vận hành:** "Tạo TicketType seated sẽ
fail cho tới khi map data của venue được nạp theo runbook này."

## Chuẩn bị

1. Quyết định sơ đồ: mỗi section `Seated` cần danh sách rows + số ghế/row; section `Ga`
   chỉ cần `ga_capacity`.
2. Lấy `CatalogVenueId` đúng:
   ```sql
   SELECT id, name FROM venues WHERE name ILIKE '%<tên venue>%';
   ```
3. Sinh GUID mới cho section/rows/seats (không reuse giữa các môi trường):
   PowerShell: `[guid]::NewGuid()` · Linux: `uuidgen`.

## Các bước

1. Mở `scripts/seed-map-data.sample.sql`, thay GUID + tên theo venue thật.
2. Giữ nguyên thứ tự **section → rows → seats** (FK logic + display_order).
3. Ràng buộc schema sẽ chặn sai dữ liệu (đừng cố "vòng"):
   - Section `Seated`: `ga_capacity` phải NULL; `Ga`: phải khác NULL (`chk_section_type_capacity`)
   - `(section_id, row_label)` và `(row_id, seat_number)` unique
   - Ghế phải `is_active = true` thì mới được đếm là capacity / provision inventory
4. Chạy trong **1 transaction** (script mẫu đã bọc BEGIN/COMMIT).
5. Verify bằng các query cuối script — đối chiếu số rows/seats với kế hoạch.

## Kiểm tra end-to-end sau seed

```sql
-- Catalog đọc capacity qua DbSeatMapReader (nguồn sự thật duy nhất từ giờ):
-- Seated -> số ghế active; Ga -> ga_capacity
SELECT s.name, s.type, s.ga_capacity,
       (SELECT COUNT(*) FROM map_rows r
        JOIN map_seat_definitions sd ON sd.row_id = r.id AND sd.is_active = true
        WHERE r.section_id = s.id) AS seated_capacity
FROM map_sections s ORDER BY s.name;
```

Sau đó tạo Event/TicketType bình thường trong Catalog; publish event sẽ kích hoạt
provision inventory (`EventPublishedConsumer`).

## Khôi phục (rollback)

Mỗi section xóa theo thứ tự ngược (seats → rows → section):

```sql
DELETE FROM map_seat_definitions WHERE row_id IN (SELECT id FROM map_rows WHERE section_id = '<section>');
DELETE FROM map_rows WHERE section_id = '<section>';
DELETE FROM map_sections WHERE id = '<section>';
```

## Map lifecycle sau publish (successor draft)

Mỗi `MapVersion` là snapshot bất biến và mỗi show đã publish phải giữ nguyên ID
snapshot đó. Khi organizer cần thay đổi sơ đồ venue:

1. Tạo **successor draft** trên một venue/map successor mới (copy/rebase layout từ
   live map cũ nếu cần); venue đã có event public bị khóa bất biến để bảo vệ snapshot.
2. Kiểm tra lại section/row/seat và capacity, sau đó tạo map version mới.
3. Chỉ gán snapshot mới cho show **Draft/PendingReview** còn active của successor
   draft. Show đã `Published`, `Completed` hoặc `Cancelled` bị từ chối; các show này
   tiếp tục dùng snapshot cũ.
4. Inventory chỉ được provision từ outbox publish của show đã được gán snapshot;
   consumer commit atomic rồi mới đánh dấu message đã xử lý.

Migration `GatePublishedMapBackfill` là rollout gate có chủ đích: nếu còn show offline
đang active/public mà `MapVersionId IS NULL`, migration sẽ dừng với thông báo rõ
ràng. Vận hành phải backfill snapshot bằng script/ứng dụng được review trước rồi chạy
lại migration; không tự sinh ID snapshot giả.

## Kiểm tra trước release

```sql
-- Phải trả 0 dòng trước khi mở gate.
SELECT e."Id", e."Title", s."Id" AS "ShowId"
FROM "events" e
JOIN "shows" s ON s."EventId" = e."Id"
WHERE e."Mode" = 'Offline'
  AND e."Status" IN ('Published', 'Completed')
  AND s."Status" NOT IN ('Cancelled', 'Completed')
  AND s."MapVersionId" IS NULL;
```

Nếu cần rollback code đã deploy, rollback migration chỉ được thực hiện sau khi
đã xác nhận không còn consumer cũ đang ghi; map snapshot vẫn ở trạng thái immutable.
