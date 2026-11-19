# 14 — Kế hoạch dữ liệu demo mở rộng (3 tổ chức · 15 sự kiện · 45 đơn)

Tài liệu này chốt **ma trận dữ liệu** cho bộ demo local mở rộng, phân biệt rõ dữ liệu
do seeder tạo với dữ liệu bắt buộc phải phát sinh qua nghiệp vụ (API/UI). Mọi thay đổi
tài chính — vé, thanh toán, check-in — **không** được ghi bằng SQL.

Phạm vi: Docker Compose local, database `ticketing_dev`. Không chạm staging/production.

## 1. Nguyên tắc phân loại

| Cách tạo | Dùng cho | Vì sao |
| --- | --- | --- |
| **Seeder** (`tools/DbSeeder`) | catalog: venue, map/section/row/ghế, event, show, ticket type, inventory, media | dữ liệu nội dung tĩnh, cần tái lập nhanh và idempotent |
| **API Identity** | organization, membership, role, tài khoản | là quan hệ danh tính/phân quyền, seeder không được tự tạo |
| **API nghiệp vụ** | hold → order → payment → ticket → check-in | trạng thái tài chính/vé phải có nguồn gốc nghiệp vụ, có audit |
| **SQL** | chỉ đọc (SELECT) để xác minh | ghi trạng thái nghiệp vụ bằng SQL = dữ liệu giả |

## 2. Ma trận dữ liệu mục tiêu

| Dữ liệu | Số lượng | Cách tạo | Trạng thái | Màn hình tiêu thụ |
| --- | --- | --- | --- | --- |
| Organization | 3 | `POST /api/v1/identity/organizations` (owner bắt buộc) | active | Workspace switcher, trang tổ chức |
| Owner | 3 | register + confirm + owner khi tạo org | active | Workspace, quản trị thành viên |
| Organizer member | 3 | register + confirm + `POST /api/v1/orgs/{orgId}/members` + role `organizer` | active | Danh sách sự kiện, tạo/sửa event |
| Staff member | 3 | register + confirm + role `org_staff` | active | Phân công cổng, check-in |
| Venue | 6 | seeder | — | Tạo/sửa event, sơ đồ |
| Map version + section/ghế | 6 version | seeder | — | Chọn sơ đồ, xem trước |
| Event | 15 | seeder (9 Published, 3 Draft, 2 Completed, 1 Cancelled) | đa trạng thái | Danh sách event, dashboard |
| Show | 30 | seeder (2–3 show/event) | Scheduled / Completed / Cancelled | Chi tiết event, dashboard |
| Ticket type | 60 | seeder (2 hạng/show) | OnSale / Scheduled / Closed | Cấu hình vé, trang bán |
| Inventory | theo show | seeder (units cho ghế, bucket cho GA) | Available | Dashboard tồn kho |
| Hold | phát sinh | `POST /api/booking/holds` | Active → Expired/Converted | Giỏ hàng |
| Order | ≥45 | `POST /api/booking/orders` | PendingPayment / Paid | Dashboard doanh thu, đơn hàng |
| Payment attempt | theo đơn USD | `POST /api/payments/paypal/attempts` + webhook mô phỏng | Pending → Settled | Chi tiết đơn |
| Ticket + QR | theo đơn đã thanh toán | worker phát hành | Issued | Vé của tôi, check-in |
| Check-in | một phần vé | `POST /api/admission/check-ins` | accepted | Scanner, thống kê check-in |

## 3. Phân bổ 3 tổ chức

| Tổ chức | Slug | Chủ đề | Sự kiện | Chủ sở hữu | Organizer | Staff |
| --- | --- | --- | --- | --- | --- | --- |
| Sân Khấu Mộc | `san-khau-moc` | nhạc sống, workshop nghệ sĩ | 4 (3 Published, 1 Draft, 1 Completed) | owner-a | org-a | staff-a |
| Sự Kiện Số | `su-kien-so` | công nghệ, triển lãm, khởi nghiệp | 4 (2 Published, 1 Draft, 1 Cancelled) | owner-b | org-b | staff-b |
| Văn Hoá Cửa Nam | `van-hoa-cua-nam` | văn hoá, ẩm thực, hội chợ | 4 (2 Published, 1 Draft, 1 Completed) | owner-c | org-c | staff-c |

Tài khoản: `owner-{a,b,c}@example.test`, `org-{a,b,c}@example.test`, `staff-{a,b,c}@example.test`.
Mật khẩu do operator đặt lúc chạy script, **không** lưu trong repo.

## 4. Ma trận 15 sự kiện

Bộ gốc (seeder cũ, giữ nguyên để tài liệu/ảnh cũ còn đúng):

| Event | Tổ chức | Trạng thái | Tiền tệ | Show | Hạng vé |
| --- | --- | --- | --- | --- | --- |
| `c110…001` Đêm Mộc: Giai Điệu Thành Phố | Legacy | Published | VND | 1 | 3 |
| `c110…002` Ngày Hội Công Nghệ Mở | Legacy | Published | USD | 1 | 2 |
| `c110…003` Sắc Màu Cuối Tuần | Legacy | Published | VND | 1 | 1 |

Bộ mở rộng (12 sự kiện mới, 6 địa điểm, 27 show, 54 hạng vé):

| # | Event | Tổ chức | Venue | Trạng thái | Tiền tệ | Show | Hạng vé |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Đêm Nhạc Thính Phòng Mùa Đông | A | Nhà Gỗ Âm Nhạc | Published | VND | 3 | 2/show |
| 2 | Lễ Hội Indie Sân Sau | A | Sân Vận Động Mini | Published | VND | 2 | 2/show |
| 3 | Workshop Sáng Tác Cùng Nghệ Sĩ | A | Không Gian Mở | Draft | VND | 2 | 2/show |
| 4 | Live Mộc & Bạn Mùa 2 | A | Nhà Gỗ Âm Nhạc | Completed | VND | 2 | 2/show |
| 5 | Ngày Hội AI Ứng Dụng | B | Quảng Trường Trung Tâm | Published | USD | 3 | 2/show |
| 6 | Hội Thảo Bảo Mật 2026 | B | Quảng Trường Trung Tâm | Draft | VND | 2 | 2/show |
| 7 | Triển Lãm Giải Pháp Số | B | Bãi Biển Mỹ Khê | Published | USD | 2 | 2/show |
| 8 | Demo Day Khởi Nghiệp | B | Quảng Trường Trung Tâm | Cancelled | VND | 2 | 2/show |
| 9 | Lễ Hội Ẩm Thực Cửa Nam | C | Sân Vận Động Mini | Published | USD | 3 | 2/show |
| 10 | Đêm Văn Nghệ Quê Hương | C | Bãi Biển Mỹ Khê | Completed | VND | 2 | 2/show |
| 11 | Triển Lãm Tranh Dân Gian | C | Không Gian Mở | Draft | VND | 2 | 2/show |
| 12 | Hội Chợ Sách Mùa Hè | C | Vườn Sự Kiện | Published | USD | 2 | 2/show |

Tổng: 15 event · 30 show · 60 hạng vé · 6 venue. Chênh lệch số hạng vé/show là chủ ý
(mỗi show có hạng vé riêng vì `ticket_types.ShowId` bắt buộc).

## 5. Ranh giới API vs seeder

**Bắt buộc qua API Identity** (seeder tra cứu theo `slug`, không insert):

- tạo organization (owner tự động thành member + `org_owner`),
- thêm organizer/staff vào org và gán role,
- đặt lại mật khẩu admin qua `forgot-password` → token ở outbox → `reset-password`
  (đây là cơ chế email local, không phải sửa DB).

**Bắt buộc qua nghiệp vụ**:

- đơn hàng, thanh toán, vé, check-in — không đặt bằng SQL.

**Được phép trong seeder**: mọi nội dung catalog + trạng thái event/show/ticket type,
vì đây là dữ liệu trình diễn và có thể tái lập. Một hành trình Draft → Published được
chạy riêng qua API để chứng minh luồng duyệt hoạt động (mục 7).

## 6. Idempotency và quyền sở hữu GUID

- Seeder chỉ xoá/ghi các GUID demo: `a110…/b110…/b120…/b130…/c110…/d110…/e110…/f110…/f120…/a210…`
  (bộ gốc) và `c1200000…` (event mới), `a4000000…` (show mới), `a4100000…` (hạng vé mới),
  `b4000000…/b4100000…/b4200000…/b4300000…/b4400000…/b4500000…` (venue/map/media mới).
- Chạy lại: DELETE theo đúng GUID trước khi INSERT, không `TRUNCATE`, không chạm dữ liệu khác.
- Seeder từ chối database khác `ticketing_dev` và từ chối chạy khi đã có giao dịch
  (`ProtectedSeedDataSql`), tránh xoá dữ liệu nghiệp vụ.

## 7. Hành trình organizer (chứng minh luồng duyệt)

1. `org-a` tạo event nháp qua UI/API.
2. Thêm show + hạng vé + sơ đồ.
3. Xem trước (preview) — trạng thái vẫn Draft.
4. Gửi duyệt → `PendingReview`.
5. Owner duyệt → `Published` (mọi bước qua API, có audit).

Nếu bước duyệt yêu cầu quyền global mà org demo không có, ghi blocker và dùng
`identity.organizations.manage.global` của tài khoản admin local.

## 8. Đơn hàng cho dashboard

- ≥45 đơn tạo bằng luồng hold → order thật, rải trên nhiều event/tổ chức.
- Thanh toán: đơn USD settle qua **webhook mô phỏng** (loopback, không phải PayPal thật);
  đơn VND để `PendingPayment` (không có provider VND ở local).
- Refund: chỉ thực hiện nếu `POST /api/admin/payments/{id}/refunds` chạy được với
  provider mô phỏng; nếu không, ghi blocker và **không** giả bằng SQL.

## 9. Checklist xác minh

```sql
SELECT status, count(*) FROM events GROUP BY status ORDER BY status;
SELECT count(*) FROM shows;  -- 30
SELECT count(*) FROM ticket_types;  -- 60
SELECT count(*) FROM venues;  -- 6
SELECT e."OrganizationId", count(*) FROM events e GROUP BY 1;
SELECT count(*) FROM identity.organization_members m WHERE m.status='active';
SELECT status, count(*) FROM orders GROUP BY status;
SELECT count(*) FROM tickets WHERE status='Issued';
SELECT count(*) FROM check_ins;
```

```bash
curl -s http://localhost:5000/api/v1/session          # đúng tổ chức/role sau khi login
curl -s http://localhost:5000/api/v1/identity/organizations
curl -s http://localhost:5000/api/v1/orgs/{orgId}/members
```

## 10. Blocker và giới hạn đã biết

| Hạng mục | Trạng thái | Ghi chú |
| --- | --- | --- |
| Tạo org/tài khoản qua API | khả thi | admin local login được nhờ `Identity:Mfa:Enabled=false` |
| Event `Cancelled` | khả thi qua seeder | enum có `Cancelled=4`, tài liệu hoá là dữ liệu catalog |
| Thanh toán VND | **không có provider local** | đơn VND để `PendingPayment` |
| PayPal thật | **chưa xác minh** | chỉ có webhook mô phỏng, không có buyer approve |
| Refund | cần kiểm chứng | chỉ ghi nhận khi provider mô phỏng hỗ trợ |
| Đơn "expired" | cần worker hết hạn hold | không tạo bằng SQL |