# MEDIA-009 — Multipart URL contract correction

- Commit base: `7659ed0`, commit head: ghi sau khi commit.
- Thay đổi: Local provider trả đúng route `/api/media/large-upload/{sessionId}/parts/{partNumber}`.
- Migration/SQL: không có.
- Test evidence: Media test project — chạy sau commit.
- Trạng thái: PARTIAL — local regression pass dự kiến; MinIO/staging chưa có evidence.
- Rollback: rollback application commit.
