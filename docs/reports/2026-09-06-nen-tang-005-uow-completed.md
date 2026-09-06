# Bàn giao NEN_TANG-005 — Transaction xuyên Booking/Inventory (completed-state UoW)

- Ngày: 2026-09-06
- Branch: `nen-tang-005-uow-completed` (base: `develop` @ `17cb731`; NEN_TANG-007 chưa merge — xem ghi chú giao nhau ở cuối)
- Task: NEN_TANG-005 — phase 1 (Nền tảng giao dịch)
- Trạng thái: **code hoàn tất + test pass (Postgres thật); CHƯA đóng go-live** — còn smoke staging cancel/timeout từng bước.

## Tài liệu đã đọc (tái lập)

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` (NEN_TANG-005), `docs/module-nen-tang/01..03`
- Mã nguồn: `Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs`, `Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs`, `Api/BookingInternalEndpoints.cs`
- Test: `CreateHoldHandlerTests` (InventoryBooking, Postgres), fixture `BookingTestFixture`

## Thiếu sót gốc

1. UoW không có trạng thái: replay/conflict return sớm dựa dispose để rollback (transaction mở tới khi scope kết thúc).
2. Lỗi realtime sau `CommitAsync` (notify giữ trong try) làm catch gọi `RollbackAsync` trên transaction **đã commit** → exception/nguy cơ báo lỗi dù hold đã chốt.
3. `DisposeAsync` luôn dispose transaction → tự rollback nếu chưa commit (ngầm, khó kiểm soát).

## Thay đổi production

**`Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs`**
- State machine `NotStarted / Begun / Completed / RolledBack`.
- `BeginAsync` chỉ hợp lệ từ NotStarted; `Enlist` chỉ khi Begun.
- `CommitAsync`: completed/rolledback → no-op; sau commit dispose transaction, set null, state Completed.
- `RollbackAsync`: **completed → no-op (không rollback sau commit)**; rolledback/notstarted → no-op; begun → rollback + dispose + state RolledBack.
- `DisposeAsync`: chỉ đóng transaction còn đang hoạt động (đã commit/rollback thì `_transaction` null); best-effort không throw.
- Thêm `bool IsCompleted`.

**`Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs`**
- Thêm `ILogger<CreateHoldHandler>`.
- Khai báo `holdId/expiresAt/seatResult` ngoài try để dùng sau commit.
- Trả sớm replay/conflict/processing → `await uow.RollbackAsync(ct)` tường minh trước khi return (hết phụ thuộc dispose).
- Nhánh notify realtime chuyển ra NGOÀI try/catch transaction, best-effort: commit xong → thử notify, fail chỉ log warning (không biến 500 cho request đã thành công).

**`BookingInternalEndpoints`** — không đổi code (các nhánh đã rollback trước return; post-commit chỉ log/Ok); nhờ UoW mới, bất kỳ lỗi sau commit cũng không rollback lại transaction đã commit.

## Test command và kết quả (PostgreSQL localhost)

```text
$env:MSBUILDDISABLENODEREUSE='1'
dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

dotnet test production/tests/Ticketing.Api.Tests.csproj -m:1 -nodeReuse:false --filter "FullyQualifiedName~CrossModuleUnitOfWork"
→ Passed: 2, Failed: 0   (commit→rollback no-op & row persists; rollback removes row; double commit/rollback no-op; dispose sau commit không throw)

dotnet test production/tests/Ticketing.InventoryBooking.Tests/... --filter "FullyQualifiedName~CreateHoldHandler"
→ Passed: 9, Failed: 0   (integration Postgres: hold seats+GA, duplicate seat reject, inventory unavailable, idempotency…)
```

## Rủi ro còn lại / merge note

- Chưa smoke cancel/request-timeout tại từng bước transaction trên staging.
- Ghi chú giao nhau: branch này chứa 2 fix compile test (RoutingOutboxPublisherTests/EventPublishedConsumerTests thêm `LeaseUntil: null`) giống hệt nội dung trên branch `nen-tang-007-dispatch-consumers` chưa merge — khi merge cả hai sẽ conflict nhẹ ở 2 file này (ưu tiên lấy bản đầy đủ của nen-tang-007: có thêm ConsumerName).
- Rollback: revert commit; không đổi schema/migration.

## Cập nhật tài liệu kèm theo

- `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`: dòng NEN_TANG-005.

## Đề xuất task kế tiếp

- VAN_HANH-002 (Booking schema vào migration job) rồi NEN_TANG-008 (chuẩn hóa lỗi/correlation).
