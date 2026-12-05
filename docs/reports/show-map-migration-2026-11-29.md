# Báo cáo áp dụng migration map show

Thời điểm xác nhận: 2026-11-29T10:47:45.012696+07:00 (UTC+07:00, Asia/Saigon).

Đây là bằng chứng lịch sử cho database local và release ngày 2026-11-29. Việc đưa báo cáo vào nhánh backend/VPS ngày 2026-12-05 không có nghĩa migration đã chạy trên PostgreSQL server riêng hoặc database production của release mới.

## Kết quả

Đã áp dụng đủ 5 migration vào database ứng dụng local Docker `ticketing_dev` trong container `ticketing-postgres`. API và ticket issuance worker cùng trỏ vào database này. API, worker và frontend đã được chạy bằng image build từ working tree chứa phần refactor.

- `20261128170925_AddShowMaps`
- `20261128171243_AddShowSeatAllocationSnapshots`
- `20261128171923_AllowRevokedSeatResale`
- `20261128183012_AlignShowMapModelSnapshot`
- `20261129000223_HardenShowMapIntegrity`

Thứ tự thực thi: Catalog (3 migration) → Booking → Ticketing. Không có migration pending của các module khác ngoài 5 migration này ở thời điểm preflight. Không chạy pha contract xóa bảng/cột legacy.

## Sao lưu và diễn tập

- Tạo và kiểm tra archive `pg_dump` định dạng custom trước khi diễn tập.
- Restore vào database rehearsal riêng, áp dụng migration và chạy audit thành công trước khi thay đổi database ứng dụng.
- Dừng API và worker cũ trước lần backup cuối và trước mọi DDL/backfill trên database ứng dụng.
- Backup cuối: `D:\ticketing-platform\.codex-scratch\db-migrations\show-map-20261129-104119\ticketing_dev-before-migration.dump`.
- SHA-256: `1ef77c3301105a1794564805bffe3cabec895a69a1fbdb7d19475c7dfc3e367d`.
- Archive backup đã được kiểm tra bằng `pg_restore --list`.
- Database rehearsal đã được xóa sau khi hoàn tất. Các bản dump và log được giữ trong thư mục ignored `D:\ticketing-platform\.codex-scratch\db-migrations\show-map-20261129-104119`.

## Bảo toàn dữ liệu

Đối chiếu count và digest nội dung của **20 bảng hiện có**, ngay sau migration và trước khi mở lại writer: tất cả khớp. Khi so sánh loại bỏ các cột mới dự kiến (`SectionId` của ticket seat allocation, `ShowId`/`ReleasedAt` của order seat allocation).

| Bảng | Trước migration | Sau migration |
| --- | ---: | ---: |
| `events` | 15 | 15 |
| `shows` | 30 | 30 |
| `map_versions` | 6 | 6 |
| `ticket_types` | 60 | 60 |
| `ticket_type_seat_allocations` | 592 | 592 |
| `inventory_units` | 692 | 692 |
| `orders` | 6 | 6 |
| `order_item_seat_allocations` | 0 | 0 |
| `tickets` | 0 | 0 |

Các bảng mới sau backfill:

| Bảng | Số dòng |
| --- | ---: |
| `show_maps` | 30 |
| `show_map_images` | 30 |
| `show_map_sections` | 66 |
| `show_map_seats` | 852 |

JSON snapshot của các map khởi tạo khớp snapshot version cũ được gán. `SourceVenueMapRevision` của 30 map để NULL vì không chứng minh được revision mẫu lịch sử; đây là metadata có chủ đích, không phải lỗi backfill.

## Kiểm tra sau migration

- Lịch sử migration ghi nhận đầy đủ 5 ID mới.
- Chạy `scripts/audit_show_map_split.sql` trong transaction read-only: không có missing map, sai assignment, duplicate active allocation, sai show/inventory hoặc sai snapshot ticket.
- Chênh lệch JSON/projection images, sections và seats: đều bằng 0.
- Đối chiếu các FK liên quan map/assignment: 10 FK đều validated, bao gồm FK ghép đúng show/section/seat và FK deferrable của ticket/section.
- Hai partial unique index của allocation active và ticket chưa revoked đều tồn tại với điều kiện lọc đúng.
- API `/health/live`, API `/health/ready`, worker `/health/ready` và trang frontend đều trả 200.
- Đọc map qua API public cho **22 show**: tất cả trả 200 và có payload sections hợp lệ. Tổng số smoke check HTTP: 26.
- API và worker đều healthy; ba container chạy đúng image mới, restart count bằng 0 tại thời điểm kiểm tra.

## Image đang chạy và image trước cutover

| Container | Image mới | Tag giữ image trước cutover |
| --- | --- | --- |
| `ticketing-api` | `sha256:9333d92935d817835d1fe8f58845050d56bdddbfcd098d2281b2858f7c298c74` | `ticketing-api:pre-show-map-20261129-104119` |
| `ticketing-ticket-issuance-worker` | `sha256:bfe8ae12c9162853f0a241c6491dcc95283ad3e444e5488f71defcbac728ae8d` | `ticketing-ticket-issuance-worker:pre-show-map-20261129-104119` |
| `ticketing-frontend` | `sha256:970edf529e119cd80e2a6967923b910a86b6964453b62898cbff3d060fe1bdcf` | `ticketing-frontend:pre-show-map-20261129-104119` |

Chi tiết được lưu ở `state.json`, `*-live.log`, `live-audit.csv`, `constraints-and-indexes.json`, `health-and-smoke-checks.json` và startup logs trong thư mục backup/log nêu trên. Không ghi connection string/password vào báo cáo.

Các bảng/cột `map_versions`/`MapVersionId` vẫn được giữ. Chỉ lập migration contract sau khi đối soát và theo dõi vận hành ổn định; báo cáo này không thực hiện thao tác xóa schema legacy.

## Lưu ý cho lần nâng cấp tiếp theo

Nhánh backend/VPS ngày 2026-12-05 có thêm migration dữ liệu `20261205140000_ProjectShowMapLegacySnapshots`. Migration này tạo snapshot tương thích thật cho map show có pointer thiếu hoặc lệch nội dung, dựa trên JSON map show đang có; giữ nguyên snapshot lịch sử và map show, không dựng lại từ mẫu venue. Pointer tương đương được giữ lại. Chạy MapDefinition trước Catalog, dừng writer và đối soát trên bản sao trước khi áp dụng vào database cần giữ dữ liệu. Báo cáo lịch sử này không xác nhận migration mới đã chạy trên server của release mới.

Database còn ở trước `20260925153000_GatePublishedMapBackfill` cần diễn tập và backfill snapshot lịch sử đã xác minh cho các show offline đã công bố trước khi nâng cấp. Startup hiện không tự dựng dữ liệu lịch sử từ map venue; không bỏ gate để tiếp tục khi thiếu snapshot. Migration cũng dừng nếu gặp dữ liệu không thể đối soát; xử lý xung đột trên bản sao đã sao lưu trước khi chạy lại.

Sau khi writer mới ghi allocation không có `MapVersionId`, migration Booking không cho hạ schema về ràng buộc cũ. Binary cũ cũng không được mặc định là tương thích chỉ vì schema vẫn giữ bảng/cột legacy. Dừng writer và backup đã diễn tập trước cutover; sau khi mở ghi, ưu tiên sửa tiếp bằng release tương thích, hoặc dùng kế hoạch phục hồi backup có đánh giá dữ liệu phát sinh sau cutover.
