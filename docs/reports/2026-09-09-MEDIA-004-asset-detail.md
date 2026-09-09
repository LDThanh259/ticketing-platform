# MEDIA-004 — Xem chi tiết asset

- Commit base: `d3f283b`, commit head: ghi sau khi commit.
- Thay đổi: asset detail dùng cùng authenticated owner/global permission guard.
- Migration/SQL: không có.
- Test evidence: Media test project — 74 passed.
- Trạng thái: PARTIAL — chưa có staging evidence; 404/403 mapping cần smoke trên host có exception middleware.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-005.
