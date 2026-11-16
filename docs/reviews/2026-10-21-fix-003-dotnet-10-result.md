# FIX-003 — Kết quả nâng runtime .NET 10

Ngày kiểm chứng: 2026-10-21 (UTC+07)  
Branch: `fix-003-dotnet-10-runtime-upgrade`  
HEAD nền: `405e07b6b58284eaac58d15a88489f3bc8ccb02a`  
Trạng thái: candidate đã build và chạy smoke cục bộ; validation chưa đóng vì suite `Ticketing.InventoryBooking.Tests` chưa hoàn tất.

Không có commit, push image hay deploy. Vì vậy kết quả gắn với working tree hiện tại trên branch và HEAD nền ghi trên, không phải một commit candidate.

## Quyết định và compatibility

Tại ngày tra cứu 2026-10-21, chọn .NET 10 LTS `10.0.13`, SDK `10.0.402`, target `net10.0`. Microsoft ghi .NET 10 hỗ trợ đến 2028-11-14 và .NET 9 hết hỗ trợ ngày 2026-11-10. EF Core chọn `10.0.13`; Npgsql EF provider và Npgsql chọn `10.0.3`; OpenIddict chọn `7.7.2`. Phiên bản package được giữ theo ma trận tương thích, không nâng major các thư viện nghiệp vụ khác. Quyết định và lịch sử .NET 9 được lưu trong amendment của [ADR-009](../adr/009-backend-stack.md#amendment--2026-10-21-nâng-runtime-production-lên-net-10-lts) (dòng 32–43).

Nguồn chính thức đã đọc ngày 2026-10-21:

| Nguồn | Kết luận/version |
|---|---|
| [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) và [.NET 10.0.13 release notes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.13/10.0.13.md) | .NET 10 LTS `10.0.13`; SDK `10.0.402`; .NET 9 `9.0.21` hết hỗ trợ 2026-11-10. |
| [EF Core release policy](https://learn.microsoft.com/en-us/ef/core/what-is-new/) và [EF Core 10 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/breaking-changes) | EF Core `10.0.13`, LTS; rà soát connection-string `Application Name` mặc định và tham số hóa collection. |
| [Npgsql EF 10 release notes](https://www.npgsql.org/efcore/release-notes/10.0.html) và [Npgsql 10 release notes](https://www.npgsql.org/doc/release-notes/10.0.html) | `Npgsql.EntityFrameworkCore.PostgreSQL`/`Npgsql` `10.0.3`; provider tương thích EF Core 10. Non-generic raw reads đổi `date`/`time` sang `DateOnly`/`TimeOnly`; DB suites là kiểm chứng runtime cho đường đọc hiện tại. |
| [OpenIddict 6→7 migration guide](https://documentation.openiddict.com/guides/migration/60-to-70) và [OpenIddict.EntityFrameworkCore 7.7.2](https://www.nuget.org/packages/OpenIddict.EntityFrameworkCore/7.7.2) | OpenIddict `7.7.2` hỗ trợ .NET 10/EF 10; `auth.openiddict_tokens.Type` cần mở rộng từ 50 lên 150 ký tự. |
| [ASP.NET Core 10 breaking changes](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/10/overview?view=aspnetcore-10.0) | Known API endpoints có thể nhận 401/403 thay cho redirect đăng nhập cookie; smoke xác minh các API guest/unauthorized. |
| [Microsoft VSTest releases](https://github.com/microsoft/vstest/releases) | `Microsoft.NET.Test.Sdk` `18.0.0`; xUnit framework giữ `2.9.3`, Visual Studio adapter `3.1.5`. |

## Thay đổi

- Đổi cả 22 project file dưới `production/backend` và `production/tests` sang `net10.0`; các package EF dùng `10.0.13`, provider/Npgsql dùng `10.0.3`, OpenIddict dùng `7.7.2`. Ví dụ: [Ticketing.Api.csproj](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj:4) và [Ticketing.Identity.csproj](../../production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj:4).
- Pin SDK/runtime trong [Dockerfile](../../production/backend/Dockerfile:18), [CI](../../.github/workflows/ci.yml:23) và [PR workflow](../../.github/workflows/pr.yml:44). Thêm tool manifest [dotnet-tools.json](../../production/backend/.config/dotnet-tools.json:3) pin `dotnet-ef` `10.0.13`. Không có `global.json`; [migrate.ps1](../../scripts/migrate.ps1:15) lấy API project từ repo root và không hard-code framework version.
- Cập nhật API dùng `System.Net.IPNetwork` và `KnownIPNetworks`, tương thích API forwarded headers mới của .NET 10: [Program.cs](../../production/backend/src/Ticketing.Api/Program.cs:391) và dòng 409.
- Thêm migration [20261021144553_OpenIddictTokenTypeMaxLength150](../../production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/Migrations/20261021144553_OpenIddictTokenTypeMaxLength150.cs:11), chỉ mở rộng `auth.openiddict_tokens.Type` từ `varchar(50)` lên `varchar(150)`. Snapshot cập nhật; không sửa migration lịch sử. `Down` tồn tại theo convention EF nhưng không được dùng khi rollback runtime.
- Cập nhật [ADR-009](../adr/009-backend-stack.md#amendment--2026-10-21-nâng-runtime-production-lên-net-10-lts): giữ nguyên quyết định .NET 9 lịch sử, ghi version, breaking changes và phạm vi PoC/spikes. PoC/spike độc lập vẫn ở `net9.0`, không được tham chiếu/copy vào production; tài liệu archive giữ nguyên lịch sử. `qr-key-init.Dockerfile` chỉ dùng Alpine/OpenSSL nên không có runtime .NET để nâng.
- Sửa assertion migration trong [rehearse-rollback.ps1](../../scripts/rehearse-rollback.ps1:102) theo `__EFMigrationsHistory` và cột hiện hành `auth.openiddict_tokens.Type`.
- Sửa [smoke.mjs](../../scripts/smoke.mjs:92) để guest ghi outbox phải nhận 401. [OutboxController](../../production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:11) yêu cầu policy `PrivilegedMfa`; smoke cũ mong 202 ở endpoint này nên trái contract.

## Build, migration và runtime evidence

Các lệnh dưới đây chạy trên sandbox/local PostgreSQL riêng; dữ liệu migration chỉ là synthetic. Password, QR private key và thông tin xác thực không được ghi vào báo cáo.

| Lệnh/phạm vi | Exit/result |
|---|---|
| `dotnet tool restore` tại `production/backend` | 0; khôi phục `dotnet-ef 10.0.13`. |
| `dotnet restore production/backend/Ticketing.sln --verbosity minimal` | 0. |
| `dotnet restore production/Ticketing.sln --verbosity minimal` | 0; NuGet hiện cảnh báo một số advisory đã tồn tại, liệt kê ở phần giới hạn. |
| `dotnet build production/backend/Ticketing.sln --configuration Release --no-restore -m:1 -nodeReuse:false` | 0; 13 project, 0 warning/error. |
| `dotnet build production/Ticketing.sln -c Release --no-restore -m:1 -nodeReuse:false -p:PreserveCompilationContext=false` | 0; 0 error, 8 warning (advisory dependency, nullable/analyzer). Cờ cuối chỉ dùng để tránh lỗi Windows EFS khi MSBuild chép ASP.NET reference assemblies vào F:. |
| `dotnet publish src/Ticketing.Api/Ticketing.Api.csproj -c Release --no-restore --output <temp>` tại `production/backend` | 0; output `net10.0`, framework-dependent. |
| `docker build -f production/backend/Dockerfile -t ticketing-api:fix003-dotnet10-20261021 .` | 0; runtime image chứa `Microsoft.AspNetCore.App` và `Microsoft.NETCore.App` `10.0.13`. |
| `dotnet run --no-build -c Release --project src/Ticketing.Api/Ticketing.Api.csproj -- --migrate` với DB sạch | 0; `public."__EFMigrationsHistory"` có 77 migration, bao gồm migration mới; `Type` là 150. |
| Upgrade DB có sẵn: áp dụng auth migrations từ baseline `20260906110756_InitialAuthSchema` lên candidate | 0; row OpenIddict synthetic còn nguyên sau migration và cột có giới hạn 150. Tiền, thời gian, ticket, inbox/outbox không bị đổi bởi migration này. |
| `npm ci --no-audit --fund=false`, `npm run build` tại `production/frontend` | cả hai 0; frontend bundle build được. |
| `docker build -f production/frontend/Dockerfile -t ticketing-web:fix003-dotnet10-20261021 .` | 0. |
| Candidate API + Nginx frontend trên PostgreSQL sandbox; `node scripts/smoke.mjs` | 0, `[smoke] PASS`: SPA HTML, `/health/live`, `/health/ready`, version, guest session/CSRF/logout và 401 cho outbox/media guest. |
| Rollback image từ baseline `405e07b6b58284eaac58d15a88489f3bc8ccb02a`; chạy .NET 9 API trên DB đã migrate lên candidate, `Migrations__ApplyOnStartup=false` | API khởi động ở Development tier; `/health/ready` trả 200. Không chạy migration `Down`. Đây là kiểm tra schema-compatible/readiness cục bộ, không phải staging rehearsal đầy đủ. |

Lệnh `scripts/migrate.ps1 -Action plan` (đọc-only) thành công (`$? = True`) và liệt kê migration mới. `git diff --check` exit 0, không phát hiện whitespace error; Git chỉ cảnh báo line-ending LF/CRLF trên working tree Windows.

## Backend test suites

Lệnh runner là `scripts/test.ps1`, mỗi project chạy trong process riêng. Test chạy với `REQUIRE_TEST_POSTGRES=true` và DB trong Docker riêng. Vì F: báo lỗi Windows “The specified file could not be encrypted” khi chép reference assemblies, full run dùng worktree tạm trên C: chứa cùng branch diff và project/test sources.

| Suite | Passed | Failed | Skipped | Kết quả |
|---|---:|---:|---:|---|
| `Ticketing.Admission.Tests` | 86 | 0 | 0 | Pass |
| `Ticketing.Catalog.Tests` | 158 | 22 | 0 | Fail; lần đối chiếu trước trên baseline .NET 9 cũng có 158 pass/22 fail, nhưng không lưu danh sách test fail để so từng case. |
| `Ticketing.MapDefinition.Tests` | 66 | 0 | 0 | Pass |
| `Ticketing.Media.Tests` | 127 | 0 | 0 | Pass |
| `Ticketing.Notification.Tests` | 73 | 0 | 0 | Pass |
| `Ticketing.Api.Tests` | 690 | 0 | 0 | Pass |
| `Ticketing.InventoryBooking.Tests` | — | — | — | Chưa hoàn tất; lần chạy lại với PostgreSQL `max_connections=300` có marker `EventPublishedConsumerTests.Handle_ProvisioningFailure_RollsBackEarlierTicketsAndInboxMark` ở xUnit 6:52, sau đó không có output/DB query mới hơn 13 phút. Mình dừng sau 20 phút; không có final summary, exit code hay skip count. |
| `Ticketing.OrganizerCenter.Tests` | 51 | 0 | 0 | Pass; chạy riêng qua `scripts/test.ps1 -Project Ticketing.OrganizerCenter.Tests`, exit 0. |

### Phân loại 22 lỗi Catalog được tái chạy

Tái chạy `scripts/test.ps1 -Project Ticketing.Catalog.Tests` trên candidate .NET 10 với PostgreSQL sandbox riêng xác nhận lại **158 pass, 22 fail, 0 skip**. Log chi tiết cho thấy bốn nhóm:

1. **13 `PublicEventSearchTests` và 6 `CatalogFlowIntegrationTests` — test setup không bật auto-approve (19 lỗi).** [CatalogOptions](../../production/backend/src/Modules/Ticketing.Catalog/Options/CatalogOptions.cs:14) mặc định `AutoApproveEvents = false`. Helper `PublishEventAsync` tự truyền `new CatalogOptions()` tại [PublicEventSearchTests.cs](../../production/tests/Modules/Ticketing.Catalog.Tests/Application/PublicEventSearchTests.cs:120); helper `BuildPublishableEventAsync` cũng dùng harness có `Options = new()` tại [TestFakes.cs](../../production/tests/Modules/Ticketing.Catalog.Tests/Fakes/TestFakes.cs:181), nhưng các test này kỳ vọng `Published` mà không bật option. Event vì thế ở `PendingReview`: public search trả 0 kết quả, public detail ném `NotFoundException`, submit lần hai trả sai business error so với assertion, venue vẫn được sửa, và outbox `EventPublished` không được ghi. Đây là lỗi cấu hình/default trong test, không phải bằng chứng rằng runtime .NET 10 làm hỏng public query.
2. **Hai test `ConcurrentAssignBeforePublish_UsesLockedAggregateForOutbox` và `ConcurrentAssignBeforeReviewApproval_UsesLockedAggregateForOutbox` — hai snapshot không giữ cùng seat IDs.** [SeatedSnapshotSection](../../production/tests/Modules/Ticketing.Catalog.Tests/Application/CatalogFlowIntegrationTests.cs:111) tạo `Guid.NewGuid()` cho từng seat. Mỗi test gọi helper đó riêng cho snapshot thứ nhất và thứ hai; ticket đã gắn allocation từ snapshot đầu nên validation trên snapshot thứ hai ném `ConflictException` (“ticket type ... không còn hợp lệ với ... map version”) trước khi assertion về locked aggregate/outbox chạy. Fixture cần giữ nguyên IDs khi tạo revision mới nếu đang mô phỏng cùng layout.
3. **`CatalogPostgresRaceTests.SubmitAndMapSave_AreSerializedOnVenueLock` — assertion đòi một thao tác conflict nhưng log ghi nhận cả hai thao tác thành công.** Test yêu cầu đúng một `Attempt.Succeeded` và một `ConflictException` tại [CatalogPostgresRaceTests.cs](../../production/tests/Modules/Ticketing.Catalog.Tests/Infrastructure/CatalogPostgresRaceTests.cs:580). Luồng này publish event đã gắn immutable map snapshot; [EnsureWriteScopeAsync](../../production/backend/src/Modules/Ticketing.MapDefinition/Application/VenueMapService.cs:428) chỉ chặn sửa live map khi còn public event legacy chưa có snapshot. Vì vậy map save chạy sau publish có thể hợp lệ và làm test fail dù snapshot của show vẫn bất biến. Cần xác nhận invariant mà test muốn bảo vệ rồi đồng bộ assertion hoặc hành vi sản phẩm.

Baseline .NET 9 được ghi nhận trước đó có cùng **tổng số** 158/22; log baseline không lưu tên test và exception nên chưa chứng minh chính xác cả 22 case này trùng baseline. Các source `.cs` của Catalog test/application không nằm trong diff .NET 10; tuy nhiên race case cần được coi riêng vì tổng số đếm không đủ để loại trừ thay đổi hành vi/thời điểm do package/runtime.

Lần chạy riêng `Ticketing.InventoryBooking.Tests` đầu dùng PostgreSQL mặc định `max_connections=100` và có failure markers ở `AvailabilityNotifyIntegrationTests`; `BookingTestFixture` và `InventoryTestFixture` mỗi fixture cho pool tối đa 50 (`BookingTestFixture.cs:25-28`, `InventoryTestFixture.cs:21-28`), còn listener test cần thêm connection để LISTEN/kiểm tra (`AvailabilityNotifyIntegrationTests.cs:244-266`). Đây là giới hạn của container test ban đầu. Chạy lại với `max_connections=300` không lặp các marker availability, nhưng suite vẫn mắc ở consumer test và không trả final summary sau 20 phút. Hai lần bị dừng thủ công nên không khẳng định test nào pass/fail cuối cùng hoặc bị skip; không quy marker consumer cho .NET 10 nếu chưa đối chiếu baseline. Full runner chưa có final exit code. Chưa chạy CI Windows/Linux matrix.

## Image inventory và giới hạn rollback

Đây là Docker image IDs cục bộ (config digest), chưa push registry nên chưa có registry manifest digest:

| Vai trò | Tag | Local image ID | Runtime |
|---|---|---|---|
| Candidate API | `ticketing-api:fix003-dotnet10-20261021` | `sha256:88e81dfefdc87ec929a08f797619e768ac9e9cb4fa5a47f2253c380e57b88311` | ASP.NET/.NET `10.0.13` |
| Rollback API baseline | `ticketing-api:fix003-rollback-dotnet9-20261021` | `sha256:22d597abff388ebf4e3412437d0de8852e294b193aa6a16e8df84c7bd6285a27` | ASP.NET/.NET `9.0.21` |
| Candidate web | `ticketing-web:fix003-dotnet10-20261021` | `sha256:7ff831ec8f1634fc94e56c2c4155691fbe32c6174ba40120894db7f53bb99f3` | Nginx/static frontend |

DB rollback an toàn theo hướng giữ schema candidate và chạy lại binary .NET 9; không gọi EF `Down` hay hạ schema. Local baseline API readiness trả 200 trên schema candidate là bằng chứng hẹp cho đường này. Chưa chạy đủ bốn phase của `rehearse-rollback.ps1`, chưa kiểm tra auth/payment traffic với baseline binary, chưa xác nhận token `Type` tùy chỉnh nào có giá trị dài hơn 50, và chưa thực hiện staging rollout. Ops cần lưu image registry digest/version trước staging và xác nhận lịch rollout theo ADR/Q8.

## Giới hạn còn mở

- `Ticketing.InventoryBooking.Tests` chưa có final counts. Cần tìm nguyên nhân testhost không tiến triển sau consumer failure marker, lấy final failure details và chạy baseline .NET 9 để phân loại trước khi coi FIX-003 hoàn tất.
- Restore cảnh báo dependency cũ: `SixLabors.ImageSharp 3.1.8` high severity; `AngleSharp 0.17.1` và `HtmlSanitizer 8.0.744` moderate. Frontend install cũng báo audit findings hiện hữu. Không đổi các dependency này trong task runtime vì cần scope/security review riêng.
- Chưa chạy workflow Windows/Linux trên CI, full four-phase rollback rehearsal, staging hay production. Không có production result nào được khẳng định.
