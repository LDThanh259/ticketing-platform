# Bàn giao Admin workspace — 07/12/2026

Đã triển khai giao diện sáng cho **18 route Admin hiện có**, theo `design/ticketing.pen`, và chuyển `workspace` thành theme mặc định. Giữ lựa chọn `tbx`/`legacy`, quyền truy cập và thứ tự route dùng để chọn trang mặc định.

- [Mở preview local](http://127.0.0.1:5174/admin/dashboard?previewState=design)
- [Ảnh đối chiếu thiết kế / thực thi](COMPARISON.md)
- [Danh sách backend tiếp theo và khác biệt do dữ liệu](BACKEND-NEXT.md)
- [Cách chạy lại preview và kiểm tra](../../../production/frontend/scripts/README-admin-workspace.md)

Preview có nhãn **Dữ liệu minh họa**, chỉ lắng nghe tại `127.0.0.1`; API trả fixture local. Mọi POST/PUT/PATCH/DELETE bị từ chối 405 và không chuyển tới backend. Đây là bằng chứng giao diện, không phải nghiệm thu tích hợp backend hay production. Không SSH, deploy, restart, migration hoặc thay đổi database trong đợt này.

## Phạm vi đã hoàn thành

Sidebar 264px, toolbar 64px, lề desktop 32px/mobile 20px, Inter, nội dung 14px/thông tin phụ ít nhất 12px và điều khiển 44px trở lên. Menu hiển thị năm nhóm, tìm trang bằng Ctrl+K theo quyền. Drawer mobile mở nhóm hiện tại, cho thu/mở độc lập, có danh sách cuộn riêng và tài khoản cố định; Esc/đóng trả focus.

Modal dùng native `dialog`, giữ API consumer và thêm `initialFocus`. Xác nhận nguy hiểm đặt focus vào Hủy. CSS giới hạn trong Admin workspace; xác nhận qua portal nhận theme từ ngữ cảnh Admin, còn Organizer giữ nền tối. Bảng responsive có nhãn cho bản ghi mobile.

| Route `/admin/…` | Nội dung và thao tác |
| --- | --- |
| `dashboard` — Tổng quan | 3 KPI sự kiện có nguồn hợp lệ, biểu đồ trạng thái, việc cần xử lý, hoạt động gần đây. |
| `event-review` — Duyệt sự kiện | Danh sách; tab thông tin, lịch/vé, nội dung/ảnh; duyệt/từ chối với xác nhận. |
| `orders` — Đơn hàng & vé | Bảng desktop, thẻ mobile, chi tiết từ bản ghi; trạng thái đơn/thanh toán/vé độc lập. |
| `payment-review` — Rà soát thanh toán | Bộ lọc API, phân trang, trống mặc định/trống sau lọc; reconcile, tiếp nhận, hoàn tiền. |
| `fee-policies` — Chính sách phí | Danh sách/chỉnh sửa phí, trạng thái và xác nhận bỏ draft. |
| `payouts` — Chi trả ban tổ chức | Danh sách sự kiện, chi trả theo sự kiện, thao tác theo quyền và xác nhận. |
| `users` — Người dùng | Tìm kiếm API, menu bàn phím, chi tiết và thao tác người dùng. |
| `roles` — Vai trò | Danh sách, chỉnh sửa và cây phân quyền hiện có. |
| `permissions` — Quyền | Danh mục và ma trận/cây quyền hiện có. |
| `organizations` — Tổ chức | Danh sách, form tổ chức, rowVersion và trạng thái. |
| `orgs` — Thành viên tổ chức | Phạm vi tổ chức, thành viên/vai trò và rowVersion. |
| `notifications` — Thông báo | Hộp thư, phân trang, chi tiết, đánh dấu đã đọc và soạn thông báo theo quyền. |
| `notification-config` — Cấu hình thông báo | Soạn/xem trước cạnh nhau; tab mobile; biến metadata, draft và xử lý xung đột. |
| `notification-preferences` — Tùy chọn thông báo | Tùy chọn theo kênh và thao tác lưu hiện có. |
| `device-tokens` — Thiết bị nhận thông báo | Danh sách, đăng ký/thu hồi thiết bị và trạng thái trống. |
| `outbox` — Hàng chờ sự kiện | Backlog, cách ly, replay/bỏ qua có lý do và lịch sử. |
| `audit` — Nhật ký kiểm toán | Lọc khi submit, phân trang, chi tiết từ bản ghi và chống phản hồi cũ. |
| `profile` — Hồ sơ quản trị | Hồ sơ thật của phiên, cập nhật tên với rowVersion, cảnh báo draft và liên kết bảo mật. |

## Nghiệp vụ và dữ liệu

- Giữ API client, cookie/CSRF, header tổ chức, quyền, MFA, idempotency và các payload nghiệp vụ. Các thao tác chưa có trong frame vẫn được giữ.
- `api.generated.ts` có thay đổi sẵn trước nhiệm vụ; không sửa hoặc chạy sinh lại file này. Backend, schema và database không thay đổi.
- Đơn hàng không lấy trạng thái đơn để suy ra trạng thái thanh toán hoặc số vé. `hasPaymentAttempt=false` hiện “Chưa tạo phiên”; thiếu trạng thái hiện “Chưa có dữ liệu”; mã lạ hiện rõ giá trị chưa nhận diện.
- Không tạo KPI tổng toàn hệ thống từ một trang kết quả. Rà soát thanh toán dùng bộ lọc API hỗ trợ, không giả lập tìm kiếm theo mã trên trang hiện tại.
- Cấu hình thông báo chèn `{{Key}}` từ metadata tại con trỏ. Xem trước draft chạy local, ghi rõ dữ liệu minh họa; bản xem trước máy chủ là cấu hình đã lưu. Giữ sandbox/CSP email, read-only, draft, xung đột và chống phản hồi cũ.
- Hồ sơ dùng dữ liệu của tài khoản hiện tại, giữ rowVersion và cảnh báo thay đổi chưa lưu. Admin dùng tiếng Việt mà không ghi đè ngôn ngữ đã chọn ở khu vực tài khoản. Lưu bị khóa khi chưa có thay đổi.

## Kết quả kiểm thử

| Kiểm tra | Baseline trước triển khai | Bản cuối |
| --- | --- | --- |
| `npm run typecheck` | Đạt | Đạt |
| `npm run lint` | Đạt | Đạt, 0 warning |
| `npm run test` | 62 file / 637 test đạt | **71 file / 697 test đạt** |
| `npm run build` | Đạt | Đạt |

Tóm tắt máy đọc: [acceptance-summary.json](acceptance-summary.json). Log đầy đủ ở [validation](validation/); baseline đã được sao chép vào [validation/baseline](validation/baseline/). Cảnh báo bundle >500kB đã có ở baseline và vẫn còn. Dòng `secret internal exception` trong Vitest thuộc test ErrorBoundary cố ý gây lỗi, có ở cả hai lần chạy; không có test thất bại.

| Bằng chứng trình duyệt Chrome local | Kết quả / file |
| --- | --- |
| 18 route × 1440, 1024, 390, 320px | **72/72**; một h1 hiển thị, không tràn ngang toàn trang; không page/console error hoặc API fixture lạ. [JSON](browser-results.json) |
| Trạng thái trống/lỗi/tải/read-only/MFA | **10/10**; 4 tương tác draft, Esc/focus drawer, xem kênh read-only, từ chối lưu preview. Cùng [JSON chính](browser-results.json) |
| Hồ sơ sau chỉnh nhãn/spacing cuối | **4/4** kích thước đạt. [JSON](browser-profile-results.json) |
| Danh tính + drawer/dialog | 20 lượt layout + 20 kiểm tra tương tác/reflow đạt. [JSON](identity-browser-results.json), [ghi chú](identity-validation.md) |
| Popup thông báo/thiết bị và chữ 200% | **8/8**. [JSON](browser-overlays-results.json) |
| Chi tiết/tab sự kiện, duyệt/từ chối, audit, outbox | **87/87** tại 1440/390/320px; safe focus, Esc/return, không gọi thêm API cho dữ liệu có sẵn, popup nằm trong viewport; không gửi ghi nghiệp vụ. [JSON](browser-operations-results.json) |
| Tài chính | 16 lượt layout không tràn; ảnh xác nhận đơn/phí 320px. [JSON](finance-browser-results.json) |
| Organizer | **17/17**; nền tối, bản ghi dạng thẻ, thao tác đơn trong phạm vi sự kiện, header tổ chức, dialog tối/Hủy/Esc; không ghi nghiệp vụ. [JSON](organizer-browser-results.json) |
| Cùng dataset thiết kế | **6/6** ảnh dashboard/orders/payment-review tại 1440/390px. [JSON](browser-comparison-results.json) |

Các số trên có phần kiểm tra trùng nhau, không cộng thành một tổng test duy nhất. Native focus/inert/Tab/Esc được kiểm tra trong trình duyệt thật; jsdom kiểm tra lifecycle và handlers. Chữ 200% được kiểm tra ở cụm danh tính và cấu hình thông báo. Các suite Organizer/shared liên quan cũng đạt trong bộ 697 test.

Lượt 72 route chạy trước chỉnh cuối của hồ sơ; thay đổi cuối chỉ ở hồ sơ và tùy chọn locale cố định. Bốn ảnh hồ sơ đã được chụp lại; toàn bộ typecheck/lint/Vitest/build đã chạy lại sau thay đổi đó.

## Đối chiếu với `.pen`

Đã xuất 36 frame desktop/mobile vào [design](design/). File `.pen` có thêm hai browser preview local: `Admin workspace · Local desktop preview` và `Admin workspace · Local mobile preview`; các frame tham chiếu được giữ nguyên.

Scenario `design` khớp các giá trị chính của ba màn trọng tâm: 15 sự kiện (9 xuất bản, 2 nháp, 3 hoàn tất, 1 hủy, 0 chờ duyệt); 6 đơn hết hạn, 450.000 VND, 0/1 vé; hàng chờ thanh toán trống. Đơn đầu chưa tạo phiên; các đơn còn lại thiếu trạng thái thanh toán. Khác biệt về tổng hợp/phân trang được ghi ở [BACKEND-NEXT.md](BACKEND-NEXT.md).

Các ảnh route còn lại dùng scenario hồi quy `data`, dữ liệu và số lượng không nhất thiết bằng frame. Ảnh popup sự kiện bổ sung một sự kiện chờ duyệt cùng suất/vé/nội dung để kiểm tra tương tác. Bộ ảnh không phải phép đo sai khác pixel với thiết kế. Chiều cao ảnh full-page phản ánh nội dung thực tế và thao tác bổ sung phải giữ.

Đã áp dụng Modern Web Guidance cho dialog native, biểu mẫu và bố cục responsive. Kiểm tra tự động hiện dùng Chrome cài trên máy; chưa chạy ma trận Safari/Firefox hoặc xác nhận thao tác ghi với backend thật. Nghiệm thu tích hợp và triển khai production là đợt riêng.

## Chạy lại

Tại `production/frontend`, mở hai terminal:

```powershell
npm run dev -- --host 127.0.0.1
```

```powershell
npm run preview:admin
```

Preview chọn workspace trên origin riêng. Ứng dụng bình thường mặc định workspace; `localStorage['admin-theme']` đã lưu hoặc `VITE_ADMIN_THEME=tbx|legacy` vẫn có thể chọn theme cũ. Chi tiết Playwright và các scenario ở [README của scripts](../../../production/frontend/scripts/README-admin-workspace.md).
