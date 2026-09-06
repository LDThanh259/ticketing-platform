# Sprint 07 — Map Editor production

**Trạng thái:** Forecast  
**Outcome:** Organizer tạo, sửa, validate và publish immutable map version dùng được cho reserved show.

## Điều kiện đầu vào

- SPA framework và Map Engine stable.
- Map schema/version/migration/asset security Ready.
- Rules thay map sau sales/hold/sold được chốt.
- Organizer permission/audit Ready.

## Phạm vi dự kiến

- Canvas/image/zone/row/seat editing.
- Undo/redo, autosave draft, ETag conflict.
- Validation unique seat identity, geometry/capacity.
- Asset upload bảo mật.
- Publish immutable map version và show assignment.
- Import/export có schema version.
- Performance/accessibility/visual tests.

## Ngoài phạm vi

- Collaboration realtime nhiều editor.
- Auto-generate venue phức tạp/AI.
- Migration tùy ý của sold seat.

## Demo

Organizer tạo map, publish version, gắn vào show; customer mở map và mua reserved seat. Sửa tiếp tạo version mới, không mutate version đang bán.

## Exit criteria

- Published version immutable/checksum/audit.
- Concurrent edit conflict được xử lý.
- Import/upload validation/security pass.
- Pilot-hardening backlog Ready.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
