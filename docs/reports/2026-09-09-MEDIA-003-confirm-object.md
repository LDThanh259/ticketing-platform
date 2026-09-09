# MEDIA-003 — Xác nhận object đã upload

- Commit base: `97c7030` (`develop`), commit head: `90a1f13`.
- Thay đổi: confirm yêu cầu authenticated owner, kiểm tra kích thước object và sniff MIME; mismatch chuyển asset sang `Failed` và không công bố.
- Migration/SQL: không có.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 73 passed.
- Trạng thái: PARTIAL — local/fake storage pass; chưa có MinIO/PostgreSQL/staging evidence.
- Rollback: rollback application commit; giữ metadata/object để đối soát.
- Task kế tiếp: MEDIA-004.
