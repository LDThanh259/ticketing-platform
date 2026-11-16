-- ==============================================================================
-- Preflight Verification Script: Sơ đồ, Suất diễn và Hạng vé (A2 Migration Preflight)
-- ==============================================================================
-- Mục đích: Kiểm tra tính sẵn sàng của dữ liệu trước khi áp dụng migration
--          20261107120000_AddMapShowTicketDraftAndConstraints.
-- Hướng dẫn: Chạy script này trên PostgreSQL database bản sao hoặc production
--           trước khi cấp quyền áp dụng migration.
-- Không tự ý can thiệp/sửa đổi dữ liệu trong script này (READ-ONLY).
-- ==============================================================================

\echo '=== BƯỚC 1: KIỂM TRA TRÙNG LẶP LIÊN KẾT ĐANG HOẠT ĐỘNG (BLOCKING) ==='
\echo 'Nếu có bất kỳ dòng nào trả về bên dưới, migration SẼ BỊ CHẶN và throw exception.'

SELECT 
    t."ShowId",
    t."SeatMapSectionId",
    COUNT(*) AS "DuplicateCount",
    string_agg(t."Id"::text, ', ') AS "TicketTypeIds",
    string_agg(t."Name", ' | ') AS "TicketNames",
    string_agg(t."Status", ', ') AS "Statuses",
    e."Id" AS "EventId",
    e."Title" AS "EventTitle",
    e."Status" AS "EventStatus"
FROM "ticket_types" t
JOIN "shows" s ON t."ShowId" = s."Id"
JOIN "events" e ON s."EventId" = e."Id"
WHERE t."SeatMapSectionId" IS NOT NULL
  AND t."Status" <> 'Closed'
GROUP BY t."ShowId", t."SeatMapSectionId", e."Id", e."Title", e."Status"
HAVING COUNT(*) > 1;

\echo '--- HƯỚNG DẪN XỬ LÝ TRÙNG LẶP TRÊN SỰ KIỆN DRAFT ---'
\echo 'Nếu phát hiện trùng lặp trên Draft, xử lý trong transaction trước khi chạy migration:'
\echo 'BEGIN; DELETE FROM "ticket_type_seat_allocations" WHERE "TicketTypeId" IN (...); UPDATE "ticket_types" SET "SeatMapSectionId" = NULL WHERE "Id" IN (...); COMMIT;'
\echo 'Sau khi migration hoàn tất, đồng bộ: UPDATE "ticket_types" SET "SalesMode" = ''Unconfigured'' WHERE "Id" IN (...);'


\echo '=== BƯỚC 1.1: KIỂM TRA PHÂN BỔ GHẾ MỒ CÔI (TICKETS KHÔNG CÓ KHU NHƯNG CÒN ALLOCATIONS) ==='
\echo 'Vé không gắn khu (SeatMapSectionId IS NULL) nhưng còn phân bổ ghế vi phạm tính toàn vẹn.'

SELECT 
    t."Id" AS "TicketTypeId",
    t."Name" AS "TicketName",
    t."ShowId",
    t."Status" AS "TicketStatus",
    COUNT(a."SeatDefinitionId") AS "OrphanedAllocationsCount"
FROM "ticket_types" t
JOIN "ticket_type_seat_allocations" a ON t."Id" = a."TicketTypeId"
WHERE t."SeatMapSectionId" IS NULL
GROUP BY t."Id", t."Name", t."ShowId", t."Status";


\echo '=== BƯỚC 2: KIỂM TRA LIÊN KẾT ĐÃ ĐÓNG (THÔNG TIN / NON-BLOCKING) ==='
\echo 'Các vé Closed trùng khu vực sẽ KHÔNG chặn unique index nhờ partial filter.'

SELECT 
    t."ShowId",
    t."SeatMapSectionId",
    COUNT(*) AS "ClosedDuplicateCount",
    string_agg(t."Id"::text, ', ') AS "ClosedTicketIds"
FROM "ticket_types" t
WHERE t."SeatMapSectionId" IS NOT NULL
  AND t."Status" = 'Closed'
GROUP BY t."ShowId", t."SeatMapSectionId"
HAVING COUNT(*) > 1;


\echo '=== BƯỚC 3: DỰ BÁO PHÂN BỔ CHẾ ĐỘ BÁN (SALESMODE BACKFILL PREVIEW) ==='

SELECT 
    CASE 
        WHEN "SeatMapSectionId" IS NOT NULL THEN 'Mapped'
        ELSE 'GeneralAdmission'
    END AS "TargetSalesMode",
    "Status" AS "TicketStatus",
    COUNT(*) AS "TotalTickets"
FROM "ticket_types"
GROUP BY 
    CASE 
        WHEN "SeatMapSectionId" IS NOT NULL THEN 'Mapped'
        ELSE 'GeneralAdmission'
    END,
    "Status"
ORDER BY "TargetSalesMode", "TicketStatus";


\echo '=== BƯỚC 4: ĐỐI CHIẾU SỨC CHỨA VÉ VÀ PHÂN BỔ GHẾ CỐ ĐỊNH ==='
\echo 'Kiểm tra xem có vé Seated nào lệch số lượng giữa Capacity và allocations không.'

SELECT 
    t."Id" AS "TicketTypeId",
    t."Name" AS "TicketName",
    t."ShowId",
    t."Capacity" AS "OfficialCapacity",
    COUNT(a."SeatDefinitionId") AS "AllocatedSeatsCount",
    (t."Capacity" - COUNT(a."SeatDefinitionId")) AS "Difference",
    e."Status" AS "EventStatus"
FROM "ticket_types" t
JOIN "shows" s ON t."ShowId" = s."Id"
JOIN "events" e ON s."EventId" = e."Id"
LEFT JOIN "ticket_type_seat_allocations" a 
    ON t."Id" = a."TicketTypeId" AND t."ShowId" = a."ShowId"
WHERE t."SeatMapSectionId" IS NOT NULL
  AND t."Status" <> 'Closed'
GROUP BY t."Id", t."Name", t."ShowId", t."Capacity", e."Status"
HAVING COUNT(a."SeatDefinitionId") > 0 AND t."Capacity" <> COUNT(a."SeatDefinitionId")
LIMIT 20;


\echo '=== BƯỚC 5: TỔNG QUAN DỮ LIỆU HIỆN TẠI ==='

SELECT 
    (SELECT COUNT(*) FROM "events") AS "TotalEvents",
    (SELECT COUNT(*) FROM "shows") AS "TotalShows",
    (SELECT COUNT(*) FROM "ticket_types") AS "TotalTicketTypes",
    (SELECT COUNT(*) FROM "ticket_type_seat_allocations") AS "TotalSeatAllocations",
    (SELECT COUNT(*) FROM "map_versions") AS "TotalMapVersions";
