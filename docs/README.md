# Tài liệu hệ thống — nguồn tin cậy chính thức

Ngày cập nhật: 2026-09-06. Phạm vi audit: mã nguồn trong `production/`.

## Nguồn tin cậy chính thức

Mọi mô tả hiện trạng, trạng thái triển khai, contract, rủi ro và việc cần làm phải bắt đầu từ hai lớp sau:

1. [`docs/00-tong-quan/`](00-tong-quan/kien-truc-tong-the.md): kiến trúc production, báo cáo tổng hợp 184 chức năng, schema dữ liệu, danh mục model nghiệp vụ, quy ước chung, kiểm kê source, đối chiếu lịch sử và runbook vận hành.
2. [`docs/module-<ten-module>/`](00-tong-quan/kien-truc-tong-the.md#kiểm-kê-module): mỗi module có ba tài liệu:
   - `01-nghiep-vu.md`: BRD, actor, pre-condition, main/exception flow, rule, input/output và đối chiếu source.
   - `02-ky-thuat.md`: endpoint/schema/JSON mẫu/mã lỗi, chữ ký hàm, luồng xử lý, dependency, auth, transaction, hiệu năng và todo.
   - `03-trien-khai.md`: runtime, env mẫu, build, migration, local/staging/production, smoke, CI/CD, rollback và go-live gate.
   - `module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md`: kế hoạch thay Keycloak bằng ASP.NET Core Identity + OpenIddict, custom registration/login/MFA UI, data migration, cutover và rollback.
   - `module-identity/05-migration-work-packages.md`: backlog `IDENTITY-MIG-*` có dependency, file ownership, acceptance và Definition of Done để giao từng agent.
   - `module-identity/06-migration-deployment-runbook.md`: runbook build, migration, canary, cutover, rollback và decommission.
   - `module-identity/07-migration-agent-prompts-and-handoff.md`: prompt chuẩn, mẫu báo cáo và checklist review cho từng agent.

Các feature có nhãn **CHƯA TRIỂN KHAI** hoặc **TRIỂN KHAI DỞ DANG/THIẾU SÓT** không được xem là production-ready. Tài liệu không có bằng chứng runtime mới nhất cũng không được suy diễn thành “đã triển khai đầy đủ”.

## Cách đọc bàn giao

- Bắt đầu tại [kiến trúc tổng thể](00-tong-quan/kien-truc-tong-the.md).
- Tra cứu trạng thái theo ID tại [báo cáo rà soát tổng hợp](00-tong-quan/bao-cao-ra-soat-tong-hop.md).
- Giao việc theo [184 work package](00-tong-quan/goi-viec.md).
- Theo dõi thứ tự triển khai toàn project tại [kế hoạch triển khai](00-tong-quan/ke-hoach-trien-khai-toan-project.md); MEDIA-007/008 là mốc lập kế hoạch hiện tại.
- Xem cột/fk/index của model snapshot tại [schema dữ liệu production](00-tong-quan/schema-du-lieu-production.md).
- Xem danh mục model nghiệp vụ, chức năng chính và nơi enforce tại [danh mục model](00-tong-quan/danh-muc-model.md).
- Khi cần biết vì sao kết luận thay đổi, đọc [đối chiếu báo cáo cũ](00-tong-quan/doi-chieu-bao-cao-cu.md).
- Quy trình phát hành chung nằm ở [runbook vận hành](00-tong-quan/van-hanh-chung.md).

## Tài liệu tham chiếu còn hiệu lực

Các tài liệu sau không phải SSOT hiện trạng, nhưng vẫn giữ làm yêu cầu hoặc bằng chứng bổ trợ:

- [ADR](adr/README.md), [security](security/authentication-authorization.md), [threat model](security/threat-model.md), [test strategy](testing/test-strategy.md), [NFR](requirements/non-functional.md).
- [MVP scope](product/mvp-scope.md), [decision backlog](product/decision-backlog.md), [use cases](use_case.md).
- [observability](operations/observability.md) và [OpenAPI machine-readable](api/openapi.yaml). OpenAPI vẫn ở vị trí cũ vì script `generate:api` của frontend đang tham chiếu đường dẫn này; phải đối chiếu nó với contract trong module trước khi dùng.
- [Docker local development](docker-local-development.md) — cách chạy toàn bộ stack bằng `production/docker-compose.yml` (URL, credential local, xử lý lỗi).

## Tài liệu đã archive

Các thiết kế/kế hoạch cũ đã bị thay thế được lưu tại [`docs/archive/`](archive/README.md). Mỗi file archive có ngày archive và lý do thay thế. Không dùng chúng làm đặc tả triển khai mới; giữ lại để truy vết quyết định, test và ý định ban đầu.

## Phạm vi không thuộc SSOT production

PoC, spike, demo và tài liệu ngoài `production/` không chứng minh khả năng chống overbooking, thanh toán thật, HA, bảo mật hoặc tải cao. Các kết luận về code trong bộ SSOT chỉ áp dụng cho snapshot production được ghi ở đầu tài liệu tương ứng.
