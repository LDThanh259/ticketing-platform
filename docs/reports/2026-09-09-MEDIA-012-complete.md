# MEDIA-012 — Hoàn tất upload chia phần

- Commit base: `452ad0a`, commit head: `e53e73e`.
- Thay đổi: complete yêu cầu đủ dãy part, ETag/size hợp lệ và tổng byte đúng metadata; response lấy status thực tế của asset (video là `Processing`, không giả `Ready`).
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — chưa có PostgreSQL/MinIO/staging evidence; RabbitMQ transcode là dependency tiếp theo.
- Rollback: rollback application commit; không xóa object/bucket dùng chung.
- Task kế tiếp: MEDIA-013.
