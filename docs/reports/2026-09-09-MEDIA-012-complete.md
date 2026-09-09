# MEDIA-012 — Hoàn tất upload chia phần

- Commit base: `452ad0a`, commit head: ghi sau khi commit.
- Thay đổi: complete yêu cầu đủ dãy part, ETag/size hợp lệ và tổng byte đúng metadata; response lấy status thực tế của asset (video là `Processing`, không giả `Ready`).
- Migration/SQL: không có.
- Test evidence: Media test project — 77 passed.
- Trạng thái: PARTIAL — chưa có PostgreSQL/MinIO/staging evidence; RabbitMQ transcode là dependency tiếp theo.
- Rollback: rollback application commit; không xóa object/bucket dùng chung.
- Task kế tiếp: MEDIA-013.
