# MEDIA-010 — Gửi một phần upload

- Commit base: `8bd96b5`, commit head: ghi sau khi commit.
- Thay đổi: part upload phải thuộc owner của session, session còn `InProgress`/chưa hết hạn, part nằm trong range và content-length hợp lệ; retry cùng part thay metadata cũ.
- Migration/SQL: không có; unique part index được dùng để bảo vệ duplicate.
- Test evidence: Media test project — 76 passed.
- Trạng thái: PARTIAL — chưa có MinIO/PostgreSQL/staging evidence.
- Rollback: rollback application commit; không xóa bucket dùng chung.
- Task kế tiếp: MEDIA-011.
