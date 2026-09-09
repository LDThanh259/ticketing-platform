# MEDIA-009 — Multipart URL contract correction

- Commit base: `7659ed0`, commit head: `9bfdc2d`.
- Thay đổi: Local provider trả đúng route `/api/media/large-upload/{sessionId}/parts/{partNumber}`.
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed.
- Trạng thái: PARTIAL — local regression pass dự kiến; MinIO/staging chưa có evidence.
- Rollback: rollback application commit.
