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
