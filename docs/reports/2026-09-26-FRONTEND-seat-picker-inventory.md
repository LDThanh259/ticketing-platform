# Frontend seat picker and Inventory availability

## Phạm vi

- `FRONTEND-013`: nối sơ đồ của selected show với availability inventory, cho phép chọn ghế bằng inventory unit ID và GA bằng bucket ID, hiển thị số vé GA còn lại và giới hạn max/order.
- `FRONTEND-014`: vòng này dùng REST snapshot theo yêu cầu thu hẹp scope. Tự tải lại snapshot khi đổi show, hủy request cũ và có nút thử lại nếu request lỗi.
- Không tạo hold/booking; lựa chọn hiện trong biểu mẫu event detail để luồng Booking dùng tiếp.

## Contract cần bổ sung

- Availability snapshot trước đây thiếu `TicketTypeId`/`SeatDefinitionId` ở seats và `TicketTypeId` ở buckets. Đã thêm các trường này để FE ghép đúng inventory với ticket type và map seat definition, không suy diễn bucket theo thứ tự hoặc dùng section ID thay inventory ID.
- Public ticket type trước đây bỏ `SeatMapSectionId`; đã đưa trường này vào DTO công khai để gắn ticket type với khu vực trên map.
- `snapshotVersion` và `serverTime` được đọc từ response và hiển thị như metadata snapshot. Snapshot chỉ là thông tin tham khảo; chưa có thao tác giữ vé.

## Đã xác minh

- `npm run build` — pass (có cảnh báo bundle JavaScript chính >500 kB như trước).
- `npm test` — 172 tests pass, gồm snapshot GA và reset state khi đổi selectedShow.
- `git diff --check` — pass.

Realtime SignalR/SSE, resync/reconnect và thay đổi map checkout/hold nằm ngoài scope REST-only của vòng này.
