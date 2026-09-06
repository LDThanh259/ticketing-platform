# Identity — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Khách, khách hàng, quản trị viên và thành viên tổ chức

**Mục tiêu:** Thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Phụ thuộc:** Core, Infrastructure, Keycloak; Catalog, Media, Notification, Booking và Admission sử dụng danh tính/quyền.

**Rủi ro chi phối:** Chưa chứng minh MFA bắt buộc và tenant scope thống nhất cho toàn bộ nghiệp vụ.

**Kết luận production-ready:** Chưa. Nhóm này còn 1 chức năng P0 và 2 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [IDENTITY-001](#IDENTITY-001) | Lấy hoặc tạo phiên khách | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-002](#IDENTITY-002) | Làm mới phiên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-003](#IDENTITY-003) | Kiểm tra membership tổ chức | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-004](#IDENTITY-004) | Kiểm tra membership và ẩn tenant | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-005](#IDENTITY-005) | Khởi tạo đăng nhập OIDC | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-006](#IDENTITY-006) | Đổi authorization code thành phiên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-007](#IDENTITY-007) | Đăng xuất và thu hồi phiên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-008](#IDENTITY-008) | Tra cứu audit | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-009](#IDENTITY-009) | Liệt kê người dùng | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-010](#IDENTITY-010) | Xem chi tiết người dùng | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-011](#IDENTITY-011) | Cập nhật người dùng | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-012](#IDENTITY-012) | Khóa tài khoản tạm thời | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-013](#IDENTITY-013) | Mở khóa tạm thời | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-014](#IDENTITY-014) | Cấm tài khoản | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-015](#IDENTITY-015) | Bỏ cấm tài khoản | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-016](#IDENTITY-016) | Vô hiệu hóa tài khoản | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-017](#IDENTITY-017) | Kích hoạt tài khoản | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-018](#IDENTITY-018) | Thu hồi mọi phiên người dùng | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-019](#IDENTITY-019) | Liệt kê vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-020](#IDENTITY-020) | Tạo vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-021](#IDENTITY-021) | Sửa vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-022](#IDENTITY-022) | Xóa vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-023](#IDENTITY-023) | Liệt kê quyền | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-024](#IDENTITY-024) | Tạo quyền | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-025](#IDENTITY-025) | Xem quyền của vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-026](#IDENTITY-026) | Gán quyền cho vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-027](#IDENTITY-027) | Bỏ quyền khỏi vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-028](#IDENTITY-028) | Xem vai trò của user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-029](#IDENTITY-029) | Gán vai trò cho user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-030](#IDENTITY-030) | Bỏ vai trò khỏi user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-031](#IDENTITY-031) | Xem override quyền user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-032](#IDENTITY-032) | Gán override quyền user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-033](#IDENTITY-033) | Bỏ override quyền user | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-034](#IDENTITY-034) | Xem vai trò thành viên tổ chức | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-035](#IDENTITY-035) | Gán vai trò trong tổ chức | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-036](#IDENTITY-036) | Bỏ vai trò trong tổ chức | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-037](#IDENTITY-037) | Xem override thành viên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-038](#IDENTITY-038) | Gán override thành viên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-039](#IDENTITY-039) | Bỏ override thành viên | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-040](#IDENTITY-040) | Onboarding và trạng thái tổ chức | P1 | CHƯA TRIỂN KHAI |
| [IDENTITY-041](#IDENTITY-041) | Kiểm tra quyền effective và cache invalidation | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [IDENTITY-042](#IDENTITY-042) | MFA bắt buộc cho vai trò đặc quyền | P0 | CHƯA TRIỂN KHAI |

<a id="IDENTITY-001"></a>
## IDENTITY-001 — Lấy hoặc tạo phiên khách

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần lấy hoặc tạo phiên khách để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc cookie và GetSessionAsync.
2. Session không hợp lệ tạo guest và append cookie.
3. Tính principal/permission effective.
4. Trả payload phân biệt guest/oidc.

**Ngoại lệ và quy tắc**

- Không có session hợp lệ thì tạo guest; payload OIDC chứa subject,userName,roles,permissions,expiresAt; guest không có quyền; không trả token.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [SessionController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:31) — `public async Task<IActionResult> GetSession()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-002"></a>
## IDENTITY-002 — Làm mới phiên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần làm mới phiên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc session cookie.
2. RefreshSessionAsync.
3. Nếu null xóa cookie và trả401.
4. Nếu hợp lệ thay cookie rồi trả authStrength/expiresAt.

**Ngoại lệ và quy tắc**

- Thiếu cookie hoặc refresh thất bại trả401 và xóa cookie; expiry do server cấp.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [SessionController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/SessionController.cs:49) — `public async Task<IActionResult> Refresh()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-003"></a>
## IDENTITY-003 — Kiểm tra membership tổ chức

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần kiểm tra membership tổ chức để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu kiểm tra membership tổ chức với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OrgController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:32) — `public IActionResult GetResource(string orgId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-004"></a>
## IDENTITY-004 — Kiểm tra membership và ẩn tenant

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần kiểm tra membership và ẩn tenant để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu kiểm tra membership và ẩn tenant với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua ApiProblem.Result, string.IsNullOrEmpty, _orgAuth.IsMemberAsync, JsonSerializer.Serialize; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OrgController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OrgController.cs:45) — `public async Task<IActionResult> GetResourceHidden(string orgId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-005"></a>
## IDENTITY-005 — Khởi tạo đăng nhập OIDC

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần khởi tạo đăng nhập oidc để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate returnUrl.
2. Tạo state/verifier/challenge.
3. Bảo vệ login-state bằng DataProtection và đặt cookie.
4. Redirect Keycloak với clientId, redirectUri, response_type=code và code_challenge_method=S256.

**Ngoại lệ và quy tắc**

- ResolveReturnUrl chỉ chấp nhận URL tương đối an toàn/allowlist; tạo PKCE verifier/challenge S256 và state; cookie oidc_login HttpOnly, SameSite Lax, TTL10phút; Secure theo HTTPS.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Mã/nhãn xuất hiện trong nguồn liên quan: `S256`, `PKCE`.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:24) — `public IActionResult Login([FromServices] SessionService sessionService, [FromQuery] string returnUrl = "/")`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-006"></a>
## IDENTITY-006 — Đổi authorization code thành phiên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần đổi authorization code thành phiên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra code và unprotect cookie.
2. So state.
3. ExchangeCodeForSessionAsync với verifier.
4. Provision user nội bộ và kiểm tra trạng thái tài khoản.
5. Tạo cookie session và redirect ReturnUrl.

**Ngoại lệ và quy tắc**

- code/state và cookie oidc_login bắt buộc; state khớp chính xác; lỗi exchange trả502; successful callback đặt ticketing_session rồi xóa login-state.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:75) — `public async Task<IActionResult> Callback( [FromQuery] string? code, [FromQuery] string? state, [FromServices] SessionService sessionService)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-007"></a>
## IDENTITY-007 — Đăng xuất và thu hồi phiên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần đăng xuất và thu hồi phiên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc session cookie.
2. RevokeSessionAsync.
3. Xóa ba cookie auth/CSRF/login-state.
4. Trả success.

**Ngoại lệ và quy tắc**

- POST có CSRF; revoke session nếu tồn tại; xóa ticketing_session,XSRF-TOKEN,oidc_login; gọi lặp không tạo phiên mới.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Mã/nhãn xuất hiện trong nguồn liên quan: `XSRF`, `TOKEN`.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuthController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs:134) — `public async Task<IActionResult> Logout([FromServices] SessionService sessionService)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-008"></a>
## IDENTITY-008 — Tra cứu audit

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần tra cứu audit để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Áp policy global audit.
2. Map filters.
3. QueryAsync có paging.
4. Trả PagedResult audit, không lộ secrets.

**Ngoại lệ và quy tắc**

- action,actorUserId,targetType,targetId optional; page1/pageSize20; cần quyền identity.audit.read.global.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuditController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuditController.cs:25) — `public async Task<IActionResult> QueryAuditLogs( [FromQuery] string? action, [FromQuery] Guid? actorUserId, [FromQuery] string? targetType, [FromQuery] string? targetId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-009"></a>
## IDENTITY-009 — Liệt kê người dùng

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần liệt kê người dùng để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu liệt kê người dùng với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _users.ListAsync; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:34) — `public async Task<IActionResult> List()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-010"></a>
## IDENTITY-010 — Xem chi tiết người dùng

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem chi tiết người dùng để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Actor yêu cầu xem chi tiết người dùng với tham số route/query.
2. Máy chủ áp dụng auth và phạm vi dữ liệu của endpoint; không tìm thấy tài nguyên được phép thì trả 404 khi phù hợp.
3. Đọc dữ liệu qua _users.GetAsync, ApiProblem.Result; thực hiện bộ lọc và projection có trong contract.
4. Trả kết quả theo schema và hiển thị tại giao diện tương ứng.

**Ngoại lệ và quy tắc**

- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 404 khi tài nguyên không tồn tại hoặc không thuộc phạm vi actor.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:42) — `public async Task<IActionResult> Get(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-011"></a>
## IDENTITY-011 — Cập nhật người dùng

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần cập nhật người dùng để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh identity.users.update.global.
2. Gửi ID và UserUpdateRequest tới UpdateAsync.
3. Conditional UPDATE theo id/row_version; ghi audit trong transaction.
4. Đọc user mới và trả; stale trả409, không tìm thấy404.

**Ngoại lệ và quy tắc**

- ExpectedRowVersion bắt buộc bằng version hiện tại; UPDATE conditional; nếu user tồn tại nhưng stale409. DisplayName/Email theo request, actor không từ body.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UserUpdateRequest](02-ky-thuat.md#schema-userupdaterequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:52) — `public async Task<IActionResult> Update(Guid id, [FromBody] UserUpdateRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-012"></a>
## IDENTITY-012 — Khóa tài khoản tạm thời

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần khóa tài khoản tạm thời để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Lock.
3. Gọi IUserAdminService.LockAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UserLockRequest](02-ky-thuat.md#schema-userlockrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:60) — `public async Task<IActionResult> Lock(Guid id, [FromBody] UserLockRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-013"></a>
## IDENTITY-013 — Mở khóa tạm thời

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần mở khóa tạm thời để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Unlock.
3. Gọi IUserAdminService.UnlockAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:73) — `public async Task<IActionResult> Unlock(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-014"></a>
## IDENTITY-014 — Cấm tài khoản

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần cấm tài khoản để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Ban.
3. Gọi IUserAdminService.BanAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UserReasonRequest](02-ky-thuat.md#schema-userreasonrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:81) — `public async Task<IActionResult> Ban(Guid id, [FromBody] UserReasonRequest? request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-015"></a>
## IDENTITY-015 — Bỏ cấm tài khoản

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ cấm tài khoản để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Unban.
3. Gọi IUserAdminService.UnbanAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:89) — `public async Task<IActionResult> Unban(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-016"></a>
## IDENTITY-016 — Vô hiệu hóa tài khoản

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần vô hiệu hóa tài khoản để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Disable.
3. Gọi IUserAdminService.DisableAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UserReasonRequest](02-ky-thuat.md#schema-userreasonrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:97) — `public async Task<IActionResult> Disable(Guid id, [FromBody] UserReasonRequest? request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-017"></a>
## IDENTITY-017 — Kích hoạt tài khoản

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần kích hoạt tài khoản để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi Enable.
3. Gọi IUserAdminService.EnableAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:105) — `public async Task<IActionResult> Enable(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-018"></a>
## IDENTITY-018 — Thu hồi mọi phiên người dùng

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần thu hồi mọi phiên người dùng để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh permission và actor GUID.
2. Tải user theo ID; kiểm tra trạng thái trước chuyển đổi RevokeSessions.
3. Gọi IUserAdminService.RevokeSessionsAsync; PostgreSQL ghi state và audit cùng transaction khi có mutation.
4. Thu hồi phiên/invalidate quyền theo transition, trả DTO mới; unknown ID404, transition sai409.

**Ngoại lệ và quy tắc**

- Actor từ sub nội bộ; thao tác đặc quyền theo RequirePermission. Lock duration>0, không self-lock/ban/disable; locked hết hạn được clear khi kiểm tra truy cập. Ban/disable revoke sessions; enable không thay thế unban; update dùng rowVersion.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminUsersController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminUsersController.cs:113) — `public async Task<IActionResult> RevokeSessions(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-019"></a>
## IDENTITY-019 — Liệt kê vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần liệt kê vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.ListAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:45) — `public async Task<IActionResult> ListRoles([FromQuery] string? scope)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-020"></a>
## IDENTITY-020 — Tạo vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần tạo vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.CreateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [CreateRoleRequest](02-ky-thuat.md#schema-createrolerequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:53) — `public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-021"></a>
## IDENTITY-021 — Sửa vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần sửa vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.UpdateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Body/query model: [UpdateRoleRequest](02-ky-thuat.md#schema-updaterolerequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:61) — `public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-022"></a>
## IDENTITY-022 — Xóa vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xóa vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.DeleteAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: id: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:69) — `public async Task<IActionResult> DeleteRole(Guid id)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-023"></a>
## IDENTITY-023 — Liệt kê quyền

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần liệt kê quyền để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _permissions.ListAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:77) — `public async Task<IActionResult> ListPermissions()`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-024"></a>
## IDENTITY-024 — Tạo quyền

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần tạo quyền để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _permissions.CreateAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Body/query model: [CreatePermissionRequest](02-ky-thuat.md#schema-createpermissionrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:85) — `public async Task<IActionResult> CreatePermission([FromBody] CreatePermissionRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-025"></a>
## IDENTITY-025 — Xem quyền của vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem quyền của vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.GetPermissionSnapshotAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:93) — `public async Task<IActionResult> GetRolePermissions(Guid roleId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-026"></a>
## IDENTITY-026 — Gán quyền cho vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần gán quyền cho vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.AddPermissionAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: roleId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](02-ky-thuat.md#schema-assignpermissionrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:101) — `public async Task<IActionResult> AddRolePermission(Guid roleId, [FromBody] AssignPermissionRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-027"></a>
## IDENTITY-027 — Bỏ quyền khỏi vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ quyền khỏi vai trò để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _roles.RemovePermissionAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: roleId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:109) — `public async Task<IActionResult> RemoveRolePermission(Guid roleId, Guid permissionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-028"></a>
## IDENTITY-028 — Xem vai trò của user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem vai trò của user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.ListForUserAsync, assignments.Where.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:117) — `public async Task<IActionResult> GetUserRoles(Guid userId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-029"></a>
## IDENTITY-029 — Gán vai trò cho user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần gán vai trò cho user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint Body/query model: [AssignRoleRequest](02-ky-thuat.md#schema-assignrolerequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:126) — `public async Task<IActionResult> AssignUserRole(Guid userId, [FromBody] AssignRoleRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-030"></a>
## IDENTITY-030 — Bỏ vai trò khỏi user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ vai trò khỏi user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint; roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:134) — `public async Task<IActionResult> RemoveUserRole(Guid userId, Guid roleId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-031"></a>
## IDENTITY-031 — Xem override quyền user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem override quyền user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.ListAtScopeAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:142) — `public async Task<IActionResult> GetUserPermissions(Guid userId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-032"></a>
## IDENTITY-032 — Gán override quyền user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần gán override quyền user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](02-ky-thuat.md#schema-assignpermissionrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:150) — `public async Task<IActionResult> AssignUserPermission(Guid userId, [FromBody] AssignPermissionRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-033"></a>
## IDENTITY-033 — Bỏ override quyền user

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ override quyền user để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.permissions.manage.global và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: userId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminRolesController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminRolesController.cs:158) — `public async Task<IActionResult> RemoveUserPermission(Guid userId, Guid permissionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-034"></a>
## IDENTITY-034 — Xem vai trò thành viên tổ chức

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem vai trò thành viên tổ chức để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.ListForUserAsync, assignments.Where.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:39) — `public async Task<IActionResult> GetMemberRoles(Guid orgId, Guid userId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-035"></a>
## IDENTITY-035 — Gán vai trò trong tổ chức

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần gán vai trò trong tổ chức để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Body/query model: [AssignRoleRequest](02-ky-thuat.md#schema-assignrolerequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:48) — `public async Task<IActionResult> AssignMemberRole(Guid orgId, Guid userId, [FromBody] AssignRoleRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-036"></a>
## IDENTITY-036 — Bỏ vai trò trong tổ chức

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ vai trò trong tổ chức để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userRoles.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint; roleId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:56) — `public async Task<IActionResult> RemoveMemberRole(Guid orgId, Guid userId, Guid roleId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-037"></a>
## IDENTITY-037 — Xem override thành viên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần xem override thành viên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.ListAtScopeAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:64) — `public async Task<IActionResult> GetMemberPermissions(Guid orgId, Guid userId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-038"></a>
## IDENTITY-038 — Gán override thành viên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần gán override thành viên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.AssignAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint Body/query model: [AssignPermissionRequest](02-ky-thuat.md#schema-assignpermissionrequest)

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:72) — `public async Task<IActionResult> AssignMemberPermission(Guid orgId, Guid userId, [FromBody] AssignPermissionRequest request)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-039"></a>
## IDENTITY-039 — Bỏ override thành viên

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần bỏ override thành viên để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác minh quyền identity.roles.manage.org và actor từ principal.
2. Đọc các roleId/permissionId/userId/orgId trong chữ ký, xác minh phạm vi và tồn tại.
3. Gọi service chuyên trách: _userPermissions.RemoveAsync.
4. Nếu ghi thành công, áp version/cache invalidation và trả DTO; duplicate/scope sai/conflict phải trả lỗi ổn định, không tạo bản ghi quyền mồ côi.

**Ngoại lệ và quy tắc**

- Áp permission cụ thể của endpoint. OrgId nullable/route quyết định scope; role/permission phải tồn tại, default deny và deny thắng allow. Mọi mutation phải cập nhật version/invalidate cache và audit. Thực thể system role phải tuân guard của service.
- 401 khi chưa có phiên hợp lệ; 403 khi thiếu quyền hoặc scope.
- 400/422 cho payload không hợp lệ theo contract.
- Có đường xử lý trong mã nguồn; chưa có kết quả thực thi lại tại snapshot audit để xác nhận đủ happy path, lỗi và edge case.

**Dữ liệu vào**

Route: orgId: uuid/string theo route constraint; userId: uuid/string theo route constraint; permissionId: uuid/string theo route constraint Không có body model tường minh; tham số dịch vụ và CancellationToken không phải dữ liệu client.

**Dữ liệu ra**

HTTP status và JSON anonymous theo nhánh controller; xem hợp đồng kỹ thuật của mục này.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AdminOrgsController.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminOrgsController.cs:80) — `public async Task<IActionResult> RemoveMemberPermission(Guid orgId, Guid userId, Guid permissionId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-040"></a>
## IDENTITY-040 — Onboarding và trạng thái tổ chức

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần onboarding và trạng thái tổ chức để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Organizer gửi pháp nhân/liên hệ/payout.
2. Admin kiểm tra hồ sơ theo policy.
3. Draft sang PendingReview rồi Active/Suspended.
4. Audit reason và áp scope cho event.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Identity có role/member management nhưng chưa có onboarding tổ chức và workflow duyệt pháp nhân của MVP.

**Dữ liệu vào**

legalName,contactEmail,payoutReference; review decision Activate|Suspend|Reject và reason.

**Dữ liệu ra**

OrganizationView {id,legalName,status,reviewedAt};400/403/404/409.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [IdentityModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs:1) — `Task<OrganizationView> ReviewOrganizationAsync(Guid orgId, string decision, string reason, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-041"></a>
## IDENTITY-041 — Kiểm tra quyền effective và cache invalidation

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần kiểm tra quyền effective và cache invalidation để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc global effects.
2. Nếu org scope xác minh active member.
3. Hợp nhất role/override trong scope cho phép.
4. Có deny thì từ chối; thiếu allow mặc định từ chối.
5. Cache kiểm tra role version và invalidation khi thay đổi.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Code có deny-wins/default-deny; user override invalidation memory cần kiểm chứng freshness trên replica khác.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuthorizationDecisionService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/AuthorizationDecisionService.cs:68) — `public async Task<bool> HasPermissionAsync(Guid userId, string permissionKey, Guid? orgId, CancellationToken cancellationToken = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="IDENTITY-042"></a>
## IDENTITY-042 — MFA bắt buộc cho vai trò đặc quyền

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách, khách hàng, quản trị viên và thành viên tổ chức, tôi cần mfa bắt buộc cho vai trò đặc quyền để thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đăng nhập bằng OIDC.
2. Đọc evidence MFA từ token đã validate.
3. Với admin/organizer owner cần step-up nếu thiếu.
4. Chỉ cho thao tác đặc quyền sau MFA.
5. Audit auth strength.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- MVP yêu cầu MFA; chưa thấy policy API kiểm tra acr/amr cho toàn bộ vai trò đặc quyền.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [IdentityModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs:1) — `Task<bool> RequireStrongAuthenticationAsync(ClaimsPrincipal principal, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
