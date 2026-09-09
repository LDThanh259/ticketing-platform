# Media Phase 3 — Integration runtime evidence

- Commit base: `01bb1234c40bf2e901b917df7861813772696487` (`develop`).
- Commit head: ghi sau khi commit thay đổi compose, smoke và report này.
- Branch: `media-integration-compose`.

## Thay đổi

- `infra/docker/docker-compose.integration.yml`: bật Development, thêm backend healthcheck, gate frontend, và one-shot `minio-init` tạo bucket `ticketing-media`.
- `scripts/smoke.mjs`: đọc đúng API envelope, kiểm tra endpoint admin media hiện có, gửi CSRF header khi logout, và chấp nhận mã unauthorized numeric `1002`.

## Runtime evidence

Lệnh chạy:

```powershell
docker compose -f infra/docker/docker-compose.integration.yml up -d --build
docker compose -f infra/docker/docker-compose.integration.yml ps -a
$env:SMOKE_RELEASE_ID='media-integration-compose'; node scripts/smoke.mjs
$env:MSBUILDDISABLENODEREUSE='1'; dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-restore -m:1 -nodeReuse:false
```

Kết quả:

- postgres, rabbitmq, minio: `Up (healthy)`;
- minio-init: `Exited (0)`;
- backend: `Up (healthy)`; frontend: `Up`;
- MinIO bucket `ticketing-media`: tồn tại;
- smoke: `[smoke] PASS`;
- Media tests: `80 passed, 0 failed`;
- Backend log xác nhận `EF migrations applied` và kết nối RabbitMQ thành công.

## Giới hạn / rủi ro

- Smoke chưa thực hiện authenticated end-to-end upload/chunk/confirm/download trên MinIO vì cần user/token fixture staging.
- DataProtection key ring chưa persist ngoài container; production cần volume hoặc secret-backed key ring.
- Đây là evidence integration local, chưa thay thế staging evidence và không đủ để đánh dấu toàn bộ Phase 3 hoàn thành.

## Rollback

- Revert commit compose/smoke/report rồi chạy lại compose.
- `docker compose -f infra/docker/docker-compose.integration.yml down` dừng stack và giữ volume; chỉ dùng `down -v` khi chủ động xóa dữ liệu integration.

## Task kế tiếp

Chuẩn bị user/token fixture và chạy authenticated Media lifecycle trên MinIO/PostgreSQL staging; sau đó cập nhật report từng MEDIA task và chỉ đóng Phase 3 khi acceptance gate đầy đủ.
