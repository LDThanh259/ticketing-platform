# MEDIA-005 — Tải asset

- Commit base: `374ef6d`, commit head: `fe2cca2`.
- Thay đổi: download stream áp dụng authenticated owner guard trước storage read; deleted/missing asset không mở stream.
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed at final head `9bfdc2d`.
- Security: khác owner bị forbidden, không lộ storage key/path; signed internal download giữ method/purpose/expiry/owner checks.
- Trạng thái: PARTIAL — local test pass, MinIO/staging parity chưa có evidence.
- Rollback: rollback application commit, không xóa object.
- Task kế tiếp: MEDIA-006.
