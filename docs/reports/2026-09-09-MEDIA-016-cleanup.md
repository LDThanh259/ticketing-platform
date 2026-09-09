# MEDIA-016 — Dọn phiên upload hết hạn

- Commit base: `52566b0`, commit head: `00ed693` (fake claim evidence finalized at `0ae5811`).
- Thay đổi: repository claim hết hạn bằng conditional `UPDATE ... WHERE Status=InProgress AND ExpiresAt<now`; worker chỉ abort storage sau claim, tránh hai replica dọn cùng session.
- Migration/SQL: không có; dùng schema hiện hữu và EF `ExecuteUpdate`. Empty DB/upgrade path không đổi.
- Test evidence: `dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false` — 80 passed at final head `9bfdc2d`.
- Trạng thái: PARTIAL — race được khóa ở DB path nhưng chưa có PostgreSQL multi-replica/staging evidence; MinIO cleanup cần chạy thật.
- Rollback: rollback application commit; session đã claim vẫn `Expired`, parts còn lại có thể dọn thủ công theo `UploadId` an toàn.
- Task kế tiếp: regression MEDIA-007/008 và staging gate.
