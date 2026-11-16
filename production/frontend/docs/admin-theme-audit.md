# Giai đoạn 0 — Audit: Refactor Admin về theme dark/green của Home

> Mục tiêu: chuyển toàn bộ Identity Admin từ theme tím/generic template sang hệ token
> dark/green thật của Home (Ticketbox), dùng chung 1 design system, không phá vỡ chức năng.
> Tài liệu này là output của Giai đoạn 0 (Audit) — danh sách file cần sửa + component cần tạo.

## 1. Kiến trúc tổng quan (xác nhận cho Giai đoạn 1)

- **Một app duy nhất**: `production/frontend` là 1 React SPA (Vite + Tailwind + CSS thuần).
  `src/main.tsx` render cả Home, Map, Admin trong cùng 1 bundle, dùng chung 1 `tailwind.config.ts`.
  → **Không tách repo**: token mới đặt ở file CSS import toàn cục + extend 1 Tailwind config duy nhất.
- **Không có Chakra**: template Horizon UI đã được port sang TS + CSS thuần; source gốc đã được
  gỡ sau khi dùng làm tham chiếu, còn các kết luận của audit được giữ tại tài liệu này.
- **Theming của Admin gần như 100% qua CSS variables** (file `src/admin/admin.css`), không có
  class Tailwind tím trong TSX. → Đây là đòn bẩy lớn: remap variables là đổi được toàn bộ theme.
- **Home = dark/green**: `tailwind.config.ts` định nghĩa `base` (#0d0f10…), `brand` (#00e676…);
  `Header.tsx`/`HomePage.tsx` dùng trực tiếp các class này. Đây là theme đích.
- **`--tb-*` (cam/sáng) trong `ticketbox.css` là legacy**: chỉ còn component cũ
  `components/ticketbox/*` (Header, Footer, SearchBar, EventCarousel, EventCard, CategoryFilter)
  và `home.css` tham chiếu. Admin **không** dùng. → Được đánh dấu deprecated, chưa xoá (Phase 5 quyết).

## 2. Danh sách trang admin (14 route, `src/routes.ts`)

| # | Tên route | File | Loại | Ưu tiên (theo kế hoạch) |
|---|---|---|---|---|
| 1 | Main Dashboard | `src/views/admin/default/index.tsx` (+ 11 component con) | template | **Pilot** |
| 2 | Users | `src/admin/users/UsersPage.tsx` | thật (API) | 3 |
| 3 | Roles | `src/admin/roles/RolesPage.tsx` | thật (API) | 3 |
| 4 | Permissions | `src/admin/permissions/PermissionsPage.tsx` | thật (API) | 2 (chuẩn bảng) |
| 5 | Org Members | `src/admin/orgs/OrgMembersPage.tsx` | thật (API) | 3 (kèm Roles) |
| 6 | Audit Logs | `src/admin/audit/AuditLogsPage.tsx` | thật (API) | 4 |
| 7 | Notifications | `src/admin/notification/NotificationsPage.tsx` | thật (API) | 4 |
| 8 | Notification Templates | `src/admin/notification/TemplatesPage.tsx` | thật (API) | 4 |
| 9 | Notification Preferences | `src/admin/notification/PreferencesPage.tsx` | thật (API) | 4 |
| 10 | Device Tokens | `src/admin/notification/DeviceTokensPage.tsx` | thật (API) | 5 |
| 11 | Data Tables | `src/views/admin/dataTables/index.tsx` (+ 4 con) | template | 5 |
| 12 | NFT Marketplace | `src/views/admin/marketplace/index.tsx` (+ 3 con) | template | 5 |
| 13 | Profile | `src/views/admin/profile/index.tsx` (+ 8 con) | template | 6 |
| 14 | RTL Admin | `src/views/admin/rtl/index.tsx` | template | 6 |

## 3. Kho màu tím / lệch theme (kết quả grep)

### 3.1 CSS variables tím/indigo — nguồn chính
- `src/admin/admin.css` — toàn bộ `:root`:
  - `--accent-primary: #6366f1`, `--accent-primary-hover: #4f46e5`, `--accent-glow: rgba(99,102,241,.25)`
  - `--border-glow: rgba(99,102,241,.4)`; nền `--bg-primary: #0a0d14` (navy) + radial purple
  - Gradient tím: dòng 72 (`.admin-brand-icon`), 110 (`.nav-item.active`), 144 (`.user-avatar`),
    224 (`.btn-primary`)
- `src/components/components.css` — gradient tím: dòng 17 (`.ui-sidebar-card`), 124 (`.mini-stat-icon`),
  186 (`.member-avatar`), 267 (`.ui-switch` checked), 302 (`.ui-iconbox`), 393 (`.ui-item-content-icon`),
  524 (`.ui-calendar-today`), 866 (`.ui-progress`), 1121 (`.ui-dropzone-over`), 1141–42 (`.ui-fixed-plugin`)
- `src/theme/styles.ts` — inject `--brand-500: #422AFB`… (Horizon purple, Horizon-indigo) lên `:root`
- `src/theme/theme.ts` + `theme/components/*`, `theme/additions/*` — theme object Chakra **chết**
  (không có Chakra trong deps) → không ảnh hưởng render; chỉ dọn ở Phase 5.

### 3.2 Màu cứng (hex) trong code
- Charts: `src/variables/charts.ts` — `#4318FF`, `#39B8FF`, `#6AD2FF`, `#EFF4FB` (palette Horizon tím)
- Default của chart component: `LineChart.tsx`/`BarChart.tsx`/`LineAreaChart.tsx` → `#4318FF`;
  `PieChart.tsx` → `['#4318FF','#6AD2FF','#EFF4FB']`
- `TotalSpent.tsx` (dòng 19, 23): `#4318FF`, `#39B8FF`; `Storage.tsx` (dòng 6–8): `#4318FF`, `#6AD2FF`, `#EFF4FB`
- Inline trong page thật: `NotificationsPage.tsx` — `#ff8a94`, `#c79bef`, `#5fe0d3` (cam/hồng preview),
  `AuditLogsPage.tsx` — `#a7f3d0` (xanh nhạt)
- `notifications.css` — theme **thứ 3** (cam/đỏ ticket-stub): `--ntf-orange: #ff7a18`, `--ntf-red`,
  `--ntf-purple: #9d4edd`, gradient hero `#7a1f0e → #c0392b → #ff7a18`

### 3.3 `--tb-*` (cam cũ) dùng ở đâu
- Định nghĩa: `src/components/ticketbox/ticketbox.css:8-25`
- Tham chiếu: `src/home/home.css` (`--tb-bg`), `src/styles.css` (`--tb-header-h`),
  các component `components/ticketbox/*` (class `tb-*`)
- Admin: **không tham chiếu** → an toàn để đánh dấu deprecated.

## 4. Component đang lặp (ứng viên tách/chuẩn hoá)

Đã tồn tại component dùng chung (style qua `components.css`/`admin.css`):
`Card`, `MiniStatistics` (stat card), `IconBox`, `DataTable`, `InputField`, `SwitchField`,
`TimelineRow`, `MiniCalendar`, charts (`BarChart`, `LineChart`, `LineAreaChart`, `PieChart`),
`Sidebar` (+ Brand/Links/SidebarCard), `NavbarAdmin`, `FooterAdmin`, `HSeparator`.

| Pattern | Nơi lặp | Hành động |
|---|---|---|
| Stat card (icon + label + value + growth) | Dashboard (6), Users (4), Roles, Permissions, Templates | Chuẩn hoá `StatCard` trên token mới |
| Badge trạng thái | Users/Roles/Permissions/Templates/DataTables/Marketplace | Tách `Badge` (accent-soft, radius-full) |
| Bảng + filter + phân trang | Users, Roles, Permissions, Audit Logs, Notification pages | Chuẩn hoá `Table` (header muted uppercase) |
| Modal form | Users, Roles, Permissions, Templates, Preferences | Chuẩn hoá modal + form field |
| Nút (primary/secondary/danger) | mọi trang | Chuẩn hoá `Button` pill |
| Empty/Loading state | `DataTable`, các page | `EmptyState` / `LoadingState` |

## 5. Chiến lược refactor được đề xuất (rút gọn rủi ro)

1. **Phase 1 — Token**: thêm `--tbx-*` (dark/green) vào `src/shared/tokens.css` (import toàn cục),
   extend `tailwind.config.ts` theo bảng dưới; đánh dấu `--tb-*` deprecated.
2. **Feature flag**: class `.admin-theme-tbx` trên root `.admin-layout` + khối remap variables
   trong `admin.css` (gắn `--accent-primary`, `--bg-*`, `--text-*`, `--glass-*`, `--border-*`
   sang giá trị `--tbx-*`). Bật mặc định; rollback nhanh bằng env `VITE_ADMIN_THEME=legacy`
   hoặc localStorage `admin-theme=legacy`.
3. **Phase 2–4**: dần thay class tím bằng component/token mới, bắt đầu từ shell (3) → Dashboard pilot (4.1) → Permissions (4.2) → còn lại.
4. **Phase 5**: xoá hẳn tím/`--tb-*` không dùng, cập nhật docs.

## 6. Bảng token đích (`--tbx-*`) — giá trị lấy từ theme Home thật

| Token | Giá trị | Ghi chú (nguồn) |
|---|---|---|
| `--tbx-bg` | `#0d0f10` | `base` (tailwind) |
| `--tbx-surface` | `#1a1c1e` | `base-card` |
| `--tbx-surface-elevated` | `#222528` | `base-cardhover` |
| `--tbx-accent` | `#00e676` | `brand` |
| `--tbx-accent-600` | `#1fd15a` | `brand-dark` |
| `--tbx-accent-700` | `#00c853` | `brand-deep` |
| `--tbx-accent-soft` | `rgba(0,230,118,0.16)` | nền nhạt cho badge/icon (mới, theo chuẩn Home) |
| `--tbx-ink` | `#f3f4f6` | chữ chính trên nền tối (≈ `text-main` hiện tại) |
| `--tbx-muted` | `#9ca3af` | `muted` (tailwind) |
| `--tbx-dim` | `#6b7280` | chữ phụ |
| `--tbx-border` | `rgba(255,255,255,0.08)` | viền trên nền tối |
| `--tbx-radius` | `12px` | `borderRadius.card` |
| `--tbx-radius-full` | `999px` | pill |
| `--tbx-shadow` | `0 4px 20px rgba(0,0,0,0.35)` | `boxShadow.card` |
| `--tbx-shadow-lg` | `0 10px 30px rgba(0,0,0,0.5)` | `boxShadow.cardhover` |
| `--tbx-glow` | `0 0 24px rgba(0,230,118,0.25)` | `boxShadow.glow` |

## 7. Danh sách file cần sửa (theo giai đoạn)

**Phase 1**: `src/shared/tokens.css` (thêm block), `tailwind.config.ts` (extend),
`src/admin/admin.css` (remap block + flag), `src/layouts/admin/index.tsx` (gắn class theo flag),
`src/components/ticketbox/ticketbox.css` (comment deprecated), `.env` (mặc định flag).

**Phase 2**: `src/components/card/Card.tsx`, `MiniStatistics.tsx` (→ StatCard),
`src/components/icons/IconBox.tsx`, `src/components/dataDisplay/DataTable.tsx`,
tạo mới `src/components/ui/Button.tsx`, `Badge.tsx`, `EmptyState.tsx`, `LoadingState.tsx`,
`src/components/components.css` (đổi gradient tím → accent), `src/variables/charts.ts` + charts
(đổi palette tím → accent/info).

**Phase 3**: `src/components/sidebar/*`, `src/components/navbar/NavbarAdmin.tsx`,
`src/components/footer/FooterAdmin.tsx`, `src/layouts/admin/index.tsx`.

**Phase 4**: 14 trang (xem bảng mục 2) — thay class tím → token/component; xoá inline style lệch.

**Phase 5**: xoá `--tb-*` (nếu không dùng), xoá theme object Chakra chết (`src/theme/theme.ts`,
`theme/components/*`, `theme/additions/*`, `theme/foundations/*`), cập nhật README/docs.

## 8. Trạng thái triển khai (đã làm trong đợt này)

- [x] **Phase 1 — Tokens & config**: block `--tbx-*` trong `src/shared/tokens.css` (+ `--tbx-info`
  cho chart); extend `tailwind.config.ts` (bg/surface/surface-elevated/accent 600-700-soft/ink/
  muted/dim/border + borderRadius DEFAULT/full); đánh dấu `--tb-*` DEPRECATED trong
  `ticketbox.css`. Verified: build sinh đúng `.bg-surface`, `.text-accent`, `.rounded{...}` v.v.
- [x] **Feature flag**: class `.admin-theme-tbx` trên root `.admin-layout`; bật mặc định, rollback
  bằng `VITE_ADMIN_THEME=legacy` (env) hoặc `localStorage['admin-theme']='legacy'`.
- [x] **Phase 2 — Components**: tạo `src/components/ui/` (Button, Badge, EmptyState, LoadingState,
  StatCard; `MiniStatistics` delegate qua StatCard); khối override `.admin-theme-tbx` trong
  `components.css` + `admin.css` (pill buttons, badge accent-soft, iconbox accent-soft,
  avatar viền accent, sidebar active accent-soft, modal/form/search/select → surface, separator
  → border); đổi palette chart tím (`#4318FF`…) → `var(--tbx-accent)`/`var(--tbx-info)`/dim.
- [x] **Phase 3 — Layout shell**: logo sidebar dùng icon Ticket (lucide) như Home; sidebar/topbar/
  footer re-theme qua CSS (không phá vỡ layout, media queries giữ nguyên).
- [x] **Phase 4 — Trang**: toàn bộ 14 trang tự re-theme qua CSS variables; sửa màu cứng còn sót:
  charts (default + `variables/charts.ts`), `TotalSpent`, `Storage`, `NotificationsPage` inline,
  nhóm notification (`notifications.css` + khối override tbx: hero gradient xanh lá, badge/status/
  channel tím → accent, ticket stub → surface, `ntf-btn-primary` → accent).
- [x] **Phase 5 — QA & dọn dẹp**: lint/typecheck/build pass; contrast đạt (ink 15.5:1, muted 6.7:1,
  accent 10.2:1 trên surface; dim 3.5:1 — chỉ dùng cho hint, đạt AA large/UI); xoá theme object
  Chakra chết (`src/theme/{theme,styles}.ts`, `theme/components/*`, `theme/additions/*`,
  `theme/foundations/*`, `injectGlobalStyles` khỏi main.tsx); README thêm mục Design Tokens.
- [ ] **Còn lại cho PR tiếp theo**: visual review bằng mắt trên browser (cần người có gu thiết kế
  chốt tại Theme Lab trước khi nhân rộng thêm), test responsive/regression thủ công, quyết định
  gỡ hẳn `--tb-*` + component `tb-*` cũ, gỡ bỏ hẳn flag sau khi chốt (tuỳ chọn), xoá `FixedPlugin`
  chưa dùng nếu muốn.

