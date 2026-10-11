# MEDIA-003 — Xác nhận object đã upload

- Commit base: `97c7030` (`develop`), commit head: `d3f283b`.
- Thay đổi: confirm yêu cầu authenticated owner, kiểm tra kích thước object và sniff MIME; mismatch chuyển asset sang `Failed` và không công bố.
- Migration/SQL: không có.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — local/fake storage pass; chưa có MinIO/PostgreSQL/staging evidence.
- Rollback: rollback application commit; giữ metadata/object để đối soát.
- Task kế tiếp: MEDIA-004.
