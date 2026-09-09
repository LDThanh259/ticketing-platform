# MEDIA-014 — Liệt kê asset quản trị

- Commit base: `e263206`, commit head: ghi sau khi commit.
- Thay đổi: admin list yêu cầu authenticated user và `media.assets.read.global`; page/size được giới hạn rõ `page >= 1`, `size 1..100` trước query.
- Migration/SQL: không có.
- Test evidence: Media test project — 79 passed.
- Security: unauthorized/forbidden và unbounded paging đều có negative case; không trả storage secret/path ngoài DTO.
- Trạng thái: PARTIAL — local test pass; cần xác nhận permission seed và staging admin smoke.
- Rollback: rollback application commit.
- Task kế tiếp: MEDIA-016.
