# Rà soát và thiết kế lại admin

Ngày 28/11/2026 · Nhánh `feat/checkout-wallet-v2` · Chỉ sửa thiết kế và tài liệu.

## Kết quả

- Đã thiết kế lại đủ **18 route admin**, mỗi route có desktop 1440 px và mobile 390 px.
- Tổng **48 cặp / 96 frame** gồm 36 frame của 18 route và 60 frame chi tiết, form, popup, điều hướng, trạng thái.
- Các lớp text, frame, icon và component có thể chỉnh sửa; không dùng ảnh toàn màn làm thiết kế.
- 8 khung nhóm admin từ **15–22** ở cột bên phải (x = 17720), giữ các nhóm người mua trước đó.
- Đối chiếu popup theo `UsersPage`, `RolesPage`, `PermissionsPage`, `OrganizationFormModal`, `EventReviewPage`, `NotificationsPage`, `DeviceTokensPage` và `EmailHtmlEditor`; các trạng thái thành công/lỗi do toast không được dựng thành banner trong thiết kế.
- Chụp Docker trước khi thiết kế: **54 bản chụp theo màn/kích thước** (27 trạng thái × 2), mỗi bản có ảnh viewport, ảnh đầy đủ và JSON lớp. Giữ thêm 36 bản chụp trước MFA để đối chiếu.
- Không sửa `production/`, không gửi thông báo, không phê duyệt sự kiện, không thay đổi quyền hoặc giao dịch.

## Bằng chứng và giới hạn

Docker thật tại http://localhost:3000, không mock API. Tài khoản demo admin1@example.com được reset mật khẩu và bật MFA tạm theo chấp thuận của người dùng. Đăng nhập TOTP xong mới chụp các màn đặc quyền. Tất cả lần bật tạm đều đã tắt lại; manifest cuối ghi `mfaCleanup.disabled: true`. Mật khẩu mới, shared key và recovery code không được lưu vào bằng chứng.

Trường session `authStrength` vẫn hiển thị `oidc`; không dùng riêng nhãn này để suy luận có/không có MFA. Bằng chứng là các bước login/MFA trả 200 và những API PrivilegedMfa trước đó 403 đã trả 200. Manifest còn 403 của request audit ở phiên ban đầu trước khi nâng xác thực.

Các thao tác ghi nghiệp vụ chưa được chạy thử. HTTP 200 của danh sách không chứng minh các luồng hoàn tiền, xuất bản phí, chi trả hoặc gửi email hoạt động trọn vẹn.

- [Manifest chụp Docker](../../design/reference/admin-audit/capture-manifest.json)
- [Ảnh trước MFA](../../design/reference/admin-before-mfa/capture-manifest.json)
- [Manifest thiết kế và node ID](../../design/reference/admin-redesign/design-manifest.json)
- [Trang so sánh ảnh](../../design/reference/admin-redesign/index.html)

## Khung nhóm trong file .pen

| Nhóm | Node | Nội dung |
|---|---|---|
| 15 · Admin · Hệ thống giao diện | `JrNyi` | Điều hướng, công cụ, nút, trường, trạng thái |
| 16 · Admin · Tổng quan & sự kiện | `BFAhw` | Tổng quan, duyệt, thông tin, nội dung/ảnh, lịch/vé, từ chối |
| 17 · Admin · Tài chính & đơn hàng | `XvpfU` | Đơn, ngoại lệ, chi trả, chính sách, nháp, VAT/hoàn phí |
| 18 · Admin · Người dùng & tổ chức | `u111S5` | Tài khoản, vai trò, quyền, tổ chức, thành viên và form |
| 19 · Admin · Thông báo | `aOZHP` | Hộp thư, nội dung, tùy chọn, thiết bị, composer, xem trước |
| 20 · Admin · Vận hành & hồ sơ | `jQw12` | Outbox, nhật ký, hồ sơ, replay, yêu cầu MFA |
| 21 · Admin · Điều hướng & trạng thái | `uGEsU` | Menu, bộ lọc, lỗi tải, rỗng, hết phiên, khóa tài khoản |

## Đối chiếu 18 route

Mỗi endpoint dưới đây đã có trong code. Các GET danh sách đã quan sát được 200 ở phiên phù hợp, trừ phần form hồ sơ admin chưa gọi API để lưu.

| Route /admin/ | Màn | UI/API hiện tại và phát hiện | Frame desktop / mobile |
|---|---|---|---|
| `dashboard` | Tổng quan | 15 sự kiện; 9 xuất bản; 0 chờ duyệt. Thiết kế gom công việc và hoạt động gần đây. | `GstEu` / `J9MMld` |
| `event-review` | Duyệt sự kiện | UI/API có. Danh sách đang chờ rỗng; đã chụp thêm Tất cả và Chi tiết. | `BxoQJ` / `gaETQ` |
| `payment-review` | Rà soát thanh toán | UI/API có, 200 khi có MFA. Không có ngoại lệ; chi tiết dùng kịch bản minh họa. | `nMNRP` / `TOtYy` |
| `fee-policies` | Chính sách phí | UI/API có. v1 VND đang áp dụng, phí 0 local; v0 đã ngừng. Đã chụp form nháp. | `mUe5p` / `uoG3s` |
| `orders` | Đơn hàng và vé | UI/API có, 6 đơn hết hạn; thiết kế tách trạng thái đơn / thanh toán / vé. | `RHMhb` / `EZiI4` |
| `payouts` | Chi trả ban tổ chức | UI/API danh sách có. 15 sự kiện; khoản chi trả chi tiết chưa chụp, thiết kế dùng số tiền minh họa. | `cNUNb` / `hB5gz` |
| `outbox` | Hàng chờ sự kiện | UI/API có, trả 200 sau MFA. Bản chụp có 47 sự kiện chưa hoàn tất và lỗi cấu hình Brevo. | `N5JsB` / `OBJRK` |
| `users` | Người dùng | UI/API có, 32 tài khoản / 31 hoạt động. Đã chụp menu và form sửa, không lưu thay đổi. | `gZA2X` / `W0Uz7z` |
| `roles` | Vai trò | UI/API có. 7 vai trò đều là hệ thống; không có nút sửa/phân quyền là đúng. Đã chụp form tạo. | `EgVNt` / `rRlhL` |
| `permissions` | Danh mục quyền | UI/API có, 44 quyền. Thiết kế tra cứu theo module/phạm vi, giữ nguyên permission key. | `qe68N` / `nn8mc` |
| `organizations` | Tổ chức | UI/API có, 3 tổ chức hoạt động. Thiếu tìm/lọc/sắp xếp/phân trang ở UI hiện tại; API list hiện trả toàn bộ. | `s4ddnT` / `Y57bJ` |
| `orgs` | Thành viên tổ chức | UI/API có, đã chọn Sân Khấu Mộc và tải 2 thành viên. Phiên demo không có identity.roles.manage.org nên không mở editor quyền. | `q0kwsx` / `P3Y6sQ` |
| `audit` | Nhật ký kiểm toán | UI/API có, 200 sau MFA. 68 bản ghi tại thời điểm chụp; đề xuất trang chi tiết chỉ đọc. | `as1Bx` / `kcoF7` |
| `notifications` | Trung tâm thông báo | UI/API có, hộp thư phiên hiện tại rỗng. Đã chụp composer; không gửi/lên lịch. | `meiJA` / `DpHU5` |
| `notification-config` | Cấu hình nội dung | UI/API có. Thiết kế chia kênh Push / Email / SMS, hiển thị phạm vi kế thừa. | `Vb6aT` / `thkiL` |
| `notification-preferences` | Tùy chọn nhận tin | UI/API có. 5 loại, các kênh đều bật trong ảnh. Giữ cơ chế lưu ngay. | `m9y35x` / `D27SE` |
| `device-tokens` | Thiết bị nhận tin | UI/API có, danh sách rỗng. Không thêm thiết bị hoặc thu hồi token. | `A4eiKy` / `bifxN` |
| `profile` | Hồ sơ quản trị | UI form hiện là template Esthera Jackson, chỉ alert demo khi Save. API hồ sơ thật đã có GET/PUT nhưng chưa nối với form admin. | `SB4GG` / `KpWGM` |

## API đối chiếu

| Màn | API đọc chính |
|---|---|
| Tổng quan | `GET /api/catalog/events/admin; GET /api/v1/identity/audit` |
| Duyệt sự kiện | `GET /api/catalog/events/admin` |
| Rà soát thanh toán | `GET /api/admin/payment-exceptions` |
| Chính sách phí | `GET /api/admin/fee-policies` |
| Đơn hàng và vé | `GET /api/admin/orders` |
| Chi trả ban tổ chức | `GET /api/admin/financial/events` |
| Hàng chờ sự kiện | `GET /api/v1/outbox/backlog; GET /api/v1/outbox/quarantine` |
| Người dùng | `GET /api/v1/identity/users/search` |
| Vai trò | `GET /api/v1/identity/roles` |
| Danh mục quyền | `GET /api/v1/identity/permissions` |
| Tổ chức | `GET /api/v1/identity/organizations` |
| Thành viên tổ chức | `GET /api/v1/identity/my-organizations; GET /api/v1/orgs/{orgId}/members` |
| Nhật ký kiểm toán | `GET /api/v1/identity/audit` |
| Trung tâm thông báo | `GET /api/notifications/query; GET /api/notifications/stats` |
| Cấu hình nội dung | `GET /api/notification-config/keys; GET /api/notification-config/config` |
| Tùy chọn nhận tin | `GET /api/preferences` |
| Thiết bị nhận tin | `GET /api/device-tokens` |
| Hồ sơ quản trị | `GET /api/v1/account/profile (shell); form admin chưa tích hợp API` |

## Các thiếu sót cần phân loại đúng

### Hồ sơ admin: thiếu tích hợp UI, API đã có

`production/frontend/src/views/admin/profile/components/General.tsx` khởi tạo Esthera/Jackson, email Simmmple và submit chỉ gọi alert('Profile updated (demo)'). Các khối Stanford, Google, Storage và Projects cũng là nội dung mẫu. `AccountController` đã có GET/PUT `/api/v1/account/profile`; PUT chỉ cập nhật tên hiển thị với rowVersion. Bản thiết kế mới dùng tên/email thật, email chỉ đọc, liên kết tới bảo mật; không đưa trường công việc, kho lưu trữ, dự án hoặc upload avatar chưa được API hồ sơ này hỗ trợ.

### 403 đặc quyền: cần MFA, không phải API thiếu

users/search, roles, permissions, audit, payment-exceptions, outbox/backlog và outbox/quarantine đều trả dữ liệu sau khi xác thực MFA. Thiết kế có trạng thái yêu cầu xác thực riêng, không hiện KPI 0/bảng trống khi dữ liệu chưa tải. Thiếu permission khác với thiếu MFA và được xử lý bằng thông điệp riêng.

### Vai trò/thành viên: giới hạn nghiệp vụ, không phải mất nút ngẫu nhiên

Cả 7 role hiện tại đều isSystem. RolesPage cố ý không cho sửa/xóa/phân quyền role hệ thống; cần tạo role tùy chỉnh nếu muốn cấu hình tập quyền riêng. Màn role-permissions trong thiết kế là ví dụ cho role tùy chỉnh support_finance, chưa tạo role thật.

OrgMembersPage dùng `identity.roles.manage.org` để bật trình phân quyền thành viên; quyền quản lý tổ chức toàn cục không thay thế kiểm tra này. Tài khoản demo xem được tổ chức/thành viên, nhưng chưa có nút Vai trò và quyền trong phiên chụp. Không cấp thêm quyền chỉ để chụp.

### Outbox: có lỗi cấu hình dịch vụ gửi email

Ảnh và API trả `Brevo API Key is not configured correctly.` ở các message cách ly, thường đã thử 8 lần. Đây là cấu hình tích hợp gửi email, không phải chưa có UI/API Outbox. Thiết kế giữ lỗi dễ đọc, có lý do/xác nhận trước replay hoặc bỏ qua. Chưa sửa Brevo và chưa chạy lại message.

### Duyệt sự kiện: có UI/API nhưng dữ liệu trình bày chưa đủ tốt

Ảnh danh sách/chi tiết hiển thị nguyên chuỗi HTML `<p>…</p>` ở mô tả. Khối ảnh bìa của EventDetailView chỉ dùng icon + trạng thái đã gắn ảnh; không thực sự render ảnh. Thiết kế tách thông tin, nội dung/ảnh và lịch/vé; hiển thị mô tả đọc được, đưa thao tác mở ảnh gốc. Bản thiết kế ảnh giữ trạng thái đã gắn ảnh, không lấy ảnh sự kiện khác làm giả nội dung.

Màn hiện tại hiển thị UUID địa điểm và thiếu danh mục ở sự kiện mẫu. Cần đối chiếu dữ liệu danh mục/địa điểm và cách UI tra cứu tên; không kết luận endpoint địa điểm bị thiếu chỉ từ ảnh.

### Tổ chức: thiếu công cụ danh sách

OrganizationManagementPage có TODO thiếu tìm kiếm, lọc trạng thái, sắp xếp, phân trang; hiện render toàn bộ danh sách trả về. Thiết kế bổ sung các công cụ này. Cần quyết định lọc phía client hay bổ sung query/pagination phía API khi triển khai cho dữ liệu lớn.

### Trang tồn tại trong code nhưng chưa gắn route admin

| Trang | UI | API | Kết luận |
|---|---|---|---|
| TemplatesPage | Có component quản lý template/phiên bản | `/api/notification-templates` có controller; composer đã gọi GET thành công | Không có entry riêng trong routes.ts. Cấu hình thông báo dùng chung đã là luồng chính; cần quyết định tích hợp/mở route, không tạo menu trùng vội. |
| MediaAssetsPage | Có component tại admin/operations | GET `/api/admin/media` có controller, bắt buộc organization context và quyền tương ứng | Chưa gắn route. API là phạm vi tổ chức, không tự coi admin là được đọc media mọi tổ chức. Chưa kiểm thử live endpoint này. |

Hai trang trên được báo cáo riêng, không tính vào 18 route đã chụp và không tạo ảnh Docker giả cho route chưa tồn tại.

## Các thay đổi thiết kế chính

- Điều hướng theo chức năng, nhãn đầy đủ, trạng thái đang chọn, menu mobile và nhóm có thể thu gọn.
- Thanh công cụ gọn; bỏ hiển thị thuật ngữ Strength/oidc và attribution template khỏi sản phẩm.
- Danh sách desktop có nhịp hàng/bộ lọc thống nhất; mobile là thẻ, bộ lọc thành sheet và chi tiết thành trang.
- Phân biệt rõ trạng thái đơn, thanh toán, vé, chi trả; không cộng tiền khác loại tiền tệ.
- Phí: tạo nháp → VAT/quy tắc hoàn phí → kiểm tra/xuất bản. Chưa kiểm tra hợp lệ thì nút xuất bản bị khóa.
- Tách trạng thái loading/error/empty/MFA/hết phiên/thiếu quyền. Khi lưu lỗi giữ nội dung đã nhập.
- Bổ sung popup tạo/sửa/xem/xác nhận ở các luồng người dùng, vai trò, quyền, tổ chức, duyệt sự kiện và thông báo; phân biệt rõ popup nguồn code với trang GET.
- Tiếng Việt mặc định; hồ sơ không có switch Việt/Anh. Nội dung mẫu thông báo được trình bày bằng tiếng Việt.
- Kịch bản không có bản ghi thật (ngoại lệ thanh toán, khoản chi trả, từ chối, role tùy chỉnh) được ghi nhãn ở khung nhóm/cặp frame và bản xem trước.

## Kiểm tra thiết kế

96 frame được xuất cho gallery. Các popup mới được kiểm tra bounds và hiển thị desktop/mobile; 0 frame vượt khung trong nhóm popup mới. Kiểm tra trực quan các nhóm bằng Pencil screenshot và PNG xuất ra; đã sửa giá trị tiền bị xuống dòng trong KPI mobile, khoảng cách thẻ, nút không phù hợp ở trạng thái rỗng và nút xuất bản chưa hợp lệ.

Đã xuất đủ 96 PNG đúng kích thước, đối chiếu được 27 màn/luồng với ảnh Docker. Trang so sánh render được desktop/mobile; đã kiểm tra chọn popup mới và phân biệt trạng thái không có ảnh Docker riêng. Kết quả lưu tại [verification.json](../../design/reference/admin-redesign/verification.json).

Ảnh Docker có document overflow=false ở các bản chụp; điều này không phủ nhận việc bảng người dùng hiện tại còn cuộn ngang/cột thao tác khuất trong vùng bảng. Thiết kế mới bỏ cách ép bảng rộng trên mobile.

`git diff --name-only -- production` không có thay đổi. Không chạy test mã nguồn vì phạm vi là thiết kế/tài liệu. Các thay đổi footer/design và tài liệu người mua từ công việc trước được giữ nguyên. Chưa commit hay push phần admin.

## Thứ tự triển khai đề xuất

1. Sửa tích hợp hồ sơ thật và trạng thái MFA/error, cấu hình Brevo local đúng để các luồng quản trị có bằng chứng hoạt động.
2. Áp dụng shell + danh sách + bộ lọc + chi tiết chung, ưu tiên sự kiện/người dùng/đơn hàng.
3. Hoàn thiện bước kiểm tra/xác nhận tài chính và nội dung thông báo; kiểm thử các thao tác ghi bằng dữ liệu demo trước khi áp dụng rộng.

