# Kế hoạch xử lý sau rà soát tiếp quản — 2026-10-21

Baseline: `382ea5c43c7d0bf0aa4a9964627d2cc8810b7552`. Phát hiện từ audit tĩnh; chưa phải kết quả tái hiện runtime. Kế hoạch này chỉ giao việc, không xác nhận các lỗi đã sửa. Ngoại lệ: FIX-008 là cập nhật tài liệu trong đợt bàn giao này, cần kiểm tra diff riêng.

## Cách dùng

- [Prompt sửa từng mục](2026-10-21-fix-agent-prompts.md): dùng một prompt/một thay đổi có thể review.
- [Prompt xác minh vòng 2](2026-10-21-verification-prompts.md): tạo bằng chứng độc lập, không suy pass từ việc có code/test.
- [Câu hỏi owner và hạn trả lời](2026-10-21-owner-questions.md): bản nháp, chưa gửi; chưa có người nhận việc hoặc deadline được cam kết.
- Mọi ngày giờ bên dưới là **đề xuất**, theo Asia/Bangkok (UTC+07:00). Owner xác nhận người chịu trách nhiệm, lịch release và ngoại lệ.

## Thứ tự và gói việc

| ID | Mức | Vấn đề / nguồn bằng chứng | Vai trò nhận việc đề xuất | Đầu ra và điều kiện đóng | Mốc đề xuất |
|---|---|---|---|---|---|
| FIX-001 | P1 đầu tiên | Allocation unique toàn cục theo inventory unit; expiry chỉ đổi status. [Model](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs), [migration](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/Migrations/20261001155110_AddOrderItemSeatAllocation.cs), [worker](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Workers/OrderExpiryWorker.cs) | Backend Booking + QA database | Tái hiện PostgreSQL đỏ trước sửa; mua lại cùng ghế sau expiry thành công; giữ lịch sử và chống bán trùng; migration forward + rehearsal có dữ liệu | Tái hiện 22/10; candidate 23/10/2026 |
| FIX-002 | P1 thứ hai | Compose cấp PrivateKeyFile, guard đòi PrivateKeyPem. [Compose](../../production/docker-compose.yml), [guard](../../production/backend/src/Ticketing.Api/Program.cs), [loader](../../production/backend/src/Modules/Ticketing.Ticketing/Application/Qr/QrKeyRing.cs) | Backend Security + DevOps | File-only/PEM-only hợp lệ qua guard; khóa thiếu/hỏng fail closed; boot/migrate production bằng config đầy đủ đã xác minh | Candidate 26/10/2026 |
| FIX-003 | P1 thứ ba | Deadline runtime trong [ADR-009](../adr/009-backend-stack.md); target hiện tại ở [API project](../../production/backend/src/Ticketing.Api/Ticketing.Api.csproj), [Dockerfile](../../production/backend/Dockerfile), [CI](../../.github/workflows/ci.yml) | Backend platform + DevOps | Nâng runtime được hỗ trợ; production target .NET 10 LTS được đề xuất; build/test/container/migration/auth regression; runbook rollout/rollback | Compatibility 23/10; candidate 30/10; staging 03/11; production 06/11/2026, trước 10/11 |
| FIX-004 | P2 | FE test script tồn tại nhưng workflow thiếu bước chạy. [Manifest](../../production/frontend/package.json), [CI](../../.github/workflows/ci.yml), [PR](../../.github/workflows/pr.yml) | Frontend + CI | Test Vitest là gate trước merge/publish; một assertion lỗi làm job fail | 27/10/2026 |
| FIX-005 | P2 | k6 thiếu fee-policy version; route payment mặc định VNPAY có thể bị tắt. [k6](../../production/load-tests/inventory-holds.k6.js), [contract](../../production/backend/src/Modules/Ticketing.Booking/Api/BookingContracts.cs) | Backend performance + QA | Lấy quote hiện tại, truyền đúng price/currency/version; dùng PayPal sandbox cho bounded E2E smoke, provider stub cho tải; VNPAY deferred do chưa có sandbox | 28/10/2026; phụ thuộc FIX-001, không phụ thuộc Q2 để test sandbox |
| FIX-006 | P2 | Script verify dùng project path cũ; rehearsal khác upstream Nginx. [verify](../../scripts/verify.ps1), [rehearsal](../../scripts/rehearse-rollback.ps1), [Nginx](../../production/frontend/nginx.conf) | DevOps | Chạy được từ root/working directory khác; lỗi native command không bị bỏ qua; rehearsal baseline → candidate → rollback → roll-forward thực sự pass | 28/10/2026; phụ thuộc FIX-002 |
| FIX-007 | P2 | Transcode gọi ffmpeg; runtime Dockerfile chưa thể hiện cấp ffmpeg. [service](../../production/backend/src/Modules/Ticketing.Media/Infrastructure/Workers/MediaTranscodeService.cs), [image](../../production/backend/Dockerfile) | Media + DevOps | Xác minh image trước; video sample tạo MP4/thumbnail trong image, timeout/error có retry/DLQ; non-root vẫn hoạt động | 29/10/2026 |
| FIX-008 | P2 | Tài liệu tổng quan, FE README và test README lệch code | Maintainer tài liệu | Cập nhật ba tài liệu, link source, bỏ nhận định module trống/test scaffold/Keycloak login mặc định; ghi giới hạn evidence | Đã cập nhật tài liệu trong đợt này; runtime chưa xác minh |
| FIX-009 | P2 | Product chốt VNPAY/VND nhưng registration mặc định PayPal. [Decision backlog](../product/decision-backlog.md), [registration](../../production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs), [currency](../../production/backend/src/Modules/Ticketing.Payment/Infrastructure/PayPalAdapter.cs) | Payment + QA; Product/Finance cho quyết định dài hạn | Ưu tiên xác minh PayPal bằng sandbox/currency được hỗ trợ; giữ policy VNPAY/VND hiện hành, không đổi default hay mở go-live. VNPAY sandbox acceptance tạm hoãn đến khi có sandbox | PayPal sandbox candidate 29/10/2026; Q2 tiếp tục mở cho policy dài hạn |
| FIX-010 | P3 | File lớn, template/legacy và package root cần kiểm chứng sử dụng trước dọn | Maintainer backend/frontend | Chỉ xóa/tách phần có bằng chứng an toàn; giữ API, behavior, bundle semantics; không rewrite kiến trúc | Sau P1, review phạm vi 02/11/2026 |

Các mục P2/P3 không được trì hoãn deadline FIX-003. Có thể chuẩn bị compatibility runtime trong khi P1 nghiệp vụ được sửa, nhưng tránh để nhiều agent đồng thời sửa Program.cs/workflow; tích hợp từng diff và chạy lại gate trên commit hợp nhất. Không tự tạo agent hay dispatch công việc chỉ từ tài liệu này.

## Ưu tiên payment tạm thời

Theo cập nhật ngày 21/10/2026, PayPal sandbox có đủ môi trường để kiểm thử nên được ưu tiên trong FIX-005/FIX-009. VNPAY tạm ngưng các bước cần môi trường provider cho tới khi có sandbox; không gọi live. Đây là ưu tiên thực hiện/remediation, không sửa quyết định sản phẩm PD-002/PD-003 (VNPAY/VND), default provider, currency hay điều kiện go-live. Q2 vẫn cần câu trả lời cho policy lâu dài nhưng không chặn bounded PayPal sandbox tests. Sandbox evidence không thay cho staging/production gates.

## Hàng rào riêng cho FIX-001

Không mặc định xóa allocation trong expiry worker: allocation còn là snapshot lịch sử cho Ticketing. Phải phân biệt **ghi nhận ghế của order cũ** và **quyền sở hữu inventory hiện tại**. Tái hiện trước, sau đó chọn thay đổi nhỏ nhất giữ invariant hiện hữu.

Không sửa migration lịch sử. Nếu cần thay unique index, tạo migration mới, kiểm tra nâng cấp trên dữ liệu cũ và giữ unique `(OrderItemId, TicketOrdinal)` cùng hàng rào inventory/ticket thích hợp. Xác minh late payment của order cũ không lấy lại ghế đã cấp cho order mới. [Issuer](../../production/backend/src/Modules/Ticketing.Ticketing/Application/TicketIssuer.cs), [settlement](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs).

## Bằng chứng bắt buộc khi đóng việc

1. Commit trước/sau, phạm vi diff, đường dẫn và dòng nguồn của kết luận.
2. Lệnh thực tế, working directory, tool/image versions, exit code, số pass/fail/skip; không tính skipped là passed.
3. Test regression đỏ trên baseline và xanh sau sửa khi áp dụng; DB name đã ẩn thông tin nhạy cảm, schema/migration state, invariant sau test.
4. Với migration: clean DB + upgrade có dữ liệu, SQL và lock review, không mất lịch sử; rollback binary hoặc roll-forward có căn cứ.
5. Không đưa credential, QR raw, token, buyer PII hoặc provider response thô vào repo/log bàn giao. Ghi tên biến và trạng thái cấu hình.
6. Không ghi production-ready khi chỉ có unit test hoặc health check. Production rollout do owner/Ops quyết định trên bằng chứng staging.

Backend tests phải qua [scripts/test.ps1](../../scripts/test.ps1), mỗi suite một process; không tự viết reflection runner.

## Deadline .NET: nguồn và đích đề xuất

Đối chiếu ngày 21/10/2026 với [chính sách hỗ trợ chính thức Microsoft](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core): .NET 9 kết thúc hỗ trợ 10/11/2026; .NET 10 là LTS. Chọn .NET 10 LTS làm đích đề xuất, kiểm tra patch/package compatibility tại thời điểm triển khai. Không hạ xuống .NET 8 để né nâng cấp dài hạn. Mốc production 06/11 là lịch đề xuất có khoảng dự phòng, chưa phải cam kết owner.

## Trạng thái vòng xác minh

| Gói | Trạng thái trong đợt lập kế hoạch | Điều kiện tiếp theo |
|---|---|---|
| VERIFY-01 build/test | Chưa chạy runtime | Môi trường test cách ly + đầy đủ dependencies |
| VERIFY-02 P1 regression | Chưa tái hiện bằng test trong đợt này | PostgreSQL riêng, production-like config tổng hợp |
| VERIFY-03 CVE | Chưa audit dependency; chỉ đối chiếu lifecycle .NET | Package inventory/transitive + advisory hiện hành |
| VERIFY-04 Git secrets | Chưa quét lịch sử | Xác định completeness refs/repo con; công cụ redaction |
| VERIFY-05 PayPal sandbox E2E | Ưu tiên thực hiện; owner xác nhận có sandbox, chưa có kết quả mới trong kế hoạch này | Xác minh config thực tế; test số lượng hữu hạn create/approve/capture/webhook/refund; VNPAY DEFERRED vì thiếu sandbox |

