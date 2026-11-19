# Rà soát nghiệp vụ và kỹ thuật MVP — Ticketing Platform

**Ngày rà soát:** 2026-11-19
**Mốc source:** `develop` / `ea39de2604b4a4dfd8caaa6e5863b7e3840af599`
**Phạm vi:** production/MVP trong `production/`, yêu cầu nghiệp vụ trong `docs/product/`, API/schema/test/CI hiện hành. Prototype, spike và tài liệu lịch sử chỉ dùng làm ngữ cảnh.
**Thay đổi sản phẩm:** không sửa source hoặc dữ liệu sản phẩm; chỉ thêm báo cáo này và [ma trận truy vết, backlog xử lý](2026-11-19-mvp-business-technical-traceability.md).

> **Cập nhật remediation cùng ngày:** các kết quả ban đầu dưới đây mô tả mốc rà soát trên `develop`; việc kiểm chứng lại sau thay đổi trên nhánh `mvp-readiness-remediation` được ghi tại mục [Recheck trên nhánh remediation](2026-11-19-mvp-business-technical-traceability.md#recheck-tren-nhanh-remediation). Đây là snapshot rà soát gốc, không phải số gate mới nhất.

## Kết luận

Luồng MVP chính đã có implementation đáng kể: organization/RBAC, event và map, giữ vé/đơn hàng, payment settlement, phát hành vé và check-in. Tại mốc rà soát gốc, repo **chưa đạt readiness để nghiệm thu MVP/pilot** do migration database mới và backend/frontend test gates đang đỏ; cũng chưa có bằng chứng PayPal sandbox E2E hoặc staging rehearsal. Recheck sau remediation đã xử lý migration và làm xanh các gate local; bằng chứng hosted CI, provider và môi trường triển khai vẫn còn mở như nêu dưới đây.

Đây là kết luận về repo và môi trường kiểm chứng hiện có, **không phải kết luận về trạng thái production**. Không truy cập production, không gọi provider thật, không chạy load/restore trên staging và không thay đổi dữ liệu ứng dụng. Toàn bộ PostgreSQL trong đợt kiểm chứng là container sandbox riêng `ticketing-audit-pg-ade1b9b7`, dùng dữ liệu tổng hợp.

## Mốc và nguồn căn cứ

- Khi hoàn tất, không có thay đổi tracked trong source sản phẩm; working tree chỉ còn hai tài liệu rà soát mới. JSON audit/test và file API sinh tạm đã được dọn.
- Ý định MVP lấy từ [mvp-scope.md](../product/mvp-scope.md) và [decision-backlog.md](../product/decision-backlog.md). Khi tài liệu lịch sử mâu thuẫn, ưu tiên quyết định MVP mới hơn và xác minh hành vi bằng source/test hiện tại.
- [API audit](../api-audit/README.md) mô tả tĩnh 11 module, 56 nhóm chức năng và 228 method/path; báo cáo đó không chứng minh cấu hình, dữ liệu hay trạng thái runtime của môi trường triển khai.
- Các lệnh chính: `dotnet build production/Ticketing.sln --configuration Release --no-restore`; `scripts/test.ps1`; `npm test`; `npm run lint`; `npm run typecheck`; `npm run build`; `dotnet list production/Ticketing.sln package --vulnerable --include-transitive`; sinh API types từ `docs/api/openapi.yaml` và so sánh sau khi chuẩn hóa newline.

## Kết quả kiểm chứng tại mốc rà soát gốc

| Gate | Kết quả trên mốc rà soát | Ý nghĩa |
|---|---|---|
| Backend build | Pass, không lỗi build; có cảnh báo dependency/analyzer | Source biên dịch được; không chứng minh migration/runtime ổn định. |
| Backend tests | **1.648 pass, 20 fail, 11 skip** | Gate toàn bộ chưa xanh. 13 lỗi Catalog tập trung vào fixture thiếu `identity.organizations`; 7 lỗi API gồm test/contract chưa khớp và một số lỗi cần phân loại thêm. Không coi mọi failure là lỗi runtime trước khi tái hiện từng test. Skip không tính là pass. |
| Migration từ DB rỗng | **Fail** tại `20261118100500_AlignUserAssignmentColumns`: `identity.user_permissions` không có `created_at`, nhưng migration tham chiếu `p.created_at` | Blocker bootstrap đã tái hiện trong PostgreSQL sandbox. CI có job migrate database mới, chạy lặp và chạy song song nên gate này cần xanh trước khi phát hành. |
| Frontend tests | **554 pass, 37 fail / 591 test**, lỗi ở `EventDetailBooking.test.tsx` (6), `CheckoutPage.test.tsx` (26), `MyEventsPage.test.tsx` (3), `NotificationConfigPage.test.tsx` (2) | Gate test đỏ; cần xác định lỗi nào là regression và lỗi nào là fixture/assertion lỗi thời. |
| Frontend lint | **50 lỗi**, tập trung vào `no-explicit-any`, React hook dependencies và một số rule khác ở checkout, create-event, map editor và orders | CI frontend không xanh dù có typecheck. |
| Frontend typecheck/build | Pass. Build có cảnh báo annotation của SignalR và bundle JS chính khoảng 1,37 MB trước gzip | Có thể build artifact; chưa đáp ứng toàn bộ CI. Cần xem xét chia bundle sau khi khắc phục gate bắt buộc. |
| API types drift | Generated types và file hiện có giống nhau sau chuẩn hóa CRLF/LF | Không thấy contract drift thực chất trong phép so sánh này. CI trên Linux chưa được chạy lại độc lập. |
| Dependency audit | npm snapshot: **6 high, 28 moderate** (34 mục trong dependency tree; direct có `react-router-dom` và `vite` mức high). NuGet: ImageSharp 3.1.8 có high advisories; AngleSharp 0.17.1 và HtmlSanitizer 8.0.744 có moderate advisories | Chưa phân tích reachability/exploitability hoặc tách đầy đủ build/test graph với production runtime; cần triage và nâng phiên bản phù hợp. Không diễn giải số advisory thành khai thác đã xảy ra. |
| PayPal sandbox / staging / production | Chưa kiểm chứng | Chưa có PayPal sandbox E2E, staging rehearsal/rollback, inventory sự kiện VND hiện hữu hay xác nhận cấu hình ngoài repo. Không có cơ sở tuyên bố production-ready. |

Kết quả backend và migration ở bảng trên được kiểm chứng trong database container sandbox; frontend chạy trên working copy tại mốc rà soát gốc. Tệp audit npm, báo cáo JSON test và file API sinh tạm đã được xóa sau khi tổng hợp. Recheck của nhánh remediation được ghi riêng trong [traceability report](2026-11-19-mvp-business-technical-traceability.md#recheck-tren-nhanh-remediation).

## Đối chiếu finding cũ

`AUDIT_REPORT.md`, `FIX_REPORT.md` và các review tháng 10 là nguồn đầu mối, không còn phản ánh đầy đủ HEAD hiện tại:

- Nhận định cũ rằng guest checkout được quyết định bật theo policy không còn là phạm vi MVP: scope hiện hành chốt **tắt guest checkout**, và Booking API yêu cầu đăng nhập. Câu hỏi xác minh guest chỉ còn cho một phạm vi tương lai.
- Mismatch mặc định VNPAY/VND được cập nhật: event mới mặc định USD, PayPal là provider MVP, VNPAY/VND deferred và `Payment:Vnpay:Enabled=false`. Không đổi VND event cũ tự động. Sandbox/production payment vẫn chưa được nghiệm thu.
- Finding media video cũ đã được source/test hiện hành khắc phục: direct, presigned và chunked video đều đi qua transcode queue; runtime Docker cài ffmpeg; test tương ứng tồn tại trong `MediaServiceTests`. Cần giữ regression gate này, không mang finding cũ sang như lỗi còn mở.
- Số frontend/backend failures trong các báo cáo tháng 10 đã lỗi thời; dùng số mới ở bảng trên.
- Offline check-in có implementation và decision amendment riêng, trong khi [MVP scope](../product/mvp-scope.md) vẫn liệt kê offline multi-scanner/LAN là ngoài MVP. Không dùng sự tồn tại của code để ngầm đưa offline vào nghiệm thu MVP; cần giữ là capability ngoài scope hoặc phê duyệt phạm vi rõ ràng trước khi pilot.

## Readiness

**Mốc rà soát gốc:** migration database mới và backend/frontend test gates chưa đạt.

**Nhánh remediation (kiểm tra local):** backend **1.685 pass, 0 fail, 0 skip**, frontend **593/593**, build Release, lint, typecheck, API drift và migration regression pass; chi tiết ở [bảng recheck](2026-11-19-mvp-business-technical-traceability.md#recheck-tren-nhanh-remediation). `npm audit` **0 vulnerability**; HtmlSanitizer/AngleSharp đã nâng bản vá. ImageSharp 3.1.8 **đã được thay bằng SkiaSharp 4.157.0 (MIT)** — `dotnet list package --vulnerable --include-transitive` không còn advisory Critical/High nào và gate `scripts/check-dotnet-audit.ps1` pass với baseline rỗng; đường decode ảnh được siết thêm (từ chối magic byte lạ, whitelist định dạng tại decoder, trần dung lượng/pixel trước khi decode). R-04 đóng ở mức local, hosted CI chưa chạy lại; repo chưa đủ bằng chứng để nghiệm thu MVP/pilot.

**Môi trường kiểm thử:** PostgreSQL 16, Redis 7.4.6 và RabbitMQ 4.3.6 sandbox cô lập đã chạy full backend suite, gồm 11 test từng skip vì thiếu Redis/RabbitMQ; migration regression, migrate lặp và migrate song song đã pass. Không có kết quả hosted CI mới, PayPal sandbox, staging, load test, backup/restore hay rehearsal rollback.

**Production:** chưa đánh giá được readiness. Cấu hình/secret runtime, provider, topology, backup/restore, capacity, staging sign-off và go-live approval không được xác nhận từ repo hoặc môi trường sandbox.

## Câu hỏi chủ nghiệp vụ/vận hành

1. PD-008: chốt ma trận refund theo lý do, trạng thái show/ticket, vé đã check-in, partial refund, phí và SLA; có mở lại inventory hay không. Mặc định kỹ thuật hiện hành không hỗ trợ partial refund và không tự mở inventory.
2. PD-009: xác định organizer/sự kiện pilot, ngày mở bán, sức chứa, GA/reserved ratio, concurrent viewers, booking RPS, số cổng/scanner, điều kiện mạng và support window. Các NFR trong MVP hiện là target thiết kế, chưa phải SLA/cam kết capacity.
3. Trước pilot: Product/Operations xác nhận xử lý các event VND cũ bằng inventory chỉ đọc và quyết định owner; không migrate/convert tự động.
4. Xác định owner/ngày sign-off cho PayPal sandbox, staging rehearsal, production configuration và go-live. Test sandbox không tự tạo production approval.
5. Xác nhận rule/risk threshold cho auto-publish khi review policy là Optional. Đây vẫn là giả định cần xác nhận trong MVP scope.
6. Tech/Ops xác nhận chấp thuận phương án thay engine ảnh (SkiaSharp, MIT) và cấu hình `Media:MaxImageBytes`/`Media:MaxImagePixels` theo profile pilot; hosted CI có bước `Audit NuGet dependencies` cần chạy xanh trước khi coi R-04 đóng hẳn.

Guest checkout không phải blocker chính sách của MVP hiện tại vì đã được chốt tắt. Chỉ cần chủ sản phẩm quyết định lại nếu mở rộng scope.
