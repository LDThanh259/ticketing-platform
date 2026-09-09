# Media Phase 3 — Integration runtime evidence

- Commit base: `01bb1234c40bf2e901b917df7861813772696487` (`develop`).
- Commit head: ghi sau khi commit các fix auth/runtime lần này.
- Branch: `media-integration-compose`.

## Thay đổi

- `infra/docker/docker-compose.integration.yml`: bật Development, thêm backend healthcheck, gate frontend, và one-shot `minio-init` tạo bucket `ticketing-media`.
- `infra/docker/docker-compose.integration.yml`: đặt issuer local đúng `localhost:8080`, frontend integration tại `localhost:5173`, và mount thư mục temp chunk writable cho container non-root.
- `production/frontend/nginx.conf`: giữ port trong `Host` cho auth callback và cho phép request large-upload tối đa 100 MiB.
- `production/backend/src/Ticketing.Api/Program.cs`: seed các OpenIddict scopes `openid`, `profile`, `email`, `ticketing-api` idempotently.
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

Authenticated Media lifecycle trên MinIO/PostgreSQL:

- register → confirm email qua token lấy từ outbox PostgreSQL → password login → OIDC authorization-code/PKCE callback → `ticketing_session` thật;
- direct PNG upload: `200`, asset `Ready`, `StorageProvider=MinIO`, download `200`;
- chunked PDF: init `104857601` bytes → `13` parts; upload đủ parts; resume list trả `13`; complete thành công; MinIO object đúng `104857601` bytes;
- authenticated download chunked object: `200`, `104857601` bytes;
- authenticated delete: `200`, PostgreSQL status `Deleted`.

## Giới hạn / rủi ro

- Physical object sau delete vẫn còn trong MinIO theo chủ ý soft-delete/outbox cleanup; cần worker/consumer cleanup vật lý để đóng retention gate.
- Chưa có ownership cross-user, expired presigned URL và staging evidence; các case này vẫn cần fixture/user thứ hai và runtime TTL test.
- DataProtection key ring chưa persist ngoài container; production cần volume hoặc secret-backed key ring.
- Đây là evidence integration local, chưa thay thế staging evidence và không đủ để đánh dấu toàn bộ Phase 3 hoàn thành.

## Rollback

- Revert commit compose/smoke/report rồi chạy lại compose.
- `docker compose -f infra/docker/docker-compose.integration.yml down` dừng stack và giữ volume; chỉ dùng `down -v` khi chủ động xóa dữ liệu integration.

## Task kế tiếp

Chuẩn bị user/token fixture và chạy authenticated Media lifecycle trên MinIO/PostgreSQL staging; sau đó cập nhật report từng MEDIA task và chỉ đóng Phase 3 khi acceptance gate đầy đủ.
