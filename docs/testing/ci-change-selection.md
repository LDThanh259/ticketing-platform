# CI theo phạm vi thay đổi

`pr.yml` nhận event pull request và chỉ gọi reusable workflow `ci.yml` một lần.
`ci.yml` trực tiếp nhận push main/master, manual và `workflow_call`; không đồng
thời tự nhận event PR. Các lần chạy dùng chung action `.github/actions/ci-changes`. `scripts/ci-changes.py` xuất `backend`, `frontend`
và `integration`; `integration` chỉ chọn stack tích hợp đầy đủ khi BE/shared
input thay đổi.

| Thay đổi | Build/test FE | Build/test BE, migration | Smoke và security |
| --- | --- | --- | --- |
| Chỉ `production/frontend/**`, có thể kèm report/design | Chạy | Bỏ qua | Container FE độc lập và scan image FE; không chạy stack hoặc scan BE |
| Chỉ test FE | Chạy | Bỏ qua | Cùng luồng FE độc lập |
| `production/backend/**`, `production/tests/**`, `production/Ticketing.sln` | Bỏ qua nếu không đổi FE | Chạy | Stack tích hợp, SBOM/filesystem scan và các image scan đầy đủ |
| `docs/api/**` | Chạy, gồm OpenAPI drift check | Chạy | Đầy đủ |
| Workflow/action/scripts, Compose, build config, đường dẫn chưa phân loại | Chạy | Chạy | Đầy đủ |
| Chỉ tài liệu ngoài `docs/api`, report hoặc `design/**` | Bỏ qua | Bỏ qua | Bỏ qua |
| Manual hoặc không xác định được lịch sử Git | Chạy | Chạy | Đầy đủ |

## Luồng chỉ đổi frontend

1. Chạy Vitest, lint, typecheck, OpenAPI drift check và npm audit đúng một lần.
   Không chạy `npm run build` ở job kiểm tra; Vite/tsc biên dịch một lần trong
   Dockerfile, cả luồng FE-only lẫn full integration.
2. `verify-frontend` build **chỉ image FE**, chạy một container Nginx, kiểm tra
   cache BuildKit GHA v2 (`scope=ticketing-frontend`, `mode=max`) giữa các lượt
   FE-only. Buildx dùng builder riêng; chỉ đưa các input fingerprint hợp lệ vào
   context, không mang `.env` local/test artifacts vào cache. Sau đó kiểm tra
   cấu hình Nginx, các file JS/CSS và SPA fallback ở bốn URL. Không khởi động
   PostgreSQL, Redis, RabbitMQ, API hay worker; không gọi `/api` hoặc `/health` BE.
3. Với push release, chuyển đúng image FE vừa smoke qua artifact, load và scan
   riêng image FE. Không build lại image khác sau khi kiểm thử.
4. Publish FE mới. Với API/worker/QR init, chỉ đọc manifest/config metadata trên
   registry bằng `docker buildx imagetools inspect`; không pull image layers,
   không chạy container, không scan, không build và không push lại BE.
5. Kiểm tra fingerprint/source/platform/baked SHA của metadata BE và ghi digest
   bất biến cùng SHA BE gốc vào release manifest. Không đổi nhãn BE sang SHA FE.

Luồng FE dùng helper `scripts/frontend-runtime.py` riêng để không làm thay đổi
`scripts/runtime-images.py` (file này là input fingerprint của mọi image). Lấy
metadata tag trước rồi kiểm tra config ở digest đã pin để tránh tag thay đổi
trong lúc đọc. Thiếu tag hoặc metadata sai sẽ báo lỗi yêu cầu chạy full CI
refresh; **không tự lùi về build BE** trong luồng FE-only. PR chỉ build/smoke FE
local, không cần quyền GHCR; publish mới đọc metadata BE.

Security toàn repo (Syft/SBOM, Trivy filesystem) và ba image scan BE được bỏ qua
khi chỉ đổi FE. Npm audit và image scan FE vẫn giữ. PR không publish; image scan
trong job publish chạy trên release push như workflow hiện có.

## So sánh Git và điều kiện job

- PR: so sánh merge-base của base/head với head. Push: so sánh đầy đủ
  `before..after`, bao gồm mọi commit, không chỉ commit cuối.
- Không dùng API danh sách file có giới hạn phân trang. Xét đủ cả diff lớn hơn
  300 file. Tắt rename detection để xét cả đường dẫn cũ và mới.
- Xóa hoặc chuyển file BE sang docs/FE vẫn kích hoạt BE. Thiếu lịch sử, branch
  mới, event không hỗ trợ hoặc không xác định được diff thì chạy đầy đủ.
- Phân loại theo toàn bộ diff của lần chạy. Nhánh có thêm workflow/tooling so
  với base sẽ chạy đầy đủ; lần đưa chính cơ chế CI này lên cũng chạy đầy đủ.
- Publish chấp nhận một trong hai đường: full integration thành công hoặc FE
  checks + FE standalone smoke thành công. Job được chọn lỗi/hủy/bất ngờ skip
  sẽ chặn publish; các job BE được chủ động bỏ qua không chặn luồng FE.
- `Lightweight smoke checks` trong workflow dùng chung tổng hợp kết quả các job
  được chọn; không chạy lại test. Vì PR chuyển sang reusable workflow, tên check
  đầy đủ trên GitHub có thể có tiền tố `Checks /`; nếu branch protection đang
  ghim tên check cũ, cần chọn tên check từ lần chạy mới. Không tự đổi ruleset.
- Deploy vẫn cần publish thành công, main/master, biến bật production và các
  điều kiện/approval hiện có. Đợt sửa CI này không thực thi deploy hoặc push.

## Cache và hủy lượt kiểm tra cũ

- PR mới/commit mới trên cùng PR dùng cùng concurrency group và hủy lượt cũ.
- Push release/manual dùng `run_id` riêng và `cancel-in-progress=false` theo
  điều kiện; không hủy publish/deploy đang thực hiện. Hai job đó giữ khóa tuần tự.
- Cache Docker FE dùng GHA backend v2. Lần đầu hoặc cache miss vẫn build bình
  thường; npm-install layer và layer build không đổi được tái sử dụng ở lượt sau.
  Cache là tối ưu tốc độ, không thay thế test/audit hoặc kiểm tra provenance.
- GHA cache chỉ kiểm thử được đầu-cuối trên runner GitHub có runtime credentials.
  Local đã kiểm tra lệnh Buildx, chế độ cache và nội dung context; chưa đo cache
  hit/timing trên GitHub. Luồng full integration giữ cơ chế runtime image reuse
  hiện có; phần GHA layer cache mới áp dụng cho builder FE-only.

## Luồng đầy đủ và refresh

Khi BE hoặc hạ tầng dùng chung thay đổi, giữ các bộ test Windows/PostgreSQL,
migration, smoke toàn stack và security scans đầy đủ. `scripts/runtime-images.py`
vẫn chọn image theo fingerprint và giữ digest/SHA thực. Cache miss có thể build
component bị thiếu ở **luồng đầy đủ**. PR fork dùng image local như trước.
Manual `rebuild_images=true` refresh base/package cache và build mọi component.

## Xác minh local trước push

```powershell
python -m unittest discover -s scripts/tests -p test_ci_changes.py -v
python -m unittest discover -s scripts/tests -p test_ci_workflows.py -v
python -m unittest discover -s scripts/tests -p test_runtime_images.py -v
python -m unittest discover -s scripts/tests -p test_frontend_runtime.py -v
python -m unittest discover -s scripts/tests -p test_smoke_frontend.py -v
actionlint -shellcheck= -pyflakes= .github/workflows/ci.yml .github/workflows/pr.yml
```

Ngày 07/12/2026: 97 test policy đạt (15 Git/classifier, 15 workflow gates,
47 runtime images, 13 FE candidate/cache/metadata, 7 FE smoke); actionlint 1.7.12 và
YAML parsing đạt. Registry publish được mô phỏng trong unit tests, chưa push
image hoặc chạy GitHub Actions. Metadata format đã kiểm bằng Docker Buildx
thật và tài liệu [Docker](https://docs.docker.com/reference/cli/docker/buildx/imagetools/inspect/).

Đã build image FE thật local, save/load đúng archive, kiểm tra `nginx -t`,
2 asset local và 4 URL SPA fallback đạt; log container không có request BE.
Container kiểm tra đã được dọn. Không chạy stack BE.

Frontend đã qua typecheck/lint/build và 697 Vitest trong đợt Admin. Npm audit
không có lỗ hổng; sinh OpenAPI client ra file tạm khớp bản commit. Giữ nguyên
file `api.generated.ts` có thay đổi local.
