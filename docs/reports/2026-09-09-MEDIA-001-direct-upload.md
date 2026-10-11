# MEDIA-001 — Upload trực tiếp

- Commit base: `f02301c` (`develop`), commit head: `f5a6169`.
- Thay đổi: `MediaService.cs`; bổ sung xác thực phiên, validate metadata/file name, ownership policy dùng chung và xóa object đã ghi khi MIME sniff mismatch; controller giữ auth ở service boundary để tương thích host chưa đăng ký authorization middleware.
- Migration/SQL: không có.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 80 passed at final head `9bfdc2d`.
- Security: request chưa xác thực bị từ chối; owner mismatch bị từ chối khi asset có owner; filename/path traversal và content-type mismatch bị từ chối; không log path/secret.
- Risk: chưa có runtime staging/MinIO trong task này; parity MinIO và PostgreSQL vẫn là gate Phase 3.
- Rollback: rollback application commit, giữ metadata/object; không xóa bucket/path dùng chung.
- Task kế tiếp: MEDIA-002.
