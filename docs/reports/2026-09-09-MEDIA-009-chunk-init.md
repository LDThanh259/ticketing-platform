# MEDIA-009 — Khởi tạo upload chia phần

- Commit base: `76b64d0`, commit head: `8bd96b5` (multipart URL correction finalized at `9bfdc2d`).
- Thay đổi: authenticated owner guard được áp dụng cho session; session metadata được dùng làm scope cho các thao tác multipart.
- Migration/SQL: không có; unique `(UploadSessionId, PartNumber)` đã tồn tại.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — local/fake pass, chưa có MinIO/PostgreSQL/staging evidence.
- Rollback: rollback application commit, abort upload sessions đang dở trước khi dọn object.
- Task kế tiếp: MEDIA-010.
