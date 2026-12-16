# Arc UI trong admin — cách dùng

Nguồn: [uiarc.dev](https://uiarc.dev) (Arc UI), **chỉ bản Free (MIT)**. Pro items cần token `arc_pro_...` — chưa dùng.

## Đã cài

| Hạng mục                      | Vị trí                                                                                                                                      |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------- |
| Registry + alias `@/*`        | `components.json`, `tsconfig.json`, `vite.config.ts`, `vitest.config.ts`                                                                    |
| Components (tsx + CSS module) | `src/components/arc/<name>/` — cài bằng `npx shadcn@latest add @uiarc/<name>`                                                               |
| Token nền                     | `src/components/arc/foundation.css`, nạp 1 lần trong `src/main.tsx`                                                                         |
| Token Arc                     | Giữ nguyên `foundation.css`; không bridge border, radius, spacing sang `--tbx-*`                                                            |
| Wrapper mỏng cho admin        | `src/admin/ui/arc.tsx` (AdminButton, AdminBadge, AdminTextField, AdminSwitch, AdminDialog, ...)                                             |
| Theme gốc Arc                 | `AdminLayout` đặt `data-theme="light"` cho workspace, `dark` cho tbx/legacy và `data-accent="green"` trên `<html>`; khôi phục khi rời admin |

## Quy tắc bắt buộc

1. **Đừng import thẳng từ `components/arc/*` trong trang.** Import qua `../ui/arc`.
2. **Đừng re-export `./arc` từ `admin/ui/index.tsx`** (barrel). Barrel được mọi trang import;
   re-export tĩnh sẽ kéo `motion/react` + Radix vào mọi trang và làm hỏng test
   (`App.test.tsx`: Suspense không resolve trong jsdom). Đã kiểm chứng bằng cách ly.
3. **Giữ nguyên border/bo góc/focus của thư viện.** Không override `border`, `border-color`, `border-radius`, `--border*`, `--radius-*` qua CSS, utility class, inline style hoặc token bridge. Theme/accent dùng `data-theme`/`data-accent` gốc. CSS trang chỉ bố trí layout quanh component; CSS `Field` legacy chỉ nhắm control con trực tiếp.
4. Thêm component mới: `npx shadcn@latest add @uiarc/<name> -y` ở thư mục `production/frontend`,
   rồi thêm wrapper tương ứng vào `arc.tsx` + test khói trong `arc.test.tsx`.
5. Code trong `src/components/arc/` là code vendored: ESLint đã bỏ qua thư mục này
   (`eslint.config.js`). Muốn sửa thì ghi comment `Local patch (Ticketing): ...`
   ngay tại chỗ sửa. Patch tương thích hiện tại: React 18 `forwardRef` trong `button.tsx`/`badge.tsx`/`empty-state.tsx`/`tabs.tsx`; Select portal nằm trong native `<dialog>` chứa trigger để không bị top layer chặn. Không sửa CSS Module vendored.

## Lộ trình áp dụng dần

- Đã áp: `PreferencesPage` dùng `AdminSwitch` + `AdminBadge`.
- Tiếp theo nên áp dần theo trang: thay `.btn/.form-*` thô bằng
  `AdminButton/AdminTextField/AdminSelect`, `Modal` cũ → `AdminDialog` cho trang mới,
  `.t-badge` thô → `AdminBadge`, DataState rỗng → `AdminEmptyState`.
- Giữ nguyên các component cũ (`PageHeader`, `StatusBadge`, `Pagination`, `Modal`, `Field`)
  trong `index.tsx` cho tới khi từng trang chuyển xong; xoá CSS thừa sau khi trang cuối chuyển.

## Kiểm tra local

Service worker chỉ đăng ký trong production để không cache module Vite và gây nhiều bản React (`Invalid hook call`). Nếu trình duyệt từng chạy bản dev cũ có worker, cần unregister service worker và xóa cache `ticketbox-shell-*` của origin local trong DevTools → Application, rồi tải lại trang.

Helper `src/test/selectRadix.ts` dùng bàn phím để mở/chọn Select. `fireEvent` mở menu đồng bộ; tránh `findBy*` ngay sau khi mở vì bước chờ timer của Testing Library có thể bị công việc định vị/animation trong jsdom kéo dài tới timeout. Kiểm tra vị trí và tương tác portal trên trình duyệt thật.
