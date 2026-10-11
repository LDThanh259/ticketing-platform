# MEDIA-002 — Tạo yêu cầu upload có URL

- Commit base: `f5a6169` (`develop`), commit head: `97c7030`.
- Thay đổi: dùng guard xác thực/metadata/ownership của MediaService cho upload intent; không tạo asset nếu request chưa hợp lệ.
- Migration/SQL: không có.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 80 passed at final head `9bfdc2d`.
- Security: anonymous request, content type/size sai và filename dạng path bị từ chối; token presigned không được ghi log. Local signed URL vẫn kiểm tra owner, method, purpose và expiry.
- Trạng thái: PARTIAL — chưa có MinIO thật/staging evidence; cần chạy upload URL + confirm trên MinIO với credentials runtime.
- Rollback: rollback application commit, không xóa object/bucket dùng chung.
- Task kế tiếp: MEDIA-003.
