# Bàn giao VAN_HANH-002 — Migration và boot database sạch (Booking schema)

- Ngày: 2026-09-06
- Branch: `van-hanh-002-booking-migration` (base: `develop` @ `17cb731`)
- Task: VAN_HANH-002 — phase 1 (Nền tảng giao dịch)
- Trạng thái: **code bổ sung + migration review xong; CHƯA đóng go-live** — cần chạy empty-DB smoke / upgrade existing DB trong deployment job staging.

## Tài liệu đã đọc (tái lập)

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (VAN_HANH-002), `docs/module-van-hanh/01..03`
- Mã nguồn: `Ticketing.Api/Program.cs` (BootstrapPersistenceAsync), `Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs`, `BookingDbContextFactory.cs`, `Migrations/20260823121358_InitialBookingSchema.cs`
- `docs/archive/operations/deployment.md` (nguồn lịch sử — chỉ để truy vết)

## Thiếu sót gốc

- Migration EF `InitialBookingSchema` cho Booking đã tồn tại nhưng `BootstrapPersistenceAsync` **không migrate BookingDbContext** → clean deploy qua bootstrap vẫn thiếu bảng `booking_*`; test harness dùng EnsureCreated không phải đường deployment.

## Review migration Booking

- `booking_idempotency_records`: PK(id), `Scope`/`ActorId`/`KeyHash`/`Status`… — không có unique index trên (Scope,ActorId,KeyHash) nhưng luồng insert dùng advisory lock + chỉ tồn tại 1 record/key (CreateHoldHandler) nên không có unique constraint bổ sung trong snapshot hiện tại; ghi nhận như rủi ro đã biết (không đổi migration trong task này — tránh chạm schema đang dùng, cần xử lý riêng nếu product yêu cầu).
- `holds` (PK, ShowId/ActorId UUID mềm), `hold_items` (check constraint `chk_hold_item_target`: đúng 1 trong 2 InventoryUnitId/BucketId; FK cascade tới holds).
- `orders`/`order_items` (nửa sau migration) — entity hiện chưa có command tạo order (BOOKING-006 là task riêng).
- Không FK cross-module cứng (UUID mềm) → Booking migrate độc lập, thứ tự an toàn sau các module chính.

## Thay đổi production

**`Ticketing.Api/Program.cs`**
- Thêm `using Ticketing.Booking.Infrastructure.Persistence;`.
- Trong `BootstrapPersistenceAsync`, sau nhóm MapDefinition: lấy `BookingDbContext` và `Database.MigrateAsync()` — cùng điều kiện `Migrations:ApplyOnStartup` như các context khác (mặc định `false`; Production chỉ migrate qua job chủ đích, đúng yêu cầu).
- Ghi chú code giải thích lý do bổ sung.

Không đổi migration/schema.

## Test command và kết quả

```text
$env:MSBUILDDISABLENODEREUSE='1'
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)
```

Chưa chạy `dotnet ef database update` ở môi trường này (tránh side effect lên DB dùng chung); bước này thuộc deployment job staging — xem mục còn lại.

## Rủi ro còn lại và rollback

- Cần smoke staging: (1) empty-DB → bootstrap tạo đủ schema gồm booking; (2) upgrade DB cũ đã chạy bootstrap → `MigrateAsync` idempotent không lỗi; (3) xác nhận startup Production không tự migrate khi cờ tắt.
- Không có unique(Scope,ActorId,KeyHash) trên booking_idempotency_records trong snapshot — ghi nhận, không đổi migration vội.
- Rollback: revert commit (chỉ đổi Program.cs + docs).

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng VAN_HANH-002.

## Đề xuất task kế tiếp

- NEN_TANG-008 (chuẩn hóa lỗi/correlation) — task cuối trong nhóm đã xác nhận.
