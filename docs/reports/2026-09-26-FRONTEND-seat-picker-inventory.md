# Frontend seat picker and Inventory availability

## Phạm vi

- `FRONTEND-013`: nối sơ đồ của selected show với availability inventory, cho phép chọn ghế bằng inventory unit ID và GA bằng bucket ID, hiển thị số vé GA còn lại và giới hạn max/order.
- `FRONTEND-014`: SignalR mặc định và SSE fallback subscribe theo show đang chọn; snapshot REST chạy sau join, event trong lúc lấy snapshot được buffer rồi reconcile. Reconnect/resync và cleanup theo show được xử lý.
- Không tạo hold/booking; lựa chọn hiện trong biểu mẫu event detail để luồng Booking dùng tiếp.

## Contract cần bổ sung

- Availability snapshot trước đây thiếu `TicketTypeId`/`SeatDefinitionId` ở seats và `TicketTypeId` ở buckets. Đã thêm các trường này để FE ghép đúng inventory với ticket type và map seat definition, không suy diễn bucket theo thứ tự hoặc dùng section ID thay inventory ID.
- Thêm `InventoryBucket.Version` tăng nguyên tử cùng mỗi thay đổi GA; snapshot và realtime event cùng trả version này để client loại event cũ khi reconcile snapshot.
- Public ticket type trước đây bỏ `SeatMapSectionId`; đã đưa trường này vào DTO công khai để gắn ticket type với khu vực trên map.
- `snapshotVersion` và `serverTime` được đọc từ response và hiển thị như metadata snapshot. Snapshot chỉ là thông tin tham khảo; chưa có thao tác giữ vé.

## Đã xác minh

- `npm run build` — pass (có cảnh báo bundle JavaScript chính >500 kB như trước).
- `npm test` — 176 tests pass, gồm snapshot GA, stale buffered bucket event, selectedShow reset, subscribe-before-snapshot, reconnect/resync, cleanup khi `start()` đang chờ và điều chỉnh GA khi tồn giảm.
- `git diff --check` — pass.

Không tạo hold/booking; lựa chọn chỉ được giữ ở UI để luồng form/Booking dùng tiếp.
