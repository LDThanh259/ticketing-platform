# Đặc tả UC01-08: Từ đăng nhập tài khoản đến cookie phiên BFF

**Ngày rà soát:** 2026-10-28  
**Phạm vi:** luồng từ màn hình đăng nhập tài khoản đến lúc trình duyệt nhận cookie ticketing_session.  
**Căn cứ:** source hiện tại, STUDY-GUIDE.md, TRACEABILITY.md, sequence UC01-08 và nội dung Ask in side chat người dùng đính kèm.  
**Trạng thái kiểm chứng:** đã truy vết source; không chạy test hoặc gọi API/runtime trong lượt này.

## 1. Tóm tắt use case và phạm vi

UC01-08 có tên “Đăng nhập qua OpenIddict và tạo phiên BFF”. Actor là khách chưa đăng nhập; kết quả mong muốn là ứng dụng BFF lưu một phiên phía máy chủ và gửi cho trình duyệt cookie phiên opaque tên ticketing_session. BFF (Backend for Frontend) là backend đứng giữa trình duyệt và API/provider; cookie chỉ mang bí mật định danh phiên, còn access/refresh/ID token được lưu ở phía server.

Sequence UC01-08 hiện có tiền điều kiện: ticketing_auth đã được thiết lập sau đăng nhập credentials/MFA. Entry point OIDC của diagram là GET /auth/login, sau đó GET /connect/authorize và GET /auth/callback. Tài liệu này mở rộng ngược về trước tiền điều kiện đó để thể hiện cả bước nhập tài khoản và MFA, đúng yêu cầu “từ lúc đăng nhập đến khi có session cookie”. Vì thế phần POST /api/v1/account/login và POST /api/v1/account/login/mfa là các chặng tiền đề của UC01-08, có liên hệ với UC01-06/UC01-07. Nguồn: [STUDY-GUIDE.md:15](F:/Learn/ticketing-platform/docs/diagrams/STUDY-GUIDE.md#L15), [STUDY-GUIDE.md:33](F:/Learn/ticketing-platform/docs/diagrams/STUDY-GUIDE.md#L33), [seq-UC01-08.drawio:89](F:/Learn/ticketing-platform/docs/diagrams/sequence/by-usecase/seq-UC01-08.drawio#L89).

### Trạng thái trước và sau

| Thời điểm | Trạng thái |
|---|---|
| Trước luồng | Trình duyệt chưa có phiên đã xác thực; người dùng nhập email/mật khẩu. Tài khoản cần tồn tại và email được xác nhận ở implementation Identity/Postgres. |
| Sau kiểm tra tài khoản | Có thể thất bại; hoặc backend đã gửi cookie ticketing_auth. Nếu tài khoản bật MFA, cần vượt qua challenge trước khi cookie này được tạo. |
| Sau OIDC callback thành công | Session được lưu ở store; trình duyệt nhận ticketing_session và được chuyển về returnUrl. Token OAuth/OIDC không được đưa vào cookie này. |
| Request API tiếp theo | SessionAuthenticationMiddleware đọc ticketing_session, tra phiên phía server và dựng HttpContext.User. |

Không có PayPal, đơn hàng, giữ chỗ, thanh toán, queue hay giao dịch tiền trong use case này.

## 2. Sơ đồ luồng rút gọn

~~~mermaid
sequenceDiagram
    actor U as Người dùng / trình duyệt
    participant SPA as SPA đăng nhập
    participant API as AccountController
    participant AS as AccountService / Identity
    participant AUTH as AuthController
    participant OIDC as OpenIddict authorize endpoint
    participant SS as SessionService
    participant DB as User + Session store

    U->>SPA: Mở /auth?redirect=...
    SPA->>SPA: Kiểm tra local redirect path
    SPA->>API: GET /health/live để lấy CSRF cookie nếu cần
    SPA->>API: POST /api/v1/account/login (email, password, continueUrl)
    API->>AS: LoginAsync
    alt Sai thông tin, chưa xác nhận email, hoặc lockout
        AS-->>API: LoginFailed
        API-->>SPA: 401 (thông báo trung tính)
    else Tài khoản bật MFA
        AS-->>API: ChallengeId, 202
        API-->>SPA: mfaRequired
        U->>SPA: Nhập TOTP hoặc recovery code
        SPA->>API: POST /api/v1/account/login/mfa
        API->>AS: VerifyLoginMfaAsync
        alt Challenge hết hạn / dùng rồi / mã sai
            AS-->>API: LoginFailed
            API-->>SPA: 401
        else Mã hợp lệ
            AS-->>API: AccountLoginResult
            API->>API: SignInAsync(ticketing_auth)
        end
    else Không cần MFA
        AS-->>API: AccountLoginResult
        API->>API: SignInAsync(ticketing_auth)
    end
    API-->>SPA: 200, Set-Cookie ticketing_auth
    SPA->>AUTH: Điều hướng toàn trang GET /auth/login?returnUrl=...
    AUTH->>AUTH: Kiểm tra returnUrl; sinh PKCE + state
    AUTH-->>U: Set-Cookie oidc_login; 302 /connect/authorize
    U->>OIDC: GET /connect/authorize với state, PKCE challenge
    OIDC->>OIDC: Lấy OpenIddict request từ HttpContext
    OIDC->>OIDC: AuthenticateAsync(ticketing_auth)
    OIDC-->>U: 302 callback?code=...&state=...
    U->>AUTH: GET /auth/callback?code=...&state=...
    AUTH->>AUTH: Giải mã oidc_login; so khớp state
    AUTH->>SS: ExchangeCodeForSessionAsync(code, verifier)
    SS->>OIDC: Discovery rồi POST token endpoint
    OIDC-->>SS: access_token, id_token, refresh_token tùy cấu hình
    SS->>DB: Provision/đối chiếu user; kiểm tra status
    SS->>DB: Lưu session và token đã bảo vệ
    SS-->>AUTH: SessionData với SessionId ngẫu nhiên
    AUTH-->>U: Set-Cookie ticketing_session; xóa oidc_login; 302 returnUrl
~~~

Sơ đồ sequence gốc ghi 62 messages và 13 participants. Nó mô tả phần OIDC/BFF sau khi ticketing_auth đã có; sơ đồ Mermaid ở đây là sơ đồ mở rộng để giải thích toàn luồng theo yêu cầu. [TRACEABILITY.md:297](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md#L297)

## 3. Bản đồ thực thi theo thứ tự

### 3.1. SPA chuẩn hóa đường quay lại và gửi credentials

Màn hình AuthLoginPanel lấy redirect từ URL, kiểm tra bằng safeLocalPath, rồi gửi email đã trim, password và continueUrl đến accountLogin. accountLogin gọi POST /api/v1/account/login. Các request API không an toàn dùng apiFetch: thêm Accept, X-Correlation-ID, Content-Type JSON, lấy/đính X-XSRF-TOKEN và gửi fetch với credentials: include. Do đó browser có thể gửi/nhận cookie cùng request; token CSRF nằm ở header/cookie riêng, không phải mật khẩu hay session ID. [AuthLoginPanel.tsx:47](F:/Learn/ticketing-platform/production/frontend/src/auth/AuthLoginPanel.tsx#L47), [AuthLoginPanel.tsx:49](F:/Learn/ticketing-platform/production/frontend/src/auth/AuthLoginPanel.tsx#L49), [accountApi.ts:79](F:/Learn/ticketing-platform/production/frontend/src/auth/accountApi.ts#L79), [accountApi.ts:97](F:/Learn/ticketing-platform/production/frontend/src/auth/accountApi.ts#L97), [accountApi.ts:247](F:/Learn/ticketing-platform/production/frontend/src/auth/accountApi.ts#L247), [apiClient.v2.ts:62](F:/Learn/ticketing-platform/production/frontend/src/shared/apiClient.v2.ts#L62).

Backend CsrfMiddleware kiểm tra request origin/referer theo cấu hình và so header X-XSRF-TOKEN với cookie XSRF-TOKEN ở các request cần bảo vệ. Vì vậy gọi POST trực tiếp mà không qua bootstrap/CSRF hợp lệ có thể bị từ chối trước khi Login chạy. Đây là cơ chế bảo vệ request có cookie; nó không thay cho kiểm tra mật khẩu. [CsrfMiddleware.cs:42](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs#L42), [CsrfMiddleware.cs:79](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs#L79).

### 3.2. Controller kiểm tra continueUrl, Service xác minh mật khẩu

Route thực tế là POST /api/v1/account/login. Controller chặn continueUrl nếu rỗng, không bắt đầu bằng /, hoặc bắt đầu bằng //; sau đó await accounts.LoginAsync. Đây là kiểm tra đường SPA cục bộ, không phải kiểm tra returnUrl OIDC sẽ dùng ở bước sau. [AccountController.cs:106](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L106), [AccountController.cs:282](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L282).

Đường đi implementation tùy cấu hình ConnectionStrings:Postgres. Không có connection string thì DI đăng ký InMemoryAccountService, InMemorySessionStore và InMemoryUserProvisioningService; có PostgreSQL thì DI đăng ký AccountService, PostgresSessionStore, PostgresUserProvisioningService, UserManager/Identity stores. Vì vậy kết quả runtime, lưu bền và hành vi nhiều replica phụ thuộc nhánh cấu hình thật. [IdentityModuleExtensions.cs:214](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L214), [IdentityModuleExtensions.cs:227](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L227), [IdentityModuleExtensions.cs:263](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L263), [IdentityModuleExtensions.cs:275](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L275), [IdentityModuleExtensions.cs:277](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L277), [IdentityModuleExtensions.cs:326](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L326).

Trích đoạn AccountService.LoginAsync:

~~~csharp
public async Task<AccountLoginResult> LoginAsync(LoginAccountRequest request, CancellationToken cancellationToken = default)
{
    var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
    var user = await users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
    if (user is null || !user.EmailConfirmed || await users.IsLockedOutAsync(user))
    {
        return LoginFailed();
    }

    if (!await users.CheckPasswordAsync(user, request.Password))
    {
        await users.AccessFailedAsync(user);
        return LoginFailed();
    }

    await users.ResetAccessFailedCountAsync(user);
    if ((mfaOptions?.Enabled ?? true) && await users.GetTwoFactorEnabledAsync(user))
    {
        var challengeId = mfaChallenges.Create(user.Id, user.Email ?? request.Email, request.ContinueUrl);
        return new AccountLoginResult(StatusCodes.Status202Accepted, 0, "MFA required.", ContinueUrl: request.ContinueUrl, RequiresMfa: true, MfaChallengeId: challengeId);
    }

    return new AccountLoginResult(StatusCodes.Status200OK, 0, "Login accepted.", user.Id, user.Email, request.ContinueUrl);
}
~~~

Ý nghĩa các dòng chính trong source [AccountService.cs:251](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L251):

- Dòng 253: trim và chuẩn hóa email theo Identity trước khi tra cứu; email từ client không được dùng làm UserId.
- Dòng 254: tra user theo NormalizedEmail bằng EF/Identity.
- Dòng 255–258: không tìm thấy user, email chưa xác nhận hoặc user đang lockout đều trả LoginFailed; response không phân biệt lý do.
- Dòng 260–264: sai mật khẩu gọi AccessFailedAsync rồi trả lỗi. Cấu hình Identity/Postgres đặt lockout sau 5 lần sai, 15 phút; hành vi này phụ thuộc implementation Identity đã đăng ký.
- Dòng 266: đúng mật khẩu thì reset bộ đếm đăng nhập sai.
- Dòng 267–271: nếu MFA được bật trong MfaOptions và user đã bật MFA, backend tạo challenge và trả 202; đây chưa phải đăng nhập hoàn tất và chưa gọi SignInAsync.
- Dòng 273: nếu không cần MFA, trả UserId/email/continueUrl cho controller để lập principal và cookie.

### 3.3. MFA: challenge là bước trung gian một lần

ChallengeStore tạo ID ngẫu nhiên từ 32 byte, Base64url, lưu UserId/email/ContinueUrl và thời điểm hết hạn sau 5 phút. Store là ConcurrentDictionary trong process và được đăng ký singleton. Redeem dùng TryRemove: challenge bị lấy khỏi store ngay cả khi hết hạn; sau một lần redeem thì request lặp không dùng lại được. [AccountService.cs:46](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L46), [AccountService.cs:51](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L51), [AccountService.cs:58](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L58), [IdentityModuleExtensions.cs:212](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L212).

POST /api/v1/account/login/mfa truyền ChallengeId và Code. AccountService.VerifyLoginMfaAsync redeem challenge trước, tìm user, thử VerifyTwoFactorTokenAsync với authenticator provider; nếu không hợp lệ, thử RedeemTwoFactorRecoveryCodeAsync. Một trong hai loại mã hợp lệ là đủ; người dùng không phải nhập cả TOTP lẫn recovery code. Recovery code hợp lệ bị tiêu thụ. Sai mã, challenge hết hạn, challenge đã dùng hoặc không tìm thấy user đều trả LoginFailed. Nhánh in-memory thử lấy recovery code trước rồi mới so TOTP; thứ tự nội bộ khác nhưng ý nghĩa vẫn là hai lựa chọn thay thế. [AccountController.cs:141](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L141), [AccountService.cs:311](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L311), [AccountService.cs:325](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L325), [AccountService.cs:328](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L328), [AccountService.cs:741](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L741).

**Điểm tác động:** vì challenge bị redeem trước khi kiểm tra code, một lần nhập OTP sai cũng làm challenge đăng nhập hiện tại mất hiệu lực. Frontend cần bắt đầu lại bước credentials/challenge; cooldown phía UI không đồng nghĩa backend giữ challenge còn sống.

### 3.4. Tạo cookie ticketing_auth sau khi xác thực account

Controller gọi SignInAccountAsync chỉ khi login thường thành công hoặc MFA thành công:

~~~csharp
var userId = result.UserId ?? throw new InvalidOperationException("Cannot sign in without user id.");
var claims = new List<Claim>
{
    new Claim("sub", userId.ToString()),
    new Claim(ClaimTypes.Email, result.Email ?? fallbackEmail),
    new Claim("external_subject", (result.Email ?? fallbackEmail).Trim().ToLowerInvariant()),
    new Claim("auth_strength", mfa ? "mfa" : "password"),
    new Claim("amr", "pwd")
};
if (mfa)
{
    claims.Add(new Claim("acr", "phr"));
    claims.Add(new Claim("amr", "otp"));
}

var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "ticketing_auth"));
await HttpContext.SignInAsync("ticketing_auth", principal, new AuthenticationProperties
{
    IsPersistent = false,
    ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(30)
});
~~~

Source: [AccountController.cs:238](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L238), [AccountController.cs:257](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L257).

- Dòng 240–244: principal cần UserId; sub ở cookie ticketing_auth là Guid nội bộ của account local.
- Dòng 247: external_subject hiện được gán từ email đã xác minh hoặc fallbackEmail, lowercase/trim. Comment gọi giá trị này là server-owned, nhưng nếu result.Email null thì code dùng fallbackEmail từ request/controller; đây là điểm không khớp giữa comment và biểu thức, dù luồng Identity thường trả email đã lưu. Cần xác nhận bất biến email ở runtime/data.
- Dòng 248–255: auth_strength=password hoặc mfa là nhãn riêng của ứng dụng. amr thêm pwd; nhánh MFA còn thêm otp. acr được gán phr trong mọi nhánh MFA của method này.
- Dòng 257–262: SignInAsync chọn scheme ticketing_auth; cookie được đặt non-persistent và ticket hết hạn sau 30 phút. Cấu hình cookie handler đặt browser cookie cũng tên ticketing_auth, HttpOnly, SameSite=Lax, SecurePolicy tùy environment; SlidingExpiration bật. Vì vậy 30 phút là thời hạn ticket có thể được gia hạn bởi request qua handler phù hợp, không phải giới hạn tuyệt đối trong mọi trường hợp. [IdentityModuleExtensions.cs:179](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L179), [IdentityModuleExtensions.cs:187](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L187).

Non-persistent nghĩa là ứng dụng không yêu cầu cookie “Remember me” tồn tại qua lần mở browser mới; cookie vẫn được gửi qua nhiều request trong phiên browser hiện tại. Việc browser khôi phục session cookie sau khi đóng/mở lại phụ thuộc hành vi/cài đặt của browser. Các request BFF dùng ticketing_session không tự động đồng nghĩa với việc ticketing_auth được gia hạn vì đây là hai cơ chế xác thực riêng.

MfaChallengeStore không có cleanup job/timer trong implementation được đọc; entry hết hạn chỉ bị xóa khi có request redeem đúng challengeId. Các challenge người dùng bỏ dở có thể còn trong dictionary cho tới khi process dừng, nên cần xem xét giới hạn/lifecycle nếu login volume lớn.

### 3.5. Từ credentials sang OIDC kickoff

Sau response thành công, SPA gọi startSsoLogin và điều hướng toàn trang đến API_BASE_URL/auth/login?returnUrl=...; full navigation giúp trình duyệt theo các HTTP redirect và Set-Cookie. Đây là điểm chuyển từ JSON API đăng nhập account sang OIDC. [AuthLoginPanel.tsx:64](F:/Learn/ticketing-platform/production/frontend/src/auth/AuthLoginPanel.tsx#L64), [accountApi.ts:103](F:/Learn/ticketing-platform/production/frontend/src/auth/accountApi.ts#L103), [accountApi.ts:110](F:/Learn/ticketing-platform/production/frontend/src/auth/accountApi.ts#L110).

GET /auth/login do AuthController.Login xử lý. AuthOptions.ResolveReturnUrl chỉ chấp nhận root-relative path không bắt đầu // hoặc absolute URL phù hợp allowlist authority/path; nếu sai, endpoint trả 400 trước khi bắt đầu OIDC. Frontend đã lọc target bằng safeLocalPath, nhưng backend vẫn xác thực độc lập vì không tin giá trị client. [AuthController.cs:23](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L23), [AuthController.cs:29](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L29), [AuthOptions.cs:14](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/AuthOptions.cs#L14), [AuthOptions.cs:21](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/AuthOptions.cs#L21), [AuthOptions.cs:42](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/AuthOptions.cs#L42).

AuthController sinh PKCE verifier, challenge SHA-256, state GUID; đóng gói verifier/state/returnUrl vào OidcLoginState, bảo vệ bằng ASP.NET Data Protection rồi đặt trong cookie oidc_login (HttpOnly, SameSite=Lax, tối đa 10 phút). Sau đó redirect trình duyệt đến /connect/authorize với client_id, redirect_uri, response_type=code, scopes, state và code_challenge_method=S256. [AuthController.cs:36](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L36), [AuthController.cs:39](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L39), [AuthController.cs:46](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L46), [AuthController.cs:58](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L58), [AuthController.cs:61](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L61), [AuthController.cs:69](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L69), [SessionStore.cs:216](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L216), [SessionStore.cs:222](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L222), [SessionStore.cs:241](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L241).

### 3.6. OpenIddict authorization request và cookie ticketing_auth

Route GET /connect/authorize thuộc OpenIddictController.Authorize. HttpContext.GetOpenIddictServerRequest() lấy request OIDC mà middleware OpenIddict đã tạo từ HTTP request hiện tại (query/validated protocol parameters); controller không tự khởi tạo request này. Dòng kế tiếp gọi AuthenticateAsync("ticketing_auth") để đọc principal từ cookie account vừa tạo. [OpenIddictController.cs:15](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L15), [OpenIddictController.cs:21](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L21), [OpenIddictController.cs:23](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L23).

Nếu ticketing_auth thiếu/hết hạn/không hợp lệ, controller không phát authorization code. Nó cố đọc cookie oidc_login, so state với request, khôi phục returnUrl đã kiểm tra rồi chuyển browser về SPA /auth?redirect=... để đăng nhập lại. Nếu principal hợp lệ, OpenIddictController chọn external_subject trước rồi mới sub làm OIDC subject, copy claims cần thiết, scopes/resource và trả SignIn theo OpenIddict server scheme. OpenIddict/framework xử lý phần giao thức phát authorization code và redirect callback; controller không tự tạo code. [OpenIddictController.cs:24](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L24), [OpenIddictController.cs:29](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L29), [OpenIddictController.cs:34](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L34), [OpenIddictController.cs:55](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L55), [OpenIddictController.cs:61](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L61), [OpenIddictController.cs:85](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L85), [OpenIddictController.cs:104](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L104).

### 3.7. Callback kiểm tra state, rồi đổi authorization code

Trình duyệt quay lại GET /auth/callback?code=...&state=... và gửi cookie oidc_login. Callback từ chối nếu thiếu code, thiếu cookie, cookie không giải mã được hoặc state khác. Chỉ sau các guard này mới gọi ExchangeCodeForSessionAsync với code, callbackUri và verifier đã bảo vệ trong cookie. [AuthController.cs:75](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L75), [AuthController.cs:81](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L81), [AuthController.cs:86](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L86), [AuthController.cs:94](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L94), [AuthController.cs:101](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L101), [AuthController.cs:109](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L109).

SessionService dùng named HttpClient oidc lấy .well-known/openid-configuration, rồi POST token endpoint với grant_type=authorization_code, code, redirect_uri, client_id và code_verifier. client_secret chỉ gửi nếu cấu hình có giá trị. Nếu có client_secret, access token và introspection endpoint thì mới gọi introspection; đây không phải bước luôn chạy. Không có refresh_token thì log warning nhưng luồng vẫn tiếp tục nếu có dữ liệu token tối thiểu cần thiết. [IdentityModuleExtensions.cs:384](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L384), [SessionService.cs:56](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L56), [SessionService.cs:62](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L62), [SessionService.cs:79](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L79), [SessionService.cs:95](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L95), [SessionService.cs:100](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L100), [SessionService.cs:509](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L509).

### 3.8. Tạo/đối chiếu user, kiểm tra status và tạo session

SessionService đọc sub từ id_token nếu có, nếu không thử access_token; email/display name được đọc từ id_token. Code helper giải mã payload JWT để đọc JSON claim nhưng bản thân helper không kiểm tra chữ ký JWT. Comment của service đặt ranh giới tin cậy ở token nhận từ token endpoint/refresh; introspection access token chỉ chạy theo điều kiện đã nêu. Đây là cách triển khai hiện tại cần được hiểu rõ khi đánh giá issuer/config, không phải khẳng định helper tự validate token. [SessionService.cs:107](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L107), [SessionService.cs:110](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L110), [SessionService.cs:568](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L568), [SessionService.cs:570](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L570), [SessionService.cs:592](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L592).

PostgresUserProvisioningService chuẩn hóa email lowercase/trim, tìm theo external_subject trước, rồi có thể adopt user theo email, cuối cùng insert user mới active với external_subject duy nhất. Đây là một write side effect có thể xảy ra trong callback trước khi phiên được lưu. Nhánh PostgreSQL thao tác trên users; nhánh InMemory dùng store trong bộ nhớ. [UserProvisioningService.cs:52](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L52), [UserProvisioningService.cs:67](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L67), [UserProvisioningService.cs:79](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L79), [UserProvisioningService.cs:93](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L93), [UserProvisioningService.cs:159](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L159).

Tiếp theo SessionService kiểm tra status: banned/disabled thì thu hồi các phiên của user rồi trả Forbidden; locked còn trong hạn thì trả UserLocked; locked hết hạn được dọn bởi status service; nếu cho phép thì ghi last_login_at/reset failed count. Sau đó sinh SessionId mới, đặt AuthStrength thành oidc, giữ token trong SessionData và tính ExpiresAt bằng now + max(expires_in - 30 giây, 60 giây). [SessionService.cs:318](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L318), [SessionService.cs:320](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L320), [SessionService.cs:327](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L327), [UserStatusService.cs:105](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserStatusService.cs#L105), [UserStatusService.cs:128](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserStatusService.cs#L128), [UserStatusService.cs:148](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserStatusService.cs#L148), [SessionService.cs:115](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L115), [SessionService.cs:125](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L125).

PostgresSessionStore ghi session row với id_hash của SessionId, user/external subject/auth strength, expires_at và các token được Data Protection bảo vệ. PK của row (id) là Guid khác với SessionId trong cookie; browser chỉ được nhận secret thô SessionId, database truy vấn theo hash. Store GetAsync băm secret nhận từ cookie, tìm row, loại phiên đã revoke hoặc hết hạn, rồi giải mã token. [SessionStore.cs:82](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L82), [SessionStore.cs:87](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L87), [SessionStore.cs:109](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L109), [SessionStore.cs:115](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L115), [SessionStore.cs:123](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L123), [SessionStore.cs:136](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L136), [SessionStore.cs:144](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L144).

### 3.9. Tạo cookie BFF session

Chỉ sau khi ExchangeCodeForSessionAsync trả SessionData, callback gửi ticketing_session = session.SessionId với HttpOnly, SameSite=Lax và Expires=Session.ExpiresAt; sau đó xóa oidc_login và redirect về returnUrl. Secure được đặt theo Request.IsHttps; khác với cấu hình ticketing_auth dùng SecurePolicy Always ngoài Development. Cần kiểm tra forwarded headers/TLS termination của môi trường triển khai để Request.IsHttps phản ánh HTTPS đúng. Callback không xóa ticketing_auth, nên cookie đó có thể còn đến khi hết hạn/đăng xuất. [AuthController.cs:111](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L111), [AuthController.cs:119](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L119), [AuthController.cs:121](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AuthController.cs#L121), [IdentityModuleExtensions.cs:184](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/IdentityModuleExtensions.cs#L184).

Trong request tiếp theo, SessionAuthenticationMiddleware đọc ticketing_session, gọi SessionService.GetSessionAsync, dựng principal và gán context.User. Các request API thông thường dùng cookie BFF này; ticketing_auth chủ yếu giúp authorization server nhận ra phiên đăng nhập account khi xử lý /connect/authorize hoặc một lần SSO tiếp theo còn hiệu lực. Hai cookie không thay thế nhau. [SessionAuthenticationMiddleware.cs:19](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/SessionAuthenticationMiddleware.cs#L19), [SessionAuthenticationMiddleware.cs:21](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/SessionAuthenticationMiddleware.cs#L21), [SessionAuthenticationMiddleware.cs:26](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/SessionAuthenticationMiddleware.cs#L26), [SessionAuthenticationMiddleware.cs:35](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/SessionAuthenticationMiddleware.cs#L35).

## 4. Bảng dữ liệu đi xuyên luồng

| Dữ liệu | Nguồn / kiểu | Kiểm tra hoặc biến đổi | Dùng ở đâu / lưu ở đâu |
|---|---|---|---|
| email | Người dùng nhập; string | Frontend trim; backend trim + Identity NormalizeEmail; local external_subject lowercase email | Tìm account; claim email; ở local flow còn được dùng làm OIDC subject. |
| password | Người dùng nhập; string | CheckPasswordAsync với Identity hash; không log credential | Chỉ xác minh tại login account; không lưu trong session. |
| continueUrl | SPA redirect path; string | safeLocalPath ở SPA; controller chỉ nhận relative path bắt đầu / và không bắt đầu // | Lưu tạm trong MFA challenge/response, dùng làm đường dẫn SPA trước kickoff. |
| challengeId | Server sinh 32 byte ngẫu nhiên, Base64url | Store kiểm tra có tồn tại, chưa hết hạn; TryRemove làm một lần | Tra challenge UserId/email/continueUrl trong process. |
| code MFA | Người dùng nhập; string | Verify TOTP; nếu thất bại thử recovery code; recovery hợp lệ bị tiêu thụ | Bằng chứng yếu tố thứ hai; không đưa vào session/token. |
| XSRF-TOKEN / X-XSRF-TOKEN | Backend bootstrap cookie và frontend header | CsrfMiddleware so sánh và kiểm origin/referer | Chống CSRF cho POST; khác ticketing_auth và ticketing_session. |
| sub trong ticketing_auth | Server tạo từ account Guid | Không lấy trực tiếp từ body; là định danh account nội bộ ở bước này | AuthenticateAsync đọc principal; OpenIddict sau đó chọn external_subject làm OIDC sub. |
| external_subject | Local account lấy từ email lowercase; claim string | OpenIddict ưu tiên claim này; provisioning đối chiếu theo external_subject | OIDC subject và khóa liên kết user ở users. Email làm subject có rủi ro đổi định danh nếu email đổi. |
| auth_strength | Ứng dụng gán password/mfa; sau đó SessionData dùng oidc | Claim tùy biến; AuthenticationStrengthEvaluator không dùng field này để kết luận strong | BFF session lưu auth_strength riêng; policy strong đọc acr/amr. |
| amr | Server gán nhiều claim: pwd và có thể otp | Evaluator so các giá trị với MfaOptions.MfaAmrValues | Truyền qua OpenIddict token; dùng trong đánh giá MFA. |
| acr | Server gán phr ở nhánh MFA | Evaluator so với VerifiedAcrValues; mặc định gồm phr | Dùng trong policy strong; ngữ nghĩa phr cần đúng với phương thức thật. |
| state | Server sinh GUID | Bảo vệ trong oidc_login và đối chiếu với query state tại authorize/callback | Liên kết browser redirect với transaction OIDC; không phải idempotency key. |
| code_verifier / code_challenge | Verifier ngẫu nhiên phía server; challenge SHA-256 | Verifier được Data Protection bảo vệ trong oidc_login; token endpoint kiểm PKCE | Ngăn bên không có verifier đổi authorization code. |
| authorization code | OpenIddict/framework phát khi authorize thành công | Callback cần code; token endpoint đổi code với verifier và redirect_uri | Dùng một lần theo xử lý authorization-code của server; không phải cookie session. |
| access/refresh/ID token | Token endpoint trả về | Subject/claims được đọc; introspection chỉ chạy theo điều kiện secret + access + endpoint | Lưu ở session store phía server, được Data Protection bảo vệ; không trả về cho SPA. |
| UserId | Guid nội bộ, lấy/tạo từ users | Provisioning theo external_subject/email; status service kiểm tra | Gắn vào SessionData và principal ứng dụng. |
| SessionId | Server sinh secret ngẫu nhiên | Browser giữ raw secret; Postgres lưu id_hash | Giá trị cookie ticketing_session; dùng tra session. |
| sessions.id | Server sinh Guid riêng cho row | Tạo ở SaveAsync; không phải SessionId | Primary row identifier; không gửi vào browser. |
| id_hash | Hash SessionId | Hash lại ở save/get | Dùng tìm record mà không lưu secret cookie dạng raw. |
| expires_in / ExpiresAt | Token endpoint trả expires_in, mặc định code dùng 300 nếu thiếu | Session hết hạn theo max(expires_in-30, 60) giây | ExpiresAt ghi vào session row và cookie. |
| X-Correlation-ID | Frontend tạo UUID nếu chưa có | Phạm vi một API request, không gắn định danh người dùng | Truy vết log/request; không thay state hay idempotency. |
| Idempotency-Key | Không thấy trong luồng login này | Không thấy cơ chế idempotency nghiệp vụ riêng cho callback | state/PKCE không phải idempotency; retry callback cần dựa hành vi code exchange của OpenIddict. |

Nguồn định nghĩa các trường session: [SessionService.cs:9](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L9), [SessionStore.cs:87](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L87), [InitialIdentitySchema.cs:87](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/20260815095951_InitialIdentitySchema.cs#L87), [InitialIdentitySchema.cs:99](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Migrations/20260815095951_InitialIdentitySchema.cs#L99).

## 5. Giải nghĩa claims và các điểm cần xem lại

| Claim | Ý nghĩa ở đây |
|---|---|
| sub | Subject của principal. Trong ticketing_auth là Guid user nội bộ; khi OpenIddict phát token, controller ưu tiên external_subject. Khi session dựng principal, code giữ OIDC sub dưới external_subject rồi thay sub bằng internal UserId cho các API dùng. |
| external_subject | Khóa danh tính từ issuer. Với local account hiện đang là email lowercase; không đồng nhất với UserId nội bộ. |
| auth_strength | Nhãn ứng dụng password/mfa ở cookie đầu vào, nhưng session sau OIDC đặt trường SessionData.AuthStrength = oidc. Evaluator không đọc claim này. |
| amr | Authentication Methods References: các phương thức dùng trong lần xác thực. RFC 8176 mô tả đây là JSON array các phương thức; pwd là password, otp là one-time password. Source biểu diễn thành nhiều claims cùng tên amr, có thể được phát thành nhiều giá trị. |
| acr | Authentication Context Class Reference: lớp/ngữ cảnh đảm bảo xác thực, không phải danh sách các phương thức. Giá trị phr trong OpenID Connect EAP nghĩa là phishing-resistant. |

**Vấn đề được nêu trong Ask in side chat:** nhánh MFA account hiện thêm acr=phr, kể cả khi yếu tố thứ hai là TOTP thủ công hoặc recovery code. MfaOptions mặc định cũng coi phr là VerifiedAcrValue và otp là một MfaAmrValue; AuthenticationStrengthEvaluator dùng phép OR giữa acr hợp lệ và amr hợp lệ. Vì vậy nhánh OTP được coi là strong theo policy, nhưng gắn acr=phr có thể khẳng định sai mức chống phishing. NIST nêu OTP phải nhập thủ công không được xem là phishing-resistant vì output không gắn với đúng session; OpenID Connect EAP định nghĩa phr là phishing-resistant. Nếu mục tiêu chỉ là xác thực nhiều yếu tố, cần phân biệt “MFA đã hoàn tất” với “phishing-resistant”; cần quyết định/kiểm tra cấu hình issuer và policy trước khi thay đổi code. [AccountController.cs:251](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L251), [MfaOptions.cs:20](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/MfaOptions.cs#L20), [MfaOptions.cs:28](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/MfaOptions.cs#L28), [MfaOptions.cs:36](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/MfaOptions.cs#L36), [AuthenticationStrengthEvaluator.cs:34](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/AuthenticationStrengthEvaluator.cs#L34), [RFC 8176](https://www.rfc-editor.org/rfc/rfc8176.html), [OpenID Connect EAP ACR Values](https://openid.net/specs/openid-connect-eap-acr-values-1_0.html), [NIST SP 800-63B](https://pages.nist.gov/800-63-4/sp800-63b.html).

Các phân biệt quan trọng:

1. ticketing_auth: cookie xác thực phía authorization server sau bước account credentials/MFA. /connect/authorize đọc cookie này để biết người dùng đã đăng nhập. Sau callback thành công, callback không xóa cookie; nó còn tác dụng cho authorize/SSO tiếp theo cho tới khi hết hạn hoặc sign-out.
2. oidc_login: cookie tạm chứa trạng thái OIDC được bảo vệ: verifier, state, returnUrl. Không phải cookie xác thực tài khoản hoặc BFF session.
3. ticketing_session: cookie BFF chứa secret session opaque; middleware dùng secret tra store phía server. Đây là cookie dùng cho request API ứng dụng thông thường.
4. auth_strength claim và SessionData.AuthStrength: cùng tên khái niệm rộng nhưng giá trị/đích dùng khác nhau. Evaluator đọc acr/amr, không đọc auth_strength.
5. UserId Guid, OIDC subject, sessions.id, SessionId thô trong cookie và id_hash đều là dữ liệu khác nhau.

## 6. Nhánh lỗi, dữ liệu ghi và ranh giới transaction

| Tình huống | Phản hồi/nhánh | Side effect đã có thể xảy ra |
|---|---|---|
| Sai mật khẩu | 401 LoginFailed trung tính | AccessFailedAsync tăng bộ đếm; có thể tiến tới lockout. |
| User không tồn tại, email chưa confirm, đang lockout | 401 LoginFailed | Không tiết lộ nguyên nhân riêng cho client. |
| CSRF/origin không hợp lệ | Từ chối trước Controller theo cấu hình middleware | LoginAsync chưa chạy. |
| continueUrl sai | 400 ở AccountController | Không xác minh password. |
| MFA cần thiết | 202, trả challengeId | Challenge 5 phút được giữ trong process; chưa có ticketing_auth. |
| MFA sai/hết hạn/dùng rồi | 401 LoginFailed | Challenge đã bị redeem; recovery code chỉ bị tiêu thụ khi hợp lệ. |
| returnUrl không allowlist | 400 ở GET /auth/login | Chưa tạo oidc_login hoặc redirect authorize. |
| /connect/authorize không có ticketing_auth hợp lệ | Redirect về SPA login | Không có authorization code; giữ target chỉ khi state cookie hợp lệ. |
| Callback thiếu code/cookie hoặc sai state | 400 ValidationError | Chưa gọi token endpoint. |
| Token endpoint lỗi/timeout, parse lỗi, store lỗi | Exception thường được map thành 502; BaseException giữ status/error code | Timeout không chứng minh issuer chưa xử lý code. Retry có thể gặp code đã dùng. |
| User banned/disabled | Thu hồi phiên hiện có rồi 403 UserBlocked | User provisioning có thể đã được cập nhật trước khi kiểm tra status. |
| User đang locked | 403 UserLocked | Chưa tạo session mới; khóa hết hạn có thể được reset khi kiểm tra. |
| Thiếu refresh_token | Warning, nhưng có thể tiếp tục tạo session | Không bảo đảm khả năng refresh về sau. |

Các lệnh provisioning, ghi last_login/status và lưu session được gọi tuần tự qua các service/store; Postgres implementation mở các kết nối riêng. Không thấy transaction bao trùm token request + user provisioning + status write + session save. Nếu bước sau lỗi, bước ghi trước đó có thể còn lại; ví dụ user vừa được tạo hoặc last_login được cập nhật nhưng session chưa được lưu. Không có queue/outbox trong đường callback này. [UserProvisioningService.cs:64](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L64), [UserStatusService.cs:150](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserStatusService.cs#L150), [SessionStore.cs:84](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L84).

### Cạnh tranh và khả năng retry

- MfaChallengeStore singleton nhưng là ConcurrentDictionary trong từng process; nhiều replica không chia sẻ challenge. Nếu POST MFA vào replica khác replica nhận password, challenge có thể bị coi là không tồn tại. Cần sticky routing hoặc store dùng chung để bảo đảm multi-replica.
- Cookie oidc_login chỉ có một tên cookie cho browser. Nếu hai tab khởi tạo OIDC cùng lúc, lần kickoff sau có thể ghi đè state/verifier của lần trước; callback tab trước có thể gặp state mismatch.
- Không có idempotency key/callback record riêng được thấy trong luồng. Authorization code và state/PKCE phục vụ mục đích giao thức, không tương đương idempotency. Nếu token exchange thành công nhưng response/cookie không tới browser, có thể có session orphan; việc replay code cần xác nhận hành vi OpenIddict/runtime.
- Unique external_subject và ON CONFLICT giảm xung đột tạo user theo subject trong PostgreSQL; không tạo transaction xuyên token endpoint và session store. [UserProvisioningService.cs:93](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L93), [SessionStore.cs:95](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/SessionStore.cs#L95).
- Session expiry theo công thức max(expires_in-30, 60). Nếu provider trả expires_in rất ngắn dưới 60 giây, session cookie có thể tồn tại lâu hơn thời hạn access token; cần xác nhận ý định với chính sách refresh/token expiry. [SessionService.cs:125](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L125).

## 7. Đối chiếu sequence UC01-08 với implementation

| Phần sequence | Implementation thực tế | Đánh giá |
|---|---|---|
| UI/actor mở login | SPA AuthLoginPanel gọi POST account login trước; rồi full navigation đến /auth/login | Phần credentials/MFA là tiền điều kiện ghi chú trong diagram, không phải messages chính của UC01-08. Tài liệu này bổ sung để người đọc thấy toàn luồng. |
| GET /auth/login | AuthController validate returnUrl, sinh PKCE/state, ghi oidc_login, redirect authorize | Khớp source. |
| GET /connect/authorize | OpenIddict request được framework gắn vào HttpContext; controller authenticate ticketing_auth; không có thì đưa về SPA login | Khớp source; cần hiểu authorize request đến từ HTTP protocol redirect do kickoff tạo. |
| OpenIddict phát code/redirect callback | Controller trả SignIn theo OpenIddict scheme; framework xử lý protocol | Khớp ở ranh giới framework; diagram cần ghi participant/framework nếu hiện đang gộp vào server. |
| GET /auth/callback | Guard code/cookie/state, rồi gọi SessionService | Khớp source. |
| Discovery/token exchange | Named HttpClient lấy metadata và đổi code bằng verifier | Khớp; introspection chỉ chạy khi đủ điều kiện cấu hình, không phải luôn chạy. |
| Parse claims | Helper đọc JWT payload JSON | Diagram có thể giản lược; cần ghi chú đây không phải helper verify signature. |
| Provision/status/session store | DI có PostgreSQL hoặc in-memory tùy cấu hình; TRACEABILITY hiện ghi Postgres mapping như một lựa chọn | Diagram/trace cần đánh dấu môi trường hoặc implementation, tránh hiểu PostgreSQL luôn dùng. |
| Set-Cookie ticketing_session | Chỉ xảy ra sau SessionService lưu session thành công; xóa oidc_login rồi redirect returnUrl | Khớp source. |
| ticketing_auth | Là precondition account credentials/MFA; callback không xóa nó | Phải tiếp tục phân biệt với ticketing_session, vốn là kết quả BFF của UC01-08. |

Sơ đồ hiện ghi tiền điều kiện ticketing_auth đã được thiết lập sau credentials/MFA; điều này phù hợp với ranh giới use case, còn yêu cầu hiện tại mở rộng tài liệu từ đầu bước đăng nhập. [seq-UC01-08.drawio:89](F:/Learn/ticketing-platform/docs/diagrams/sequence/by-usecase/seq-UC01-08.drawio#L89), [TRACEABILITY.md:299](F:/Learn/ticketing-platform/docs/diagrams/sequence/TRACEABILITY.md#L299).

## 8. Tình huống tự kiểm chứng

Các ví dụ dưới đây là kế hoạch runtime, chưa thực thi. Dùng BASE_URL, email, password, code và ID giả; không dùng secret thật và không gọi provider tiền thật.

| Tình huống | Kích hoạt | Quan sát cần xác nhận |
|---|---|---|
| Thành công không MFA | Mở SPA → POST login với CSRF hợp lệ → theo redirect OIDC | Response 200 và Set-Cookie ticketing_auth; /auth/login đặt oidc_login; callback thành công đặt ticketing_session; row session lưu hash, token ciphertext và expiry. |
| MFA TOTP thành công | Account có MFA; POST login, rồi POST login/mfa bằng challengeId/TOTP hợp lệ | Login đầu trả 202; MFA trả 200; cookie ticketing_auth chỉ xuất hiện sau MFA; sau OIDC có ticketing_session. |
| Recovery code | Như trên, dùng recovery code chưa tiêu thụ | Callback thành công; thử dùng lại code phải thất bại. |
| Password sai | POST login sai password | 401 generic; bộ đếm sai tăng; không tạo challenge/cookie đăng nhập. |
| OTP sai | POST MFA sai code | 401; challenge bị tiêu thụ; retry cùng challenge thất bại. |
| Unsafe redirect | continueUrl //host hoặc returnUrl ngoài allowlist | POST login/login kickoff bị 400 ở tầng tương ứng; không theo redirect ngoài origin. |
| Callback bị sửa | Bỏ oidc_login, sửa state hoặc protected cookie | 400 trước token exchange; không tạo session. |
| Token endpoint timeout | Cho token endpoint chậm/timeout trong môi trường thử nghiệm | Quan sát 502/log; xác minh code có thể đã được redeem ở issuer hay chưa trước khi retry. |
| Callback/tab song song | Hai tab cùng kickoff rồi hoàn tất khác thứ tự | Kiểm tra cookie oidc_login bị ghi đè và state mismatch. |
| Multi-replica MFA | Login và MFA được route tới hai replica khác nhau | Challenge memory local có thể không tìm thấy ở replica thứ hai. |
| Cookie BFF kế tiếp | Sau Set-Cookie ticketing_session gọi endpoint session/API cần xác thực | Middleware tra store và đặt principal; không cần gửi ticketing_auth cho API BFF thông thường. |

Có test source liên quan nhưng lượt này không chạy test: OpenIddictLoginRoutingTests, SessionServiceIntrospectionTests, SessionServiceLifecycleTests, AuthenticationStrengthTests, AccountRegistrationTests. Các test/fake không tự chứng minh cấu hình triển khai hoặc hành vi nhiều replica; runtime cần kiểm thử riêng.

## 9. Quy tắc và câu trả lời từ Ask in side chat

- MFA là “TOTP hoặc recovery code”: backend thử TOTP trước trong AccountService/Postgres, sau đó thử redeem recovery code; in-memory thử recovery trước rồi TOTP. Chỉ cần một loại đúng.
- Challenge gắn với lượt đăng nhập, sống tối đa 5 phút và bị tiêu thụ khi redeem; mã sai cũng làm challenge đó không dùng lại được.
- auth_strength=password/mfa là nhãn ứng dụng; amr thể hiện các phương thức đã dùng; acr thể hiện ngữ cảnh/lớp xác thực. Trong evaluator hiện tại quyết định strong đến từ acr/amr.
- ticketing_auth giúp authorization server nhận ra account đã đăng nhập khi xử lý /connect/authorize. Sau OIDC, API ứng dụng dựa vào ticketing_session; callback không tự xóa ticketing_auth nên cookie auth có thể còn hữu ích ở lần SSO sau.
- OpenIddict request được tạo từ HTTP request OIDC hiện tại sau khi OpenIddict middleware xử lý endpoint, rồi controller lấy bằng GetOpenIddictServerRequest(); ticketing_auth được đọc riêng qua AuthenticateAsync.
- Đánh giá nguồn hiện tại: acr=phr ở TOTP/recovery branch cần xem lại theo mục 5; email làm local external_subject cần cân nhắc ổn định định danh; comment server-owned ở claim external_subject chưa hoàn toàn khớp fallbackEmail; MfaChallengeStore cần giải pháp chia sẻ nếu chạy nhiều replica.

## 10. Kết luận

1. Chuỗi thực thi từ browser là credentials API → MFA nếu bật → cookie ticketing_auth → GET /auth/login → GET /connect/authorize → GET /auth/callback → token exchange → user/status/session store → cookie ticketing_session.
2. ticketing_auth, oidc_login và ticketing_session có vai trò khác nhau; chỉ ticketing_session là bí mật phiên BFF dùng để tra session trong API request sau callback.
3. Cookie không chứa access/refresh/ID token; PostgreSQL lưu hash session secret và token đã Data Protection bảo vệ.
4. Các vấn đề ưu tiên xác minh là ý nghĩa acr=phr với OTP/recovery code, nguồn external_subject/email và tính phân tán của MFA challenge.
5. Cần runtime kiểm tra forwarded HTTPS, cấu hình issuer/introspection, trạng thái code khi timeout, callback replay/concurrent tabs, expiry và multi-replica. Chưa có xác nhận runtime trong tài liệu này.

