# MEDIA-011 — Liệt kê phần để tiếp tục upload

- Commit base: `3411d29`, commit head: `452ad0a`.
- Thay đổi: list parts yêu cầu session tồn tại, owner đúng và session còn active; dữ liệu được đọc theo session đã scope.
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — local/fake pass; cần MinIO list parity và staging resume evidence.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-012.
