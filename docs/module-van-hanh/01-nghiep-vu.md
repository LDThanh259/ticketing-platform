# Operations — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Developer, QA và vận hành

**Mục tiêu:** Build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Phụ thuộc:** Docker Compose, PostgreSQL 16, RabbitMQ 3.13, .NET 10, Node 24, nginx, GitHub Actions.

**Rủi ro chi phối:** CI và solution gốc còn đường dẫn project cũ; migration script không khớp composition root hiện tại.

**Kết luận production-ready:** Chưa. Nhóm này còn 1 chức năng P0 và 0 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [VAN_HANH-001](#VAN_HANH-001) | Build API và frontend production | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [VAN_HANH-002](#VAN_HANH-002) | Migration và boot database sạch | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [VAN_HANH-003](#VAN_HANH-003) | Chạy stack local và promotion staging | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [VAN_HANH-004](#VAN_HANH-004) | Kiểm thử và nghiệm thu production | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [VAN_HANH-005](#VAN_HANH-005) | Seed dữ liệu và kiểm tra seed | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [VAN_HANH-006](#VAN_HANH-006) | Rollback và giám sát sau phát hành | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="VAN_HANH-001"></a>
## VAN_HANH-001 — Build API và frontend production

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần build api và frontend production để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khôi phục dependencies theo project đúng.
2. Build API net10.0 và TypeScript frontend.
3. Đóng gói immutable artifact.
4. Chạy smoke tương thích API/SPA.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- production/Ticketing.sln trỏ backend/Ticketing.Api.csproj không tồn tại; production/backend/Ticketing.sln là solution thực; chưa chạy build trong audit read-only.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [Ticketing.Api.csproj](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Ticketing.Api.csproj:1) — `Điểm tích hợp: Build` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="VAN_HANH-002"></a>
## VAN_HANH-002 — Migration và boot database sạch

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần migration và boot database sạch để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác định Postgres thật và quyền migration.
2. Apply từng context một lần bởi migration job.
3. Identity, Notification, Media, Catalog, MapDefinition, Inventory và Booking phải đủ schema.
4. Kiểm tra schema version trước nhận traffic.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Production có initial migration Booking, nhưng bootstrap tại composition root bỏ `BookingDbContext`; clean deploy qua bootstrap hiện tại vẫn thiếu schema Booking. Test harness `EnsureCreated` không thay thế deployment migration.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [Program.cs](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Program.cs:269) — `private static async Task BootstrapPersistenceAsync(WebApplication app)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="VAN_HANH-003"></a>
## VAN_HANH-003 — Chạy stack local và promotion staging

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần chạy stack local và promotion staging để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Dựng Postgres và RabbitMQ với persistent volume.
2. Start API đúng entrypoint và apply migration local.
3. Start nginx SPA proxy.
4. Xác minh health và auth riêng với Keycloak.
5. Chỉ promote artifact sau go-live checklist.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Compose là Development với creds mẫu và broker UI; không phải cấu hình production được harden.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [docker-compose.yml](F:/Learn/ticketing-platform/production/docker-compose.yml:1) — `Điểm tích hợp: backend service` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="VAN_HANH-004"></a>
## VAN_HANH-004 — Kiểm thử và nghiệm thu production

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần kiểm thử và nghiệm thu production để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Chọn suite API/InventoryBooking/Catalog/Map/Media/Notification.
2. Dùng DB test biệt lập.
3. Chạy happy/error/concurrency theo tính năng.
4. Lưu test report và failure triage.
5. Không suy toàn suite xanh từ unit mock.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có nhiều suite nhưng hai fail lịch sử chưa được kiểm chứng lại; audit này không chạy test vì phát sinh build artifacts/DB side effects.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [Ticketing.Api.Tests.csproj](F:/Learn/ticketing-platform/production/tests/Ticketing.Api.Tests.csproj:1) — `Điểm tích hợp: Test suites` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="VAN_HANH-005"></a>
## VAN_HANH-005 — Seed dữ liệu và kiểm tra seed

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần seed dữ liệu và kiểm tra seed để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Chọn database development riêng.
2. Chạy check để xem inventory dự kiến.
3. Seed theo ID cố định chỉ trong môi trường cho phép.
4. Kiểm tra asset tồn tại và event/show/ticket/map khớp.
5. Không coi seed Published là bằng chứng workflow publish.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- DbSeeder có thao tác delete/reinsert theo ID demo và ghi media local; không có bằng chứng provisioning inventory theo event outbox khi seed trực tiếp.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [Program.cs](F:/Learn/ticketing-platform/production/backend/tools/DbSeeder/Program.cs:1) — `Điểm tích hợp: top-level statements` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="VAN_HANH-006"></a>
## VAN_HANH-006 — Rollback và giám sát sau phát hành

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò developer, qa và vận hành, tôi cần rollback và giám sát sau phát hành để build, migrate, triển khai, smoke, rollback và seed có kiểm soát.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Gắn release ID và lưu image digest.
2. Trước rollout backup/PITR và schema compatibility.
3. Deploy canary, kiểm tra health cùng business smoke.
4. Nếu lỗi code và schema tương thích đổi image cũ.
5. Nếu có external payment side effect thì roll-forward và reconciliation.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Production artifact có Dockerfile/compose nhưng chưa có release rehearsal hiện tại; readiness không chứng minh checkout.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [Dockerfile](F:/Learn/ticketing-platform/production/backend/Dockerfile:1) — `ENTRYPOINT`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
