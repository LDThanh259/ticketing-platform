# Tuần 1 — Ma trận `mục báo cáo → nguồn`

Mỗi mục của báo cáo phải truy được về nguồn trong repo. Cột **Trạng thái**:

- ✅ **Đủ** — có tài liệu SSOT hoặc source cụ thể, viết được ngay.
- 🟡 **Cần kiểm chứng** — có tài liệu nhưng phải đối chiếu source, hoặc tài liệu có cảnh báo lỗi thời.
- 🔴 **Thiếu** — repo chưa có, phải đo/chạy bổ sung hoặc sinh viên cung cấp.

## A. Thứ tự ưu tiên nguồn

| Tầng | Nguồn | Dùng cho |
|---|---|---|
| 1 | `production/` — source, config, test | Chốt mọi khẳng định kỹ thuật |
| 2 | `docs/00-tong-quan/` — SSOT kiến trúc, schema, model | Mô tả tổng thể, danh mục |
| 3 | `docs/module-*/` — 01 nghiệp vụ, 02 kỹ thuật, 03 triển khai | Chi tiết từng module |
| 4 | `docs/diagrams/` — usecase, sequence, class | Hình minh họa |
| 5 | `docs/reports/`, `docs/reviews/` — bằng chứng | Số liệu kiểm thử, trạng thái |
| 6 | `docs/product/`, `docs/requirements/` — phạm vi, NFR | Yêu cầu, mục tiêu |

**Cảnh báo:** nhiều file trong `docs/00-tong-quan/` và `docs/module-*/` mang snapshot cũ (mốc 2026-09). Khi mâu thuẫn với source, ưu tiên source. Xem `docs/00-tong-quan/kien-truc-tong-the.md:7-9`.

## B. Ma trận chi tiết

### Tiền đề

| Mục | Nội dung cần | Nguồn | Trạng thái |
|---|---|---|---|
| Trang bìa | Thông tin trường, khoa, sinh viên, GVHD | Sinh viên / khoa | 🔴 |
| Nhận xét GVHD | Bản nhận xét có chữ ký | Giảng viên | 🔴 |
| Nhận xét phản biện | Bản nhận xét có chữ ký | Giảng viên phản biện | 🔴 |
| Tóm tắt | Tóm tắt 1 trang + từ khóa | Tổng hợp từ `docs/product/mvp-scope.md`, `kien-truc-tong-the.md` | ✅ |
| Nhiệm vụ ĐATN | Mẫu trường cấp | Khoa | 🔴 |
| Lời nói đầu | Dẫn nhập, cảm ơn | Sinh viên viết | 🟡 |
| Cam đoan | Mẫu trường | Khoa | 🔴 |
| Mục lục | Field tự sinh | Word | ✅ |

### Chương I — Mở đầu

| Mục | Nội dung cần | Nguồn | Trạng thái |
|---|---|---|---|
| 1.1 Lý do chọn đề tài | Bối cảnh, vấn đề của bán vé thủ công | `docs/product/mvp-scope.md:16-26`, `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` | ✅ |
| 1.2.1 Mục tiêu tổng quát | Mục tiêu tổng quát | `docs/product/mvp-scope.md:18-26` | ✅ |
| 1.2.2 Mục tiêu cụ thể | 5 mục tiêu cụ thể, gắn với module | `docs/00-tong-quan/kien-truc-tong-the.md:68-80` (bảng module) | ✅ |
| 1.3 Đối tượng, phạm vi | Phạm vi MVP + ngoài phạm vi | `docs/product/mvp-scope.md:68-172` | ✅ |
| 1.4 Phương pháp nghiên cứu | Quy trình RUP/iterative, công cụ | `docs/00-tong-quan/doi-chieu-bao-cao-cu.md`, `docs/reports/` | 🟡 |
| 1.5 Bố cục báo cáo | Mô tả 3 chương | Tự viết | ✅ |

### Chương II — Cơ sở lý thuyết và phân tích yêu cầu

| Mục | Nội dung cần | Nguồn | Trạng thái |
|---|---|---|---|
| 2.1.1 Khái niệm, mô hình hoạt động | Định nghĩa, 4 giai đoạn | `docs/product/mvp-scope.md:174-202` (3 luồng chính) | ✅ |
| 2.1.2 Các thành phần chính | 7 nhóm thành phần | `kien-truc-tong-the.md:66-80`, `docs/00-tong-quan/danh-muc-model.md` | ✅ |
| 2.2.1 Backend | ASP.NET Core, 10 module, outbox/inbox | `production/backend/src/Modules/`, ADR-009, ADR-010, ADR-012 | ✅ |
| 2.2.2 Frontend | React 18, Vite 5, TS, Router 6, Tailwind 3, Konva, SignalR | `production/frontend/package.json`, ADR-008 | ✅ |
| 2.2.3 Hạ tầng | Docker Compose, PostgreSQL 16, RabbitMQ, Redis, MinIO, OTel | `production/docker-compose.yml`, `docs/docker-local-development.md` | ✅ |
| 2.3 Yêu cầu chức năng | Danh sách use case + actor | `docs/diagrams/usecase/README.md`, `TRACEABILITY.md`, `ENDPOINT-COVERAGE.csv`, `docs/use_case.md` | ✅ |
| 2.4 Yêu cầu phi chức năng | Bảng NFR có metric | `docs/requirements/non-functional.md` | ✅ |
| 2.5 Mô hình nghiệp vụ | 5 đối tượng chính, vòng đời state | `docs/00-tong-quan/danh-muc-model.md`, `schema-du-lieu-production.md`, `docs/product/mvp-scope.md:204-212` | ✅ |
| 2.6 Kết luận chương II | Tổng hợp | Tự viết | ✅ |

### Chương III — Thiết kế và triển khai

| Mục | Nội dung cần | Nguồn | Trạng thái |
|---|---|---|---|
| 3.1.1 Kiến trúc modular monolith | Lý do chọn, ranh giới module | `docs/adr/010-backend-modular-monolith.md`, `kien-truc-tong-the.md:19-25` | ✅ |
| 3.1.2 Sơ đồ thành phần | Hình kiến trúc tổng thể | `docs/diagrams/class/class-11-api.drawio`, `class-15-frontend.drawio`, `class-16-android.drawio`, `uc-full-he-thong.drawio` | 🟡 (chưa có PNG class) |
| 3.1.3 Luồng xử lý đặt vé | 7 bước từ hold → check-in | `kien-truc-tong-the.md:84-90`, `docs/diagrams/sequence/by-usecase/seq-UC11-*.drawio` | ✅ |
| 3.2.1 Mô hình dữ liệu tổng thể | ERD, 11 DbContext | `docs/00-tong-quan/schema-du-lieu-production.md`, `kien-truc-tong-the.md:92-98` | ✅ |
| 3.2.2 Các bảng chính | Nhóm bảng, khóa, ràng buộc | `docs/00-tong-quan/schema-du-lieu-production.md`, `danh-muc-model.md` | ✅ |
| 3.2.3 Ràng buộc toàn vẹn | Unique/check/FK | `docs/adr/003-relational-source-of-truth.md`, `004-inventory-locking.md`, `012-...database-separation.md` | ✅ |
| 3.3 Thiết kế API | REST, versioning, error, idempotency | `docs/api/openapi.yaml`, `docs/diagrams/usecase/ENDPOINT-COVERAGE.csv`, `docs/module-*/02-ky-thuat.md` | 🟡 (OpenAPI mới 71 path / 231 route) |
| 3.4 Thiết kế giao diện | Danh mục màn hình + ảnh | `production/frontend/src/routes.ts`, `production/frontend/src/**` | 🔴 (thiếu ảnh chụp) |
| 3.5 Bảo mật | OIDC, BFF, RBAC, MFA, CSRF, rate limit, audit, QR | `docs/security/authentication-authorization.md`, `threat-model.md`, `docs/adr/002-bff-authentication.md`, `011-aspnet-identity-openiddict-auth-contract.md` | ✅ |
| 3.6 Kiểm thử và đánh giá | Mức test, số lượng, kết quả | `scripts/test.ps1`, `production/tests/README.md`, `docs/testing/test-strategy.md`, `docs/reports/` | 🔴 (thiếu số liệu chạy mới) |
| 3.7 Triển khai và vận hành | Docker, migration, CI/CD, monitor | `production/docker-compose.yml`, `docs/docker-local-development.md`, `docs/runbooks/`, `.github/workflows/ci.yml` | ✅ |

### Kết luận và phụ lục

| Mục | Nội dung cần | Nguồn | Trạng thái |
|---|---|---|---|
| Kết luận | Kết quả đạt được | Tổng hợp chương III | ✅ |
| Hạn chế | Giới hạn thực tế | `docs/reports/`, `docs/00-tong-quan/kien-truc-tong-the.md:100-106` | ✅ |
| Hướng phát triển | Phase 2 | `docs/product/mvp-scope.md:161-172` | ✅ |
| Tài liệu tham khảo | Trích dẫn chuẩn | Quy định trường | 🔴 |
| Phụ lục A. Danh mục API | Bảng endpoint thật | `ENDPOINT-COVERAGE.csv` (231 dòng), `openapi.yaml` | 🟡 |
| Phụ lục B. Cài đặt nhanh | Các bước chạy local | `docs/docker-local-development.md`, README các project | ✅ |
| Phụ lục C. Ảnh giao diện | 4 ảnh chụp | Sinh viên chụp | 🔴 |
| Phụ lục D. Nhật ký ĐATN | Tiến độ thực tế | `git log` + sinh viên | 🟡 |

## C. Tổng hợp độ phủ

| Trạng thái | Số mục | Ghi chú |
|---|---:|---|
| ✅ Đủ | 24 | Viết được ngay, cần dẫn nguồn |
| 🟡 Cần kiểm chứng | 7 | 3.1.2, 3.3, 1.4, Phụ lục A, Phụ lục D, 3.6, 2.5 |
| 🔴 Thiếu | 8 | Chủ yếu là thông tin cá nhân, ảnh, số liệu kiểm thử, quy định trường |

## D. Việc phải làm ở tuần 2

1. **Chốt phiên bản:** .NET 10, EF Core 10.0.13, Npgsql 10.0.3, React 18.3, Vite 5.4, Tailwind 3, Node (cần xác nhận).
2. **Chốt provider:** PayPal bật, VNPAY tắt — sửa mọi câu "VNPay/PayPal".
3. **Chốt cổng:** Docker 3000 (frontend) / 5000 (backend); dev 5173.
4. **Chốt số endpoint:** 231 route (ENDPOINT-COVERAGE.csv) vs 71 path (OpenAPI) — ghi rõ cả hai.
5. **Chốt trạng thái offline check-in:** có code, nhưng MVP scope xếp Phase 2.
6. **Chốt NFR:** dùng bảng p50/p95/p99, ghi rõ là target thiết kế chưa đo.