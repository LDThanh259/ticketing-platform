# Arc UI trong admin — cách dùng

Nguồn: [uiarc.dev](https://uiarc.dev) (Arc UI), **chỉ bản Free (MIT)**. Pro items cần token `arc_pro_...` — chưa dùng.

## Đã cài

| Hạng mục | Vị trí |
|---|---|
| Registry + alias `@/*` | `components.json`, `tsconfig.json`, `vite.config.ts`, `vitest.config.ts` |
| Components (tsx + CSS module) | `src/components/arc/<name>/` — cài bằng `npx shadcn@latest add @uiarc/<name>` |
| Token nền | `src/components/arc/foundation.css`, nạp 1 lần trong `src/main.tsx` |
| Cầu nối token Ticketbox | cuối `src/shared/tokens.css` (`--background/--surface/--accent/...` → `--tbx-*`) |
| Wrapper mỏng cho admin | `src/admin/ui/arc.tsx` (AdminButton, AdminBadge, AdminTextField, AdminSwitch, AdminDialog, ...) |
| Dark + accent xanh lá trong admin | `WorkspaceShell` đặt `data-theme="dark" data-accent="green"` trên `<html>`, gỡ khi rời admin |

## Quy tắc bắt buộc

1. **Đừng import thẳng từ `components/arc/*` trong trang.** Import qua `../ui/arc`.
2. **Đừng re-export `./arc` từ `admin/ui/index.tsx`** (barrel). Barrel được mọi trang import;
   re-export tĩnh sẽ kéo `motion/react` + Radix vào mọi trang và làm hỏng test
   (`App.test.tsx`: Suspense không resolve trong jsdom). Đã kiểm chứng bằng cách ly.
3. Màu/font/bo góc đi qua token `--tbx-*`; không hardcode màu Arc trong trang.
4. Thêm component mới: `npx shadcn@latest add @uiarc/<name> -y` ở thư mục `production/frontend`,
   rồi thêm wrapper tương ứng vào `arc.tsx` + test khói trong `arc.test.tsx`.
5. Code trong `src/components/arc/` là code vendored: ESLint đã bỏ qua thư mục này
   (`eslint.config.js`). Muốn sửa thì ghi comment `Local patch (Ticketing): ...`
   ngay tại chỗ sửa (vd. `tabs.tsx` — nới kiểu ref cho React 18 types).

## Lộ trình áp dụng dần

- Đã áp: `PreferencesPage` dùng `AdminSwitch` + `AdminBadge`.
- Tiếp theo nên áp dần theo trang: thay `.btn/.form-*` thô bằng
  `AdminButton/AdminTextField/AdminSelect`, `Modal` cũ → `AdminDialog` cho trang mới,
  `.t-badge` thô → `AdminBadge`, DataState rỗng → `AdminEmptyState`.
- Giữ nguyên các component cũ (`PageHeader`, `StatusBadge`, `Pagination`, `Modal`, `Field`)
  trong `index.tsx` cho tới khi từng trang chuyển xong; xoá CSS thừa sau khi trang cuối chuyển.
