# MEDIA-011 — Liệt kê phần để tiếp tục upload

- Commit base: `3411d29`, commit head: ghi sau khi commit.
- Thay đổi: list parts yêu cầu session tồn tại, owner đúng và session còn active; dữ liệu được đọc theo session đã scope.
- Migration/SQL: không có.
- Test evidence: Media test project — 76 passed.
- Trạng thái: PARTIAL — local/fake pass; cần MinIO list parity và staging resume evidence.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-012.
