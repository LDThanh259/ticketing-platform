# MEDIA-004 — Xem chi tiết asset

- Commit base: `d3f283b`, commit head: `374ef6d`.
- Thay đổi: asset detail dùng cùng authenticated owner/global permission guard.
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — chưa có staging evidence; 404/403 mapping cần smoke trên host có exception middleware.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-005.
