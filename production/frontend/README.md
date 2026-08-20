# Ticketing Platform Production Frontend (React 18 + Vite + TypeScript)

Giao diện người dùng sản phẩm (Production Frontend) cho hệ thống bán vé Ticketing Platform, được xây dựng dựa trên **Vite**, **React 18**, **TypeScript**, **Konva Canvas** (Seating map) và hệ thống thiết kế **Glassmorphism Dark Mode**.

---

## ✨ Tính Năng Nổi Bật (Included Features)

- **Identity & Access Management Admin UI (`/admin/identity`)**:
  - **Quản lý Users**: Xem danh sách, tìm kiếm, lọc theo trạng thái (`Active`, `Locked`, `Banned`, `Disabled`), Khóa tài khoản theo phút (`Lock`), Ban tài khoản, Vô hiệu hóa (`Disable`), Thu hồi toàn bộ phiên làm việc (`Revoke Sessions`), Chỉnh sửa thông tin profile kèm cơ chế chống xung đột dữ liệu **Optimistic Concurrency (`expectedRowVersion`)**.
  - **Quản lý Roles**: Xem danh mục Roles (Global & Organization scope), tạo Role mới, chỉnh sửa thông tin Role (chống xung đột `expectedRowVersion`), gán/gỡ danh sách Permissions vào Role.
  - **Quản lý Permission Catalog**: Xem danh mục Permissions toàn hệ thống, tạo Permission mới.
  - **Quản lý Thành Viên Cấp Org (`Org-scoped Members`)**: Chọn Organization ID và User ID để gán/gỡ Roles và Permission Overrides (`ALLOW` / `DENY`) trong phạm vi Organization đó.
  - **Nhật Ký Audit Logs (`Audit Logs Viewer`)**: Tra cứu lịch sử thao tác hệ thống dạng bảng phân trang (`PagedResult`), hỗ trợ lọc theo hành động (`action`) và loại đối tượng (`targetType`).
- **Hạ Tầng Resilience & Auth**:
  - `AuthProvider` & `useAuth`: Quản lý trạng thái đăng nhập, tự động kích hoạt **Silent Refresh** trước khi session cookie hết hạn 60s, kiểm tra quyền truy cập động `hasPermission(key)` & `hasRole(name)`.
  - `PermissionGuard`: Component bao bọc bảo vệ render giao diện dựa trên Permission/Role của người dùng.
  - `apiClient.v2.ts` (`apiFetch`): Tự động đính kèm `X-Correlation-ID`, `X-XSRF-TOKEN`, bóc tách dữ liệu chuẩn `ApiResponse<T>`, xử lý lỗi `401 Unauthorized`, `403 Forbidden`, `409 Conflict`, và thông báo tạm ngưng do giới hạn tần suất `429 Rate Limited (Retry-After)`.
- **Sơ Đồ Ghế Ngồi Konva Canvas**:
  - Tải động sơ đồ khán đài/hội trường với tập dữ liệu 1k, 10k và 50k ghế.
  - Hỗ trợ fallback danh sách dạng văn bản truy cập được cho thao tác phím (Accessibility).

---

## 🛠 Cấu Hình Môi Trường (Environment Setup)

Tạo file `.env.local` hoặc `.env` tại thư mục root `production/frontend/`:

```env
# URL đến Backend API (.NET 9 Web Host)
VITE_API_BASE_URL=http://localhost:5000
```

> **Lưu ý Cookie & Credentials**: Bản thiết kế BFF (Backend-For-Frontend) sử dụng cookie bảo mật HTTP-only `ticketing_session`. Hãy đảm bảo Backend chạy tại `http://localhost:5000` và Frontend chạy tại `http://localhost:5173` để Browser truyền Cookie đúng cơ chế `credentials: 'include'`.

---

## 🚀 Các Bước Khởi Chạy Frontend

### 1. Cài Đặt Dependencies

```bash
cd production/frontend
npm install
```

### 2. Khởi Động Môi Trường Development Server

```bash
npm run dev
```

Ứng dụng Frontend sẽ phục vụ tại giao diện Web: `http://localhost:5173`.

- Truy cập trang chủ / Sơ đồ ghế: `http://localhost:5173`
- Truy cập trang Quản trị Identity Admin: Chọn mục **Quản trị** trên thanh điều hướng header chính (trang công khai dùng **1 Header duy nhất**; trang admin dùng chrome riêng của Admin console — không render header công khai, tránh trùng lặp).

---

## 🧪 Các Lệnh Kiểm Tra & Build Production

```bash
# 1. Kiểm tra kiếu dữ liệu TypeScript (Strict Typecheck)
npm run typecheck

# 2. Kiểm tra chuẩn mã nguồn Linter (ESLint max-warnings 0)
npm run lint

# 3. Biên dịch ứng dụng cho môi trường Production Bundle
npm run build
```

Sau khi chạy `npm run build`, thư mục `dist/` chứa mã nguồn frontend tĩnh thương phẩm sẵn sàng triển khai lên Nginx, CDN hoặc Static Web Hosting.

---

## 🎨 Design Tokens (`--tbx-*`) — Chuẩn Chính Thức

Bộ token **`--tbx-*`** (dark/green, đồng bộ theme Home/Ticketbox) là **chuẩn duy nhất** cho mọi
UI mới — định nghĩa tại `src/shared/tokens.css`, expose qua Tailwind trong `tailwind.config.ts`
(`bg`, `surface`, `surface-elevated`, `accent` (+600/700/soft), `ink`, `muted`, `dim`, `border`,
`rounded`/`rounded-full`).

- **Không** thêm token màu ad-hoc kiểu mới bên cạnh `--tbx-*`.
- Bộ token cũ **`--tb-*`** (cam/sáng) trong `src/components/ticketbox/ticketbox.css` đã bị
  đánh dấu **DEPRECATED** (giữ cho các component `tb-*` cũ, sẽ gỡ ở đợt dọn dẹp sau).
- **Admin theme flag**: Admin dùng theme `--tbx-*` mặc định. Để rollback nhanh về theme tím cũ:
  - Env: đặt `VITE_ADMIN_THEME=legacy` trong `.env`, hoặc
  - Runtime: `localStorage.setItem('admin-theme', 'legacy')` rồi reload (giá trị `'tbx'` để bật lại).
- Trang **Theme Lab** (route `theme-lab`, cuối sidebar admin) hiển thị token + component mẫu
  (Button, Badge, StatCard, EmptyState, LoadingState) để review design trước khi nhân rộng.

---

## 🔑 Luồng Đăng Nhập SSO / Keycloak

1. Người dùng bấm nút **Login** trên Frontend.
2. App chuyển hướng Browser tới Backend Endpoint: `/auth/login?returnUrl=http://localhost:5173`.
3. Backend chuyển hướng tới Keycloak OIDC Realm `ticket-dev` đăng nhập.
4. Sau khi đăng nhập thành công, Keycloak redirect về Callback Backend `/auth/callback` → Backend sinh session cookie `ticketing_session` (HTTP-only, Lax, Secure).
5. App redirect lại Frontend `http://localhost:5173`, `AuthProvider` tự động gọi `/api/v1/session` lấy thông tin user và danh sách permissions để hiển thị giao diện phù hợp.
