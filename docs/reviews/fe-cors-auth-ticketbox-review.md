# Rà soát & sửa lỗi: Header trùng lặp · Redesign UI · CORS + 403 (PATCH)

- **Worktree:** `greeting-response-handler`
- **Phạm vi:** Frontend `production/frontend` (React 18 + Vite), Backend `production/backend` (ASP.NET Core 9 modular monolith), Keycloak realm export `infra/keycloak/realm-export.json`
- **Ngày:** 2026-08-17

---

## 1. Nhiệm vụ 1 — Header render trùng lặp

### Nguyên nhân gốc rễ

App dùng **state-routing** (không có React Router): `App()` trong
`production/frontend/src/main.tsx` render **luôn** một `<header className="topbar">`
(Home/Map/Admin/Auth + Login/Logout) cho **mọi** route, **và** — khi vào route
`admin` — còn render tiếp `AdminLayout` (`src/layouts/admin/index.tsx`) vốn **tự**
render thêm `NavbarAdmin` (`src/components/navbar/NavbarAdmin.tsx`) bên trong
`.admin-main`. Kết quả: trên trang admin có **2 header xếp chồng** (topbar công
khai + thanh header của admin console), khiến các mục Home/Map/Auth… hiện trùng.

Không liên quan StrictMode: StrictMode chỉ double-invoke render (dev), không tạo
DOM trùng. Đây là mount 2 lần thật trong cây layout.

### Fix (đã áp dụng)

`src/main.tsx` — tái cấu trúc:
- Trang công khai (`home`, `map`, `auth`): render **1 Header duy nhất**
  (`components/ticketbox/Header.tsx`) + nội dung trang + **1 Footer duy nhất**
  (`components/ticketbox/Footer.tsx`).
- Route `admin`: render **chỉ** `AdminLayout` (chrome riêng của console: sidebar +
  `NavbarAdmin` + `FooterAdmin`), **không** render header/footer công khai.
- Bỏ hẳn `.topbar` cũ (đã xoá style tương ứng trong `src/styles.css`).

Kết quả: mọi trang có đúng 1 header; Home/Map/Auth không còn lặp.

---

## 2. Nhiệm vụ 2 — Redesign UI theo phong cách ticketbox.vn

### Nguyên tắc

- **Không copy** nội dung/hình ảnh của ticketbox.vn — chỉ tham khảo pattern bố
  cục (header tìm kiếm ở giữa, hero carousel, card sự kiện, chip lọc, footer nhiều
  cột). Toàn bộ nội dung tiếng Việt và ảnh minh hoạ đều là **tài sản của repo**
  (`src/assets/img/nfts|profile/*.png`).
- **Giữ nhất quán hệ thống hiện có**: dự án **không dùng** Tailwind/MUI/Chakra
  (xác minh `package.json` — chỉ react, react-dom, konva, vite). Phần lớn UI là
  plain CSS + CSS variables → component mới cũng viết bằng **plain CSS** trong
  `src/components/ticketbox/ticketbox.css` (tiền tố `tb-`), không trộn thư viện.

### Component mới (tái sử dụng)

| File | Vai trò |
|---|---|
| `src/components/ticketbox/Header.tsx` | Logo trái · tìm kiếm giữa · nút “Tạo sự kiện” + Đăng nhập/Đăng ký/avatar phải; sticky; mobile có search row riêng |
| `src/components/ticketbox/Footer.tsx` | Footer 4 cột (brand + mạng xã hội, sự kiện, hỗ trợ/chính sách, liên hệ) |
| `src/components/ticketbox/SearchBar.tsx` | Ô tìm kiếm dạng pill, controlled |
| `src/components/ticketbox/EventCard.tsx` | Card: ảnh 16:9, badge danh mục, chip ngày, tên, địa điểm, “Giá vé từ…”, hover scale + shadow |
| `src/components/ticketbox/EventCarousel.tsx` | Hero carousel: ảnh lớn, overlay gradient, CTA “Mua vé ngay”, auto-play 6s (pause khi hover), mũi tên + dots |
| `src/components/ticketbox/CategoryFilter.tsx` | Chip filter generic (dùng cho cả danh mục lẫn thành phố) |
| `src/home/HomePage.tsx` + `home.css` | Trang chủ: hero + lọc danh mục/thành phố + grid sự kiện + band CTA “Tạo sự kiện” |
| `src/home/eventsData.ts` | Dữ liệu demo 10 sự kiện (nội dung riêng của dự án) |

Bảng màu: accent **cam** `#f2571f` (họ gradient `#e14a12`/`#c63f0e`), nền trắng /
xám nhạt `#f6f6f7`, chữ `#18181b`, đủ tương phản; responsive breakpoints
`900px / 860px / 640px / 520px`.

---

## 3. Nhiệm vụ 3 — CORS + 403 Forbidden trên PATCH/POST/PUT

### 3a. Nguyên nhân gốc rễ (đã xác minh trong code)

**Lớp 1 — Middleware order sai (CORS chạy sau CSRF/auth):**
`production/backend/src/Ticketing.Api/Program.cs` (entry thật của sln):
trước đây pipeline là
`UseStatusCodePages → CorrelationId → Csrf → SessionAuth → IdentityRateLimit → UseCors → Auth → Authorization`.
- Browser gửi **preflight OPTIONS** cho mọi PATCH/POST/PUT/DELETE cross-origin vì
  FE gửi custom headers `X-Correlation-ID`, `X-XSRF-TOKEN`, `Content-Type`
  (`src/shared/apiClient.v2.ts` dòng 36–58) + `credentials: 'include'`.
- `CsrfMiddleware` (exempt OPTIONS) **không chặn preflight**, nhưng khi request
  thật (PATCH) chạy tới `IsSameOrigin()` (cũ): so Origin `http://localhost:5173`
  với origin backend `http://localhost:5000` → **khác origin → trả 403 ngay**,
  trước khi `UseCors` kịp gắn `Access-Control-Allow-*` → browser báo
  *“No 'Access-Control-Allow-Origin' header”* (lỗi CORS giả che 403 thật).

→ Đúng dấu hiệu bạn mô tả: GET (simple request) không preflight và không bị
CSRF origin-check chặn (safe method) nên chạy bình thường; mọi state-changing bị
403 + CORS.

**Lớp 2 — (sau khi fix lớp 1) phân quyền DB:** `PATCH /api/v1/identity/users/{id}`
(`AdminUsersController.Update`) yêu cầu permission `identity.users.update.global`
→ `PermissionAuthorizationHandler` lấy `sub` = internal user id (GUID) từ session
rồi hỏi `AuthorizationDecisionService` (default-deny). User phải có role `admin`
(hoặc override allow) trong **DB** — không phải chỉ có realm role `admin` trên
Keycloak.

### Fix đã áp dụng (backend)

1. **`src/Ticketing.Api/Program.cs`** — đưa `app.UseCors("Frontend")` **lên đầu**
   pipeline (trước `UseStatusCodePages`/`CsrfMiddleware`): preflight OPTIONS được
   `UseCors` tự trả `204` + đủ header CORS; header CORS được gắn trước khi bất kỳ
   middleware nào có thể short-circuit 403.
2. **`src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs`** — thay
   `IsSameOrigin()` cứng (chỉ chấp nhận origin backend) bằng `IsTrustedRequest()`:
   chấp nhận origin/referer = chính backend **hoặc** thuộc danh sách
   `Cors:AllowedOrigins` (mặc định `localhost:5173/5174`). Vẫn giữ double-submit
   (cookie `XSRF-TOKEN` + header `X-XSRF-TOKEN`) làm lớp bảo vệ CSRF thật, và vẫn
   từ chối origin lạ (`evil.example`) — test hiện có vẫn pass.
3. **`src/Ticketing.Api/appsettings.json`** (và bản legacy `production/backend/…`)
   — bổ sung `http://localhost:5174` vào `Cors:AllowedOrigins` (trước chỉ có
   `127.0.0.1:5174`). Policy CORS sẵn `AllowAnyHeader/AllowAnyMethod/AllowCredentials`
   + `WithExposedHeaders("X-Correlation-ID")` là đúng, chỉ cần order + origin list.
4. **`production/backend/Program.cs`** (file legacy copy cũ, không nằm trong sln)
   — áp cùng thứ tự middleware để không tái hiện bug nếu ai đó chạy file này.

### Rà soát Keycloak & seed data

- **realm-export.json** (`infra/keycloak/realm-export.json`):
  - Client `ticketing-spa` (public, PKCE S256) đã có `webOrigins` gồm
    `http://localhost:5173` ✓ và `redirectUris` `http://localhost:5173/*` ✓ —
    không phải nguyên nhân lỗi. Đã bổ sung `localhost:5174`/`127.0.0.1:5174`.
  - **Thiếu mapper `roles` cho client SPA** (export chỉ có mapper trên
    `ticketing-api`): thêm `roles-mapper` (realm-role → claim `roles`, id token +
    access token) và `audience-mapper` (audience `ticketing-api`) cho `ticketing-spa`
    để FE nhận claim `roles` và access token có đúng audience.
- **Seed user id `334c9994-…`:** KHÔNG phải user seed tĩnh — user được
  provision lúc login (`UserProvisioningService`: `external_subject` = Keycloak
  `sub`, `id` = GUID nội bộ random). FE lấy id từ chính API list nên **không có
  lệch id DB/Keycloak** ở đây; id trong URL PATCH chính là `users.id` nội bộ.
- **Role cho user test:** DB là nguồn sự thật RBAC. `IdentityBootstrapWorker` +
  `PostgresBootstrapAdminService` tạo user `BootstrapAdminEmail` với role `admin`.
  `src/Ticketing.Api/appsettings.json` đã đặt `admin1@example.com` — **khớp email**
  với user Keycloak `admin1` (realm role `admin`), và lúc login `TryAdoptByEmailAsync`
  nhận lại đúng row đó + giữ role `admin` trong DB → sau khi fix CORS/CSRF, PATCH
  bằng tài khoản admin1 được phân quyền. (Bản legacy `production/backend/appsettings.json`
  còn `admin@ticketing.local` — cần đồng bộ nếu chạy theo file đó.)

---

## 4. Thao tác thủ công (ngoài code)

1. **Keycloak (bắt buộc nếu KHÔNG re-import realm):** vào Admin Console
   `http://localhost:8080` → Realm `ticket-dev` → Clients → `ticketing-spa`:
   - *Web Origins*: thêm `http://localhost:5174`, `http://127.0.0.1:5174`;
   - *Valid redirect URIs*: thêm `http://localhost:5174/*`, `http://127.0.0.1:5174/*`;
   - *Client scopes*: đảm bảo scope `roles` có mapper claim `roles`
     (nếu chạy `realm-export.json` mới thì đã có sẵn).
2. **Khởi động lại backend** (để pipeline middleware mới + appsettings có hiệu lực):
   `cd production/backend && dotnet run --project src/Ticketing.Api`.
3. **Seed/DB:** `Migrations:ApplyOnStartup=true` + `IdentityBootstrapWorker` tự chạy
   seed roles/permissions + bootstrap admin mỗi lần khởi động (idempotent). Nếu DB
   cũ đã có user `admin@ticketing.local` (legacy), có thể xoá hoặc để nguyên —
   không ảnh hưởng flow admin1. Không cần chạy script riêng.
4. Nếu chạy **Postman/curl** (không có cookie/session): request sẽ bị
   `UseAuthorization` từ chối — đúng thiết kế BFF (session cookie). Dùng kịch bản
   browser (hoặc copy cookie `ticketing_session` + `XSRF-TOKEN` vào request).

---

## 5. Checklist xác minh (sau fix)

- [ ] DevTools → Network → request PATCH: preflight `OPTIONS` trả `204` kèm
      `Access-Control-Allow-Origin: http://localhost:5173`, `-Allow-Credentials: true`,
      `-Allow-Methods: …PATCH…`, `-Allow-Headers: …X-XSRF-TOKEN, X-Correlation-ID…`.
- [ ] PATCH user bằng browser (login `admin1 / Admin@1234`) → `200`, không còn
      lỗi CORS/403 (chú ý modal edit gửi đúng `expectedRowVersion`).
- [ ] GET `/api/v1/identity/users` vẫn chạy (không hồi quy).
- [ ] Origin lạ vẫn bị chặn: curl `-H "Origin: https://evil.example"` với
      PATCH hợp lệ → `403 Cross-origin request rejected`.
- [ ] Trang chủ `http://localhost:5173`: đúng **1 header** (logo + search + nút
      Tạo sự kiện/Đăng nhập), hero carousel tự chuyển, lọc danh mục/thành phố,
      grid card hover, footer 1 lần; responsive mobile (narrow < 900px).
- [ ] Route Admin: chỉ có chrome admin (sidebar + navbar admin), **không** còn
      topbar công khai trùng lặp.
- [ ] `jwt.io` decode id token: claim `roles` = `["customer","organizer","admin"]`
      cho admin1 (sau khi import realm mới / sửa client scope).

---

## 6. Kiểm chứng tự động (đã chạy)

- `dotnet build src/Ticketing.Api/Ticketing.Api.csproj` → **succeeded** (ghi chú:
  chạy với `-nodeReuse:false -m:1 -p:UseSharedCompilation=false` do sandbox chặn
  named-pipe của MSBuild node).
- `dotnet test` filter `CsrfMiddlewareTests` → **5/5 pass** (cross-origin
  `evil.example` vẫn 403, token khớp → accept, …).
- `AdminApiTests` trong worktree này **fail sẵn từ trước** (đã xác minh ở `HEAD`):
  appsettings có `ConnectionStrings:Postgres` → app chọn nhánh Postgres, trong khi
  test seed dữ liệu qua `InMemoryUserStore` → `No service … InMemoryRbacStore`.
  Không liên quan thay đổi lần này. Ngoài ra `SessionServiceTests` thiếu
  `using System.Security.Claims;` (đã thêm để build được).
- Frontend: `npm run typecheck` ✓, `npm run build` ✓ (vite build 323 modules).

## 7. Files thay đổi

**Backend:** `src/Ticketing.Api/Program.cs`, `src/Ticketing.Infrastructure/Middleware/CsrfMiddleware.cs`,
`src/Ticketing.Api/appsettings.json`, `production/backend/Program.cs` (legacy),
`production/backend/appsettings.json` (legacy), `tests/SessionServiceTests.cs` (fix using).

**Frontend:** `src/main.tsx`, `src/styles.css`, `src/components/ticketbox/*` (mới:
Header, Footer, SearchBar, EventCard, EventCarousel, CategoryFilter, ticketbox.css),
`src/home/*` (mới: HomePage, eventsData, home.css), `README.md`.

**Keycloak:** `infra/keycloak/realm-export.json`.
