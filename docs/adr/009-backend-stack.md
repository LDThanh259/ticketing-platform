# ADR-009: ASP.NET Core/.NET 9 và PostgreSQL

**Trạng thái:** Accepted  
**Ngày:** 2026-08-13

## Context

Backend cần API, JWT validation, domain transactions, background workers và integration adapters. Inventory/order/payment cần relational constraints và transaction mạnh.

## Decision

- Backend dùng ASP.NET Core trên .NET 9.
- PostgreSQL là database/source of truth.
- Bắt đầu bằng modular monolith; module boundaries theo domain model.
- PostgreSQL major version, EF Core/Dapper strategy và managed provider được chốt sau compatibility/benchmark spike.

## Consequences

- Có hệ sinh thái .NET thống nhất cho API/workers và JWT Bearer validation.
- Được lợi từ PostgreSQL transaction, conditional update, constraint và PITR.
- Team phải quản lý migrations, connection budget, query plans và upgrades.
- Không nâng code MVC PoC thành production một cách mặc định; production scaffold mới target .NET 9.
- .NET 9 hết hỗ trợ ngày 10/11/2026, vì vậy phải có runtime-upgrade epic hoàn thành trước mốc này. Việc chọn .NET 9 là ràng buộc ngắn hạn, không phải quyết định tránh nâng cấp dài hạn.

## Review triggers

- Provider/platform bắt buộc runtime khác.
- PostgreSQL benchmark không đạt sau khi đã tối ưu đúng mức.
- Module cần scale/deploy độc lập dựa trên số liệu vận hành.
- Runtime tiến gần ngày 10/11/2026 hoặc dependency ngừng hỗ trợ .NET 9.

## Amendment — 2026-10-21: nâng runtime production lên .NET 10 LTS

**Quyết định hiện hành:** production backend target `net10.0`; SDK pin `10.0.402`, ASP.NET runtime pin `10.0.13`. Các version được chọn theo bản stable mới nhất đang được hỗ trợ ngày 21/10/2026, không phải lịch production rollout đã được owner phê duyệt.

- Microsoft xác nhận .NET 10 là LTS, patch mới nhất `10.0.13` (13/10/2026), hỗ trợ tới 14/11/2028; .NET 9 `9.0.21` hết hỗ trợ 10/11/2026. [Support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) và [.NET 10.0.13 release notes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.13/10.0.13.md).
- EF Core chọn `10.0.13`, LTS tới 10/11/2028. Npgsql chọn `Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3` và `Npgsql 10.0.3`; provider 10 nhắm EF Core 10 và yêu cầu EF Core ít nhất `10.0.4`. [EF Core release policy](https://learn.microsoft.com/en-us/ef/core/what-is-new/) và [Npgsql 10 release notes](https://www.npgsql.org/efcore/release-notes/10.0.html).
- OpenIddict chọn `7.7.2`; package chính thức multi-target `net10.0` và EF Core 10. Mốc 7.x yêu cầu `auth.openiddict_tokens.type` mở rộng từ 50 lên 150 ký tự, vì vậy có migration forward mới; không sửa migration lịch sử. [OpenIddict 6→7 migration guide](https://documentation.openiddict.com/guides/migration/60-to-70) và [NuGet compatibility](https://www.nuget.org/packages/OpenIddict.EntityFrameworkCore/7.7.2).
- ASP.NET Core 10 đổi mặc định cookie challenge trên API endpoint được nhận diện: trả 401/403 thay vì redirect 302. Giữ mặc định framework và xác minh auth/BFF qua test; không bật compatibility switch khi chưa có lỗi ứng dụng chứng minh cần. [ASP.NET Core 10 breaking changes](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/10/overview?view=aspnetcore-10.0).
- EF Core 10 thêm `Application Name` mặc định vào connection string và đổi cách phát tham số cho parameterized collections; rà soát các integration tests/connection diagnostics. [EF Core 10 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/breaking-changes). Npgsql 10 đổi kiểu CLR trả về cho một số non-generic read API (`date` → `DateOnly`, `time` → `TimeOnly`); các raw readers hiện dùng trong backend đọc timestamp columns, cần được xác minh bằng bộ DB tests. [Npgsql 10 breaking changes](https://www.npgsql.org/doc/release-notes/10.0.html).
- SDK/tooling pin: `10.0.402`, `dotnet-ef 10.0.13`, VSTest SDK `18.0.0` và xUnit Visual Studio adapter `3.1.5`; không đổi xUnit test framework hoặc thư viện nghiệp vụ khác nếu restore/build/test không đòi hỏi. [Microsoft VSTest releases](https://github.com/microsoft/vstest/releases).

Các project production và tám test projects được nâng cùng target/package matrix. Các PoC/spikes dưới `poC/` và `spikes/` vẫn giữ `net9.0` để tránh biến thử nghiệm độc lập thành dependency production; chúng không nằm trong Docker image hay production CI. Cần một gói port riêng trước khi tiếp tục chạy chúng sau ngày .NET 9 hết hỗ trợ. Tài liệu archive/reports giữ nguyên nội dung lịch sử.

Đây là quyết định source/runtime cho candidate. Việc rollout production, ngày release và kiểm tra staging vẫn thuộc owner/Ops; không được suy từ việc build hoặc migration test thành production approval.
