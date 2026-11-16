# UC01-08 — Đăng nhập qua OpenIddict và tạo phiên BFF

## 1. Tóm tắt chức năng

Luồng OIDC bắt đầu bằng PKCE/state, dùng cookie bảo vệ login state, đi qua OpenIddict authorize và quay lại callback. Callback đổi code lấy identity/session, lưu BFF session ở public.sessions rồi đặt ticketing_session cookie và redirect về returnUrl đã kiểm tra. Authorization/token store của OpenIddict thuộc schema auth; provider/network failure không tạo session hợp lệ.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC01-08 |
| Name | Đăng nhập qua OpenIddict và tạo phiên BFF |
| Description | OIDC authorization callback đổi thành BFF session. |
| Actors | Người dùng chưa đăng nhập; OpenIddict/identity provider. |
| Priority | Must have |
| Trigger | GET /auth/login → GET /connect/authorize → GET /auth/callback |
| Preconditions | Client, issuer, callback URI và redirect policy được cấu hình. |
| Postconditions | BFF session được lưu; ticketing_session cookie được set. |
| Basic flow | Sinh verifier/challenge/state → set protected cookie → authorize → callback kiểm tra cookie/state/code → exchange code → find/create public user → persist session → redirect. |
| Alternative flow | ReturnUrl an toàn được giữ lại; nếu thiếu thì dùng /. |
| Exception flow | ReturnUrl/state/code/cookie sai: 400; token exchange/provider lỗi: 502 hoặc lỗi provider. |
| Business rules | PKCE S256; oidc_login cookie HttpOnly, SameSite=Lax, tối đa 10 phút; session cookie hết hạn theo session. |
| Non-functional requirements | Code verifier không nằm trên URL; token trong session store mã hóa. |

## 3. Sequence diagram

![UC01-08 — Đăng nhập qua OpenIddict và tạo phiên BFF](../diagrams/sequence/by-usecase/seq-UC01-08.png)

File chỉnh sửa: [seq-UC01-08.drawio](../diagrams/sequence/by-usecase/seq-UC01-08.drawio).

## 4. Bảng dữ liệu liên quan

### public.sessions
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| id_hash | text | NOT NULL, UNIQUE; hash session id |
| user_id, guest_id | uuid NULL | CHECK yêu cầu đúng một owner |
| external_subject | text NULL | Subject từ provider |
| auth_strength | text | NOT NULL, DEFAULT oidc |
| access_token_encrypted, refresh_token_encrypted, id_token_encrypted | text NULL | Token được mã hóa |
| csrf_token_hash | text NULL | Hash CSRF token |
| expires_at | timestamptz | NOT NULL |
| revoked_at | timestamptz NULL | NULL khi chưa thu hồi |
| last_seen_at, created_at | timestamptz | NOT NULL |
| row_version | integer | NOT NULL, DEFAULT 1 |
| Index | — | Unique id_hash; partial indexes phục vụ session active và user |

### public.users
| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| id | uuid | PK |
| external_subject | text | NOT NULL, UNIQUE |
| email, display_name | text NULL | Hồ sơ người dùng |
| status | text | NOT NULL, DEFAULT active; CHECK active/locked/banned/disabled/pending |
| security_stamp | text NULL | Stamp bảo mật mirror |
| locked_until | timestamptz NULL | Hạn khóa |
| lock_reason, ban_reason | text NULL | Lý do khóa/cấm |
| failed_login_count | integer | NOT NULL, DEFAULT 0 |
| last_failed_login_at, last_login_at | timestamptz NULL | Thời điểm đăng nhập |
| row_version | integer | NOT NULL, DEFAULT 1 |
| created_at, updated_at | timestamptz | NOT NULL; updated_at DEFAULT now() |

### auth.openiddict_applications / auth.openiddict_authorizations / auth.openiddict_tokens
OpenIddict EF store quản lý các bản ghi application, authorization và token trong schema auth. Callback dùng store để tra application/authorization, xác thực và đổi authorization code thành token; các cột protocol do OpenIddict quản lý. Mapping cột chi tiết theo migrations/package hiện tại: **Cần xác nhận** nếu cần đối soát đến từng trường.

## 5. Mapping hành động người dùng và database

### 5.1 Khởi tạo login → GET /auth/login

- Handler: AuthController.Login.
- Access: Anonymous.
- Request: query returnUrl?.
- Response: 302 tới configured authorize endpoint và oidc_login cookie.
- Lỗi: 400 nếu returnUrl không an toàn.
- Đọc/ghi: không DML; sinh PKCE verifier/challenge/state và protected cookie.

    -- Không có truy vấn hay DML database ở bước này.

- Transaction/lock/rollback: không có database transaction.

### 5.2 Authorize → GET /connect/authorize

- Handler: OpenIddict server endpoint.
- Access: OIDC protocol validation.
- Request: client_id, redirect_uri, response_type, scope, state, code_challenge.
- Response: protocol redirect/sign-in.
- Lỗi: validation/correlation errors do OpenIddict.
- Đọc/ghi: OpenIddict application/authorization/token records trong auth schema khi protocol yêu cầu.
-- OpenIddict validates the client/authorization request and reads protocol data through its configured EF store; SQL is provider-generated.
    -- Authorization/token persistence do OpenIddict store quản lý.

- Transaction/lock/rollback: transaction theo OpenIddict store; không có transaction nghiệp vụ riêng trong controller.

### 5.3 Callback và tạo session → GET /auth/callback

- Handler: AuthController.Callback → SessionService.ExchangeCodeForSessionAsync.
- Access: callback cookie/state validation.
- Request: code/state query và oidc_login cookie.
- Response: 302 returnUrl; ticketing_session cookie.
- Lỗi: 400 thiếu code/cookie hoặc sai state; 502 token exchange/provider failure.
- Đọc/ghi: exchange code; resolve/create public user theo subject; INSERT public.sessions với id_hash và encrypted token fields.

    INSERT INTO public.sessions (id,id_hash,user_id,external_subject,auth_strength,access_token_encrypted,refresh_token_encrypted,id_token_encrypted,expires_at,created_at)
    VALUES (@id,@hash,@user,@subject,@strength,@access,@refresh,@id_token,@expires,now());

- Transaction/lock/rollback: save của session store; transaction boundary chung với profile resolution cần xác nhận.
