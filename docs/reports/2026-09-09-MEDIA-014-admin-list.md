# MEDIA-014 — Liệt kê asset quản trị

- Commit base: `e263206`, commit head: `59b783c` (permission seed finalized at `7659ed0`).
- Thay đổi: admin list yêu cầu authenticated user và `media.assets.read.global`; page/size được giới hạn rõ `page >= 1`, `size 1..100` trước query.
- Migration/SQL: không có.
- Test evidence: Media test project — 80 passed at final head `9bfdc2d`.
- Security: unauthorized/forbidden và unbounded paging đều có negative case; không trả storage secret/path ngoài DTO.
- Trạng thái: PARTIAL — local test pass; cần xác nhận permission seed và staging admin smoke.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-016.
