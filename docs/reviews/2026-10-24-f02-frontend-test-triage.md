# F-02 — phân loại và xử lý frontend checks

Ngày: 2026-10-24  
Phạm vi: các test/lint fail được ghi nhận ở baseline audit `8275c68` và trạng thái sau sửa trên nhánh `fix/audit-2026-10-24`.

## Phân loại ban đầu

Lần chạy baseline `6c2974c` có 28 test fail, 435 pass trên 463 test, thuộc 8 file. Các loại là: **(1)** assertion cũ so với UI/contract đang có, **(2)** thiếu hành vi UI, **(3)** fixture/setup test thiếu context. Mỗi failure được ghi riêng dưới đây.

| # | File / test bị fail | Loại | Phân loại và sửa |
|---:|---|:---:|---|
| 1 | `App.test.tsx` — `/auth/confirm-email` mở public deep link | 1 | Route auth dùng auth header; assertion header cũ được thay bằng links hiện có. |
| 2 | `App.test.tsx` — `/auth/reset-password` mở public deep link | 1 | Như trên. |
| 3 | `App.test.tsx` — 404 tại `/my-events/unknown/extra` | 1 | Route này đi qua guard đăng nhập; chuyển case 404 sang path không xung đột route/guard hiện hữu. |
| 4 | `App.test.tsx` — quyền `payment-review` | 1 | Trang có nhiều heading; query đơn nhất được thay bằng kiểm tra danh sách heading. |
| 5 | `App.test.tsx` — quyền `fee-policies` | 1 | Như trên. |
| 6 | `App.test.tsx` — quyền `payouts` | 1 | Như trên. |
| 7 | `App.test.tsx` — quyền `organizations` | 1 | Như trên. |
| 8 | `CatalogPage.test.tsx` — tải trang tiếp theo và khôi phục URL | 1 | UI dùng nút “Xem thêm sự kiện”, không có nút “Trang sau”. |
| 9 | `CatalogPage.test.tsx` — ghép URL q/category/from/to | 1 | Thứ tự kết quả thực tế theo sort hiện tại; cập nhật thứ tự kỳ vọng. |
| 10 | `CatalogPage.test.tsx` — heading cho khoảng ngày | 1 | Copy hiện hành là “Theo ngày đã chọn”, không phải “Cuối tuần này”. |
| 11 | `CatalogPage.test.tsx` — ngày bắt đầu sau ngày kết thúc | 1 | Hành vi báo ngày không hợp lệ giữ nguyên; đồng bộ empty-state copy. |
| 12 | `CatalogPage.test.tsx` — ngày 2026-02-30 | 1 | Như trên. |
| 13 | `CatalogPage.test.tsx` — `to=not-a-date` | 1 | Như trên. |
| 14 | `CatalogPage.test.tsx` — trang server vượt giới hạn client cũ | 1 | UI không hiển thị tổng số theo assertion cũ; kiểm tra query `page=6` gửi API. |
| 15 | `CatalogPage.test.tsx` — loading/error/retry/empty response | 1 | Cập nhật empty-state copy hiện hành; vẫn kiểm tra retry và không render fallback cards. |
| 16 | `CreateEventPage.test.tsx` — sửa vé đã lưu khi event nháp | 1 | Backend/UI cho phép chỉnh chi tiết khi Draft; assertion “bị khóa” đã lỗi thời. Sửa test và cảnh báo để ghi rõ giới hạn Draft/published. |
| 17 | `MapEditorPage.test.tsx` — khóa map khi event published | 1 | Copy hiện tại là trạng thái chỉ xem; assertion cũ “bất biến” được đồng bộ. |
| 18 | `RouteStates.test.tsx` — empty catalog state | 1 | Chỉ khác empty-state copy (“Chưa tìm thấy…”); sửa assertion. |
| 19 | `NotificationConfigPage.test.tsx` — chặn lưu với biến chưa khai báo | 2 | API trả preview đã render nhưng UI không hiển thị; thêm panel preview theo cấu hình hiệu lực. |
| 20 | `NotificationConfigPage.test.tsx` — lưu đúng key và phạm vi | 2 | Cùng thiếu preview khiến nội dung xác nhận không xuất hiện; thêm panel preview. |
| 21 | `NotificationConfigPage.test.tsx` — giữ organization header truyền tường minh | 2 | Cùng thiếu preview; thêm panel preview. |
| 22 | `NotificationConfigPage.test.tsx` — ẩn event key khi chỉ có system scope | 1 | Text key xuất hiện ở nhiều vị trí; query được giới hạn vào nút key. |
| 23 | `NotificationConfigPage.test.tsx` — bỏ qua phản hồi tải cũ | 2 | Kỳ vọng nội dung preview hiệu lực không thể xuất hiện khi UI bỏ preview; thêm panel preview. |
| 24 | `NotificationConfigPage.test.tsx` — xác nhận khi đổi key với draft chưa lưu | 2 | Cùng thiếu preview; thêm panel preview. |
| 25 | `NotificationConfigPage.test.tsx` — đổi key và nạp cấu hình mới | 2 | Cùng thiếu preview; thêm panel preview. |
| 26 | `NotificationConfigPage.test.tsx` — không hỏi khi chưa sửa | 2 | Cùng thiếu preview; thêm panel preview. |
| 27 | `OrganizationManagementPage.test.tsx` — tạo tổ chức với owner chọn | 1 | Test dùng nhãn tiếng Anh và giả định một nút; UI hiện tiếng Việt, có nút tạo ở trang và modal. |
| 28 | `RolesPage.test.tsx` — nhóm role và nạp quyền | 3 | Test không bọc `AuthProvider`; thêm trạng thái auth cần cho render. |

Phân bố: 20 assertion cũ (loại 1), 7 failure do thiếu preview UI (loại 2), 1 lỗi setup/context test (loại 3). Không còn finding nào trong 28 failure cần đoán policy nghiệp vụ.

## Lint và kết quả hiện tại

`npm run lint` ban đầu không tìm thấy rule `react-hooks/exhaustive-deps` do thiếu `eslint-plugin-react-hooks`. Đã thêm plugin, bật rule hooks thành lỗi và sửa các vi phạm được báo trong frontend. Không tắt rule để làm xanh lint.

Trên trạng thái sau sửa, các lệnh chạy tại `production/frontend`:

| Lệnh | Kết quả |
|---|---|
| `npm test` | 46 file, 464/464 test pass |
| `npm run lint` | Pass, `--max-warnings 0` |
| `npm run typecheck` | Pass |
| `npm run check:api` | Pass; sinh lại OpenAPI types và `git diff --exit-code` không phát hiện thay đổi |

Kết quả là kiểm chứng local của nhánh hiện tại, không phải lần chạy CI hosted. React Router future-flag và Swiper có cảnh báo trong Vitest output nhưng không làm fail suite.
