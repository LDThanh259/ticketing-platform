-- ============================================================================
-- SAMPLE: Nạp dữ liệu MapDefinition cho 1 venue (runbook đi kèm:
-- docs/runbooks/seed-map-data.md)
--
-- Bảng liên quan (schema thật trong Ticketing.MapDefinition):
--   map_sections          - section của venue (Seated hoặc Ga, CHECK xor GaCapacity)
--   map_rows              - hàng ghế trong section seated
--   map_seat_definitions  - từng ghế (IsActive = true để được provision)
--
-- THỨ TỰ INSERT BẮT BUỘC: section -> rows -> seats.
-- LƯU Ý CatalogVenueId: lấy từ bảng venues của Catalog (không có FK vật lý,
-- phải copy đúng Guid đã tồn tại).
-- Sau khi chạy: verify bằng query ở cuối file.
-- ============================================================================

BEGIN;

-- 0. Tra venue id từ Catalog (thay tên venue cho đúng)
-- SELECT id, name FROM venues WHERE name ILIKE '%Nhà văn hóa%';

-- 1. Section seated "Khán đài A"
INSERT INTO map_sections (id, catalog_venue_id, name, type, polygon_points_json, color, ga_capacity)
VALUES (
    '11111111-1111-1111-1111-111111111111',           -- section_id (tự sinh GUID mới cho venue thật)
    '22222222-2222-2222-2222-222222222222',           -- <-- CatalogVenueId (bước 0)
    'Khan dai A',
    'Seated',
    NULL,                                             -- polygon chỉ dùng để vẽ UI, có thể NULL
    '#3B82F6',
    NULL                                              -- Seated: ga_capacity PHẢI NULL (CHECK constraint)
);

-- 2. Rows của section (display_order quyết định thứ tự provision)
INSERT INTO map_rows (id, section_id, row_label, display_order) VALUES
    ('33333333-3333-3333-3333-000000000001', '11111111-1111-1111-1111-111111111111', 'A', 1),
    ('33333333-3333-3333-3333-000000000002', '11111111-1111-1111-1111-111111111111', 'B', 2);

-- 3. Seats (mỗi row 5 ghế mẫu; IsActive=true bắt buộc để ISeatMapReader đếm được)
INSERT INTO map_seat_definitions (id, row_id, seat_number, position_x, position_y, is_active)
SELECT gen_random_uuid(), r.id, i::text, 100 + i * 40.0, r.display_order * 60.0, true
FROM map_rows r
CROSS JOIN generate_series(1, 5) AS i
WHERE r.section_id = '11111111-1111-1111-1111-111111111111';

-- ---------------------------------------------------------------------------
-- Mẫu section GA (nếu venue có khu tự do): ga_capacity BẮT BUỘC khác NULL
-- ---------------------------------------------------------------------------
-- INSERT INTO map_sections (id, catalog_venue_id, name, type, ga_capacity)
-- VALUES ('44444444-...', '22222222-...', 'San khau truoc', 'Ga', 500);
--
-- LƯU Ý F13: TicketType GA KHÔNG cần gán SeatMapSectionId — consumer sẽ tạo bucket
-- trực tiếp từ Capacity của TicketType. Chỉ gán section Ga khi muốn capacity quản
-- lý tập trung theo section.

COMMIT;

-- ============================================================================
-- VERIFY sau khi insert (chạy từng query, so sánh số liệu với kế hoạch venue):
-- ============================================================================
-- SELECT type, COUNT(*) FROM map_sections GROUP BY type;
-- SELECT s.name, COUNT(r.id) AS rows, COUNT(sd.id) AS seats_active
-- FROM map_sections s
-- LEFT JOIN map_rows r ON r.section_id = s.id
-- LEFT JOIN map_seat_definitions sd ON sd.row_id = r.id AND sd.is_active = true
-- WHERE s.id = '11111111-1111-1111-1111-111111111111'
-- GROUP BY s.name;
--
-- Kỳ vọng ví dụ trên: Khan dai A = 2 rows, 10 seats active.
-- Capacity Catalog sẽ đọc được (DbSeatMapReader): Seated -> 10; Ga -> ga_capacity.
