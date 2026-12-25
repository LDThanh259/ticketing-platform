# Kế hoạch tách thành viên BTC và nhân sự sự kiện

> Phiên bản 2, ngày 25/12/2026. Viết lại từ bản thiết kế đầu, theo 12 quyết định nghiệp vụ chốt ngày 25/12/2026 và
> sau khi đối chiếu với mã nguồn trên nhánh `feat/organizer-event-flow` (`7a92c999`).
> Đây vẫn là bản thiết kế: chưa thay đổi schema, mã nguồn hay dữ liệu.

## 1. Mục tiêu và mô hình nghiệp vụ

Tách hai cấp quản lý đang bị gộp: **thành viên ban tổ chức** (cấp tổ chức, giữ nguyên RBAC của Identity) và
**nhân sự sự kiện** (cấp sự kiện, mới). Quyền quét vé vẫn do **phân công soát vé** quyết định như hiện nay.

```text
Tài khoản người dùng
│
├── Thành viên ban tổ chức            (Identity, giữ nguyên)
│   └── org_owner, org_admin, organizer, org_staff
│
├── Nhân sự sự kiện                    (Catalog, mới)
│   └── event_manager, event_sales, event_accountant, event_gate_manager, event_scanner
│
└── Phân công soát vé                  (Admission, giữ nguyên cơ chế D8)
    └── Suất diễn → Cổng → Khoảng thời gian
```

### 1.1. Quyết định nghiệp vụ đã chốt

| # | Nội dung | Quy định |
|---|---|---|
| Q1 | Ai được xếp ca quét QR | Chỉ người có vai trò `event_scanner` trên sự kiện. Chủ và quản trị BTC muốn quét cũng phải tự gán vai trò này |
| Q2 | Số tiền trong đơn hàng | Quản lý sự kiện và bán vé thấy tổng tiền, trạng thái thanh toán của từng đơn. Không thấy phí nền tảng, số tiền thực nhận, tổng doanh thu |
| Q3 | Email khách hàng | Chỉ chủ và quản trị BTC thấy đầy đủ. Vai trò sự kiện thấy email đã che. Người tạo giữ đúng quyền hiện có |
| Q4 | Tạm ngưng thành viên BTC | Chỉ chặn quyền, tính tại thời điểm kiểm tra, không ghi gì. Ca trực giữ nguyên. Khôi phục thì ca chưa hết hạn có hiệu lực lại |
| Q5 | Người tạo bị tạm ngưng hoặc rời BTC | Quyền người tạo đi theo trạng thái BTC: tạm ngưng thì bị khóa, rời thì mất. `OrganizerId` giữ nguyên để truy vết |
| Q6 | Giới hạn quyền người tạo | Phiên bản đầu không hỗ trợ |
| Q7 | Gửi duyệt, hủy sự kiện | Người tạo, chủ BTC, quản trị BTC. Quản lý sự kiện không có quyền này |
| Q8 | Mời email đang là thành viên BTC | Không gửi lời mời, chuyển sang phân công nội bộ. Mỗi `(sự kiện, người)` chỉ có một bản ghi còn hiệu lực |
| Q9 | Cộng tác viên bên ngoài sau đó vào BTC | Giữ `source = external`, không bị ảnh hưởng khi rời BTC. Khi cho rời BTC, giao diện cảnh báo các quyền bên ngoài còn lại và cho chọn thu hồi luôn |
| Q10 | Sơ đồ địa điểm của người khác | Quản lý sự kiện được sao chép sơ đồ từ mọi địa điểm của BTC sở hữu sự kiện, chỉ đọc, không sửa sơ đồ gốc |
| Q11 | Rollback bằng feature flag | Chấp nhận cộng tác viên bên ngoài tạm mất quyền truy cập khi tắt flag. Các quyết định thu hồi vẫn có hiệu lực |
| Q12 | Phạm vi phát hành | Hai đợt, xem mục 1.2 |

Các quy định chung giữ từ bản đầu:

- Nhân sự sự kiện có thể là thành viên BTC (nội bộ, phân công trực tiếp) hoặc người ngoài (mời qua email, phải xác nhận).
- Chủ sở hữu và quản trị BTC có toàn quyền nghiệp vụ phía BTC trên mọi sự kiện của tổ chức, kể cả quản lý nhân sự sự kiện.
- Người tạo sự kiện giữ quyền BTC hiện có trên sự kiện tự tạo, trừ quản lý nhân sự.
- Vai trò sự kiện cố định, một người được kiêm nhiều vai trò, thời hạn đặt riêng từng người.
- Rời BTC thì thu hồi mọi phân công nội bộ. Quay lại BTC không tự khôi phục phân công cũ.
- Quyền quản trị nền tảng (duyệt sự kiện, hoàn tiền, xác nhận chi trả) giữ nguyên.

### 1.2. Hai đợt phát hành

| | Đợt 1 | Đợt 2 |
|---|---|---|
| Nguồn quyền | Quyền kế thừa của chủ và quản trị BTC, quyền người tạo, phân công nội bộ | Thêm lời mời bên ngoài |
| Vai trò | `event_manager`, `event_scanner` | Thêm `event_sales`, `event_accountant`, `event_gate_manager` |
| Dữ liệu tài chính | Chỉ tách tài khoản nhận tiền khỏi sửa sự kiện | Tách đơn hàng, báo cáo, đối soát, xuất file theo vai trò |
| Check-in | Phân ca theo nhân sự đủ điều kiện, thu hồi, offline sync | Điều phối cổng tự quản lý ca |
| Giao diện | Trang nhân sự sự kiện (tab Thành viên), menu theo quyền | Tab Lời mời, Lịch sử, mục "Sự kiện được phân công" cho người ngoài, cảnh báo khi rời BTC |

Hệ quả của việc chia đợt: trong Đợt 1, `event_manager` **chưa** có quyền xem đơn hàng và báo cáo. Hai quyền này chỉ mở
ở Đợt 2, sau khi đã tách số liệu tài chính theo Q2. Nếu mở sớm, báo cáo hiện tại sẽ lộ doanh thu.

---

## 2. Hiện trạng mã nguồn liên quan

Các điểm dưới đây quyết định khối lượng công việc. Plan phải xử lý từng điểm.

| # | Hiện trạng | Hệ quả |
|---|---|---|
| H1 | Khoảng 37 chỗ kiểm tra `OrganizerId == actor`, hơn 20 chỗ nằm trong command handler và query của Catalog | Phải thay bằng evaluator, lập danh sách đầy đủ trước khi làm Phase 1.4 |
| H2 | `OrderOperationsController`, `OrganizerEventReportsController`, `OrganizerEventCancellationController` nằm ở `Ticketing.Api`. `OrderOperationsController` truy vấn thẳng `CatalogDbContext` | `Ticketing.Api` là một khu vực phải sửa. Không có module Reporting riêng |
| H3 | Tài khoản nhận tiền là trường của Event, đi qua `CreateEventCommand` và `UpdateEventCommand` | Phải tách command, endpoint và DTO cho tài khoản nhận tiền, kể cả luồng lưu nháp |
| H4 | Mã quyền hiện có mang nghĩa "của mình", ví dụ `catalog.events.update` mô tả "Update own draft events" | Cần bộ mã quyền cấp sự kiện mới và bảng ánh xạ, xem mục 4 |
| H5 | `GrantAssignmentAsync` bắt người được gán phải là thành viên BTC đang hoạt động (`STAFF_NOT_ACTIVE_ORG_MEMBER`). Quyền cấp ca là `admission.assignment.manage` theo header `X-Organization-Id` | Đợt 1 đổi điều kiện sang "nhân sự sự kiện đủ điều kiện". Đợt 2 mới cho người ngoài |
| H6 | `IsAssignedAsync` chỉ xét bảng phân ca, không xét tư cách thành viên BTC. Thành viên bị tạm ngưng vẫn quét được nếu ca chưa bị thu hồi | Lỗ hổng đang có. Sửa trong Đợt 1, **không phụ thuộc feature flag** |
| H7 | Chưa có hạ tầng feature flag | Phải xây trước khi dùng `EventMembershipV1` |
| H8 | `venues` có `OrganizerId` | Cần quy tắc đọc địa điểm theo Q10 |
| H9 | Identity đã có `user_permissions.effect = deny` (AuthorizationDecisionService, bước B) | Evaluator dùng lại cơ chế deny, không tạo cơ chế mới |
| H10 | `OrganizationMembershipService` đổi trạng thái thành viên ở ít nhất ba chỗ | Gom về một hàm trước khi thêm `membership_generation` |
| H11 | `org_owner` và `org_admin` hiện không có quyền `catalog.events.*`. Quyền sự kiện đến từ vai trò `organizer` | Quyền kế thừa của chủ và quản trị BTC phải là mã quyền tổ chức mới |
| H12 | Commit `7a92c999` (luồng tạo sự kiện và sơ đồ) mới chỉ có trên `feat/organizer-event-flow` | Tạo `feat/event-membership` từ nhánh này, không từ `main` |

---

## 3. Thiết kế database schema

### 3.1. Nguyên tắc

- Giữ nguyên RBAC của Identity với hai phạm vi `global` và `organization`.
- Dữ liệu nhân sự sự kiện thuộc Catalog. Module khác hỏi quyền qua hợp đồng trong `Ticketing.Core`, giống cách
  `IShowOrganizationResolver` đang làm, theo [quy tắc phụ thuộc module](../../production/backend/ModuleDependencyRules.md).
- Chỉ tạo khóa ngoại vật lý giữa các bảng cùng module.
- `source` của một bản ghi nhân sự cố định từ lúc tạo, không bao giờ đổi (Q9).

```mermaid
erDiagram
    ORGANIZATIONS ||--o{ ORGANIZATION_MEMBERS : contains
    ORGANIZATIONS ||--o{ EVENTS : owns
    USERS ||--o{ ORGANIZATION_MEMBERS : belongs
    USERS ||--o{ EVENTS : creates
    USERS ||--o{ EVENT_MEMBERS : participates
    EVENTS ||--o{ EVENT_MEMBERS : has
    EVENT_MEMBERS ||--|{ EVENT_MEMBER_ROLES : assigned
    EVENTS ||--o{ EVENT_INVITATIONS : invites
    EVENT_INVITATIONS ||--|{ EVENT_INVITATION_ROLES : includes
    EVENT_INVITATIONS |o--o| EVENT_MEMBERS : accepted
    EVENTS ||--o{ SHOWS : schedules
    SHOWS ||--o{ GATES : contains
    EVENT_MEMBERS ||--o{ CHECK_IN_ASSIGNMENTS : receives
    GATES ||--o{ CHECK_IN_ASSIGNMENTS : assigned
```

### 3.2. Bảng mới `event_members` (Đợt 1)

| Cột | Kiểu | Ý nghĩa |
|---|---|---|
| `id` | UUID PK | Mã lần tham gia |
| `event_id` | UUID FK → `events("Id")` | Sự kiện |
| `user_id` | UUID | Tài khoản |
| `source` | VARCHAR(16) | `internal` hoặc `external`, cố định |
| `organization_membership_generation` | INTEGER nullable | Bắt buộc khi `internal`, null khi `external` |
| `invitation_id` | UUID nullable | Lời mời đã chấp nhận (Đợt 2) |
| `assigned_by` | UUID | Người phân công |
| `joined_at` | TIMESTAMPTZ | Thời điểm tham gia |
| `expires_at` | TIMESTAMPTZ nullable | Hạn quyền |
| `revoked_at` | TIMESTAMPTZ nullable | Thời điểm kết thúc |
| `revoked_by` | UUID nullable | Người thu hồi, null nếu hệ thống tự kết thúc |
| `revoke_reason` | VARCHAR(32) nullable | `manual`, `expired`, `org_left`, `replaced`, `role_removed` |
| `created_at`, `updated_at` | TIMESTAMPTZ | |
| `row_version` | INTEGER | Kiểm soát cập nhật đồng thời |

Ràng buộc và index:

- Unique `(event_id, user_id)` với điều kiện `revoked_at IS NULL` (Q8).
- Check: `source = 'internal'` thì `organization_membership_generation IS NOT NULL`; `source = 'external'` thì null.
- Check: `revoked_at IS NULL` khi và chỉ khi `revoke_reason IS NULL`.
- Index `(user_id) WHERE revoked_at IS NULL`, `(event_id) WHERE revoked_at IS NULL`, `(expires_at) WHERE revoked_at IS NULL`.
- Không chép `organization_id`. Tổ chức sở hữu lấy qua sự kiện.
- Cấp lại sau khi thu hồi: tạo bản ghi mới. Bản ghi đã quá hạn: đặt `revoked_at`, `revoke_reason = expired` trước khi tạo
  bản ghi mới.

**Bản ghi có hiệu lực** khi thỏa cả bốn điều kiện:

1. `revoked_at IS NULL`.
2. `expires_at IS NULL OR expires_at > now`.
3. Nếu `internal`: thành viên BTC của tổ chức sở hữu sự kiện có `status = 'active'` và `membership_generation` bằng
   `organization_membership_generation` của bản ghi. Tạm ngưng chỉ làm điều kiện này sai tạm thời (Q4).
4. Tài khoản người dùng không bị khóa.

### 3.3. Bảng mới `event_member_roles` (Đợt 1)

| Cột | Kiểu |
|---|---|
| `event_member_id` | UUID FK → `event_members` |
| `role_code` | VARCHAR(50) |
| `assigned_by` | UUID |
| `assigned_at` | TIMESTAMPTZ |

- Khóa chính `(event_member_id, role_code)`.
- Check constraint giới hạn năm mã: `event_manager`, `event_sales`, `event_accountant`, `event_gate_manager`,
  `event_scanner`. Tạo đủ năm mã ngay Đợt 1 để Đợt 2 không phải sửa constraint. API Đợt 1 chỉ cho gán hai mã đầu tiên của
  bảng 1.2.
- Một bản ghi nhân sự phải có ít nhất một vai trò. Gỡ vai trò cuối cùng thì thu hồi bản ghi với `revoke_reason = role_removed`.
- Gỡ `event_scanner` (còn vai trò khác) không sửa vai trò tại chỗ: bản ghi hiện tại bị thu hồi với
  `revoke_reason = role_removed` và giữ nguyên vai trò làm lịch sử, rồi tạo bản ghi mới cùng nguồn, cùng lần tham gia BTC
  với vai trò còn lại. Nhờ vậy đồng bộ offline xét được vai trò tại thời điểm quét (mục 6.4), và tin thu hồi đến muộn chỉ
  áp lên ca của bản ghi cũ. API PATCH trả bản ghi mới (id mới).
- Bản ghi đã quá hạn không sửa được (409, mã 3041), kể cả khi job chưa kịp đóng: muốn tiếp tục thì phân công lại.

### 3.4. Bảng mới `event_invitations` và `event_invitation_roles` (Đợt 2)

`event_invitations`:

| Cột | Kiểu |
|---|---|
| `id` | UUID PK |
| `event_id` | UUID FK |
| `email`, `normalized_email` | VARCHAR |
| `token_hash` | VARCHAR, chỉ lưu bản băm của token |
| `invited_by` | UUID |
| `status` | `pending`, `accepted`, `declined`, `expired`, `revoked` |
| `expires_at` | TIMESTAMPTZ, mặc định 7 ngày |
| `membership_expires_at` | TIMESTAMPTZ nullable |
| `accepted_by`, `accepted_at` | nullable |
| `created_at`, `updated_at`, `row_version` | |

`event_invitation_roles`: khóa chính `(invitation_id, role_code)`, cùng check constraint với `event_member_roles`.

Quy tắc:

- Unique `(event_id, normalized_email) WHERE status = 'pending'`.
- Trước khi tạo lời mời, nếu email thuộc một thành viên BTC đang hoạt động của tổ chức sở hữu sự kiện thì trả về gợi ý phân
  công nội bộ, không tạo lời mời (Q8). Nếu người đó đã có bản ghi nhân sự còn hiệu lực thì báo trùng.
- Token trong liên kết email phải khó đoán và chỉ dùng để tìm lời mời. Backend chỉ cấp quyền khi tài khoản đăng nhập có
  email đã xác minh (`EmailConfirmed`) trùng `normalized_email`.
- Gửi lại: chuyển lời mời cũ sang `revoked`, tạo lời mời mới với token mới.
- Chấp nhận chỉ tạo bản ghi `event_members` với `source = external`. Không tạo membership BTC.
- Giới hạn số lời mời gửi đi theo người mời và theo sự kiện trong một khoảng thời gian.

### 3.5. Điều chỉnh bảng hiện có

| Bảng | Thay đổi | Đợt |
|---|---|---|
| `organization_members` | Thêm `membership_generation INTEGER NOT NULL DEFAULT 1` và `suspended_at TIMESTAMPTZ NULL` | 1 |
| `check_in_assignments` | Thêm `EventMemberId UUID NULL` và index | 1 |
| `roles`, `permissions`, `role_permissions` | Thêm mã quyền tổ chức mới, xem mục 4.1 | 1 |
| `events`, `venues` | Giữ nguyên `OrganizerId`, `OrganizationId` | |
| `user_roles`, `user_permissions` | Giữ nguyên | |
| `audit_logs`, outbox | Dùng lại | |

`membership_generation` chỉ tăng khi một thành viên ở trạng thái `left` quay lại `active`, bằng bất kỳ luồng nào.
Chuyển `suspended` sang `active` không tăng. Toàn bộ thay đổi trạng thái được gom về một hàm trong
`OrganizationMembershipService` (H10) để không luồng nào quên tăng.

`suspended_at` được ghi khi tạm ngưng và xóa khi khôi phục. Cột này chỉ phục vụ đồng bộ offline (mục 6.3).

Cập nhật đồng bộ EF Core migrations, model snapshots, PostgreSQL repository, InMemory implementation và ERD.

---

## 4. Thiết kế phân quyền

### 4.1. Mã quyền

**Mã quyền tổ chức mới** (Identity, phạm vi `organization`):

| Mã | Gán cho | Ý nghĩa |
|---|---|---|
| `catalog.events.manage.org` | `org_owner`, `org_admin` | Toàn quyền nghiệp vụ phía BTC trên mọi sự kiện của tổ chức |
| `catalog.event_staff.manage.org` | `org_owner`, `org_admin` | Quản lý nhân sự sự kiện |

**Mã quyền cấp sự kiện** là hằng số trong backend, không lưu trong bảng `permissions`, và không bao giờ nằm trong danh sách
quyền chung của session:

| Mã | Chức năng |
|---|---|
| `event.read` | Xem thông tin sự kiện |
| `event.update` | Sửa thông tin sự kiện, trừ tài khoản nhận tiền |
| `event.payout.update` | Sửa tài khoản nhận tiền |
| `event.shows.manage` | Quản lý suất diễn |
| `event.tickettypes.manage` | Quản lý hạng vé, giá |
| `event.maps.edit` | Chỉnh sơ đồ suất diễn, sao chép từ địa điểm (Q10) |
| `event.media.upload` | Tải ảnh cho sự kiện |
| `event.submit`, `event.cancel` | Gửi duyệt, hủy sự kiện |
| `event.orders.read` | Xem đơn hàng, gồm tổng tiền từng đơn và trạng thái thanh toán |
| `event.attendees.read` | Tra cứu vé, khách tham dự, email đã che |
| `event.attendees.email.read` | Xem email đầy đủ |
| `event.tickets.reissue` | Phát hành lại vé đủ điều kiện |
| `event.reports.operations.read` | Báo cáo vận hành: số vé bán, check-in, công suất |
| `event.finance.read` | Doanh thu, phí, thực nhận, đối soát |
| `event.finance.export` | Xuất dữ liệu tài chính |
| `event.payments.confirm` | Xác nhận đã thu tiền |
| `event.payments.review` | Đối soát đơn với nhà cung cấp thanh toán (người tạo: `financial.payments.review.org`) |
| `event.staff.manage` | Quản lý nhân sự sự kiện |
| `event.gates.manage` | Quản lý cổng và ca trực |
| `event.checkin.manual` | Check-in thủ công |
| `event.scanner.eligible` | Đủ điều kiện được xếp ca quét QR |

### 4.2. Ma trận quyền theo nguồn

Ký hiệu: ✓ có quyền. **L** là quyền người tạo, chỉ có nếu người tạo đang giữ mã quyền tổ chức cũ tương ứng (ví dụ
`catalog.events.update` cho `event.update`). — là không có quyền. Cột (Đ2) chỉ có hiệu lực từ Đợt 2.

| Mã quyền | Chủ/QT BTC | Người tạo | Quản lý SK | Bán vé (Đ2) | Kế toán (Đ2) | Điều phối (Đ2) | Soát vé |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `event.read` | ✓ | L | ✓ | ✓ | ✓ | ✓ | Lịch trực |
| `event.update` | ✓ | L | ✓ | — | — | — | — |
| `event.payout.update` | ✓ | L | — | — | — | — | — |
| `event.shows.manage` | ✓ | L | ✓ | — | — | — | — |
| `event.tickettypes.manage` | ✓ | L | ✓ | — | — | — | — |
| `event.maps.edit` | ✓ | L | ✓ | — | — | — | — |
| `event.media.upload` | ✓ | L | ✓ | — | — | — | — |
| `event.submit`, `event.cancel` | ✓ | L | — | — | — | — | — |
| `event.orders.read` | ✓ | L | ✓ (Đ2) | ✓ | ✓ | — | — |
| `event.attendees.read` | ✓ | L | ✓ (Đ2) | ✓ | — | ✓ | — |
| `event.attendees.email.read` | ✓ | L | — | — | — | — | — |
| `event.tickets.reissue` | ✓ | L | — | ✓ | — | — | — |
| `event.reports.operations.read` | ✓ | L | ✓ (Đ2) | — | — | ✓ | — |
| `event.finance.read` | ✓ | L | — | — | ✓ | — | — |
| `event.finance.export` | ✓ | L | — | — | ✓ | — | — |
| `event.payments.confirm` | ✓ | L | — | — | — | — | — |
| `event.payments.review` | ✓ | L | — | — | — | — | — |
| `event.staff.manage` | ✓ | — | — | — | — | — | — |
| `event.gates.manage` | ✓ | L | — | — | — | ✓ | — |
| `event.checkin.manual` | ✓ | L | — | — | — | ✓ | — |
| `event.scanner.eligible` | — | — | — | — | — | — | ✓ |

Ghi chú:

- `event.scanner.eligible` chỉ đến từ vai trò `event_scanner` (Q1). Chủ BTC muốn quét phải tự gán vai trò này.
- Quyền quét thực tế vẫn cần thêm phân ca theo suất diễn, cổng và thời gian (mục 6).
- Ma trận này là một bảng hằng duy nhất trong backend (`EventPermissionMatrix`). Frontend nhận danh sách quyền đã tính sẵn
  từ API, không tự suy luận lại.

### 4.3. Trường dữ liệu đơn hàng theo vai trò (Đợt 2)

| Trường | Chủ/QT BTC | Quản lý SK | Bán vé | Kế toán |
|---|:-:|:-:|:-:|:-:|
| Mã đơn, vé, trạng thái đơn | ✓ | ✓ | ✓ | ✓ |
| Tổng tiền từng đơn, trạng thái thanh toán, phương thức | ✓ | ✓ | ✓ | ✓ |
| Phí nền tảng, số tiền thực nhận của từng đơn | ✓ | — | — | ✓ |
| Tổng doanh thu, tổng phí trên báo cáo | ✓ | — | — | ✓ |
| Email người mua | Đầy đủ | Đã che | Đã che | Đã che |
| Tài khoản nhận tiền của sự kiện | ✓ | — | — | Chỉ đọc |

Backend chỉ trả các trường được phép. Không được trả đủ rồi để frontend tự ẩn.

### 4.4. Hợp đồng trong `Ticketing.Core`

```csharp
public interface IEventAccessEvaluator
{
    Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken ct);
    Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken ct);

    // Dùng cho danh sách: trả tập eventId người dùng có quyền, để lọc TRƯỚC khi phân trang, đếm, tổng hợp, xuất file.
    Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
        Guid userId, Guid? organizationId, string eventPermission, CancellationToken ct);
}

public interface IEventStaffDirectory
{
    // Admission dùng khi cấp ca và khi quét. Trả cả thời điểm bản ghi hết hiệu lực để kẹp hạn ca trực.
    Task<ScannerEligibility> GetScannerEligibilityAsync(Guid userId, Guid showId, DateTime at, CancellationToken ct);
    Task<IReadOnlyList<EventStaffDto>> ListEligibleScannersAsync(Guid eventId, CancellationToken ct);
}

IEventMembershipService   // phân công, đổi vai trò và hạn, thu hồi
IEventInvitationService   // Đợt 2
```

Thay đổi so với bản đầu: `CanAsync` **không nhận `organizationId`**. Tổ chức luôn được suy ra từ sự kiện. Người ngoài BTC
không có tổ chức để truyền, và tham số do người gọi đưa vào có thể sai lệch với dữ liệu thật. `EventAccessDto` trả về tổ
chức sở hữu, các nguồn quyền, vai trò, danh sách mã quyền thực tế và thời hạn.

`AccessibleEventIdsAsync` trả danh sách id đã tính xong, không trả `IQueryable`. Các module dùng chung một PostgreSQL
(ADR 012) nhưng mỗi module có `DbContext` riêng, và EF không ghép được truy vấn giữa hai `DbContext`. Module gọi đưa danh
sách này vào điều kiện `= ANY(...)` của truy vấn của mình. Số sự kiện của một người là nhỏ nên chi phí chấp nhận được.
`organizationId` ở đây chỉ để thu hẹp danh sách cho màn hình cấp BTC, không phải nguồn quyền. Bên trong Catalog,
repository dùng bản `IQueryable` nội bộ.

### 4.5. Thứ tự đánh giá quyền

1. Kiểm tra phiên đăng nhập và trạng thái tài khoản.
2. Lấy sự kiện và tổ chức sở hữu từ dữ liệu. Không thấy sự kiện thì trả 404.
3. Gom các nguồn quyền:
   - **BTC**: người dùng là thành viên `active` của tổ chức sở hữu và có `catalog.events.manage.org`. Áp dụng `deny`
     hiện có của `user_permissions` (H9).
   - **Người tạo**: `OrganizerId == userId`, là thành viên `active` của tổ chức sở hữu (Q5), áp dụng quyền tổ chức cũ
     sau deny.
   - **Nhân sự sự kiện**: bản ghi `event_members` có hiệu lực theo mục 3.2, cộng dồn quyền của các vai trò.
4. Hợp nhất quyền của các nguồn.
5. Kiểm tra điều kiện nghiệp vụ: trạng thái sự kiện, MFA cho thao tác đặc quyền, phân ca khi quét.
6. Không có nguồn nào cho quyền thì từ chối. Người không có quyền `event.read` nhận 404 thay vì 403 để không lộ sự kiện tồn tại.

---

## 5. API và giao diện

### 5.1. API

Tiền tố `/api/catalog/events/{eventId}`. Mọi thao tác ghi dùng `rowVersion` và trả `409` khi xung đột. Audit và outbox
ghi cùng giao dịch với thay đổi.

| Method | Endpoint | Quyền | Đợt |
|---|---|---|---|
| GET | `/api/catalog/events/assigned` | Đã đăng nhập | 1 |
| GET | `/{eventId}/access` | Có bất kỳ quyền nào trên sự kiện | 1 |
| GET | `/{eventId}/members` | `event.staff.manage` | 1 |
| GET | `/{eventId}/members/candidates` | `event.staff.manage` | 1 |
| POST | `/{eventId}/members` | `event.staff.manage` | 1 |
| PATCH | `/{eventId}/members/{memberId}` | `event.staff.manage` | 1 |
| DELETE | `/{eventId}/members/{memberId}` | `event.staff.manage` | 1 |
| GET | `/{eventId}/staff` | `event.gates.manage` | 1 |
| PUT | `/{eventId}/payout` | `event.payout.update` | 1 |
| GET | `/{eventId}/members/history` | `event.staff.manage` | 2 |
| GET, POST | `/{eventId}/invitations` | `event.staff.manage` | 2 |
| POST | `/{eventId}/invitations/{id}/resend` | `event.staff.manage` | 2 |
| DELETE | `/{eventId}/invitations/{id}` | `event.staff.manage` | 2 |
| GET, POST | `/api/v1/me/event-invitations`, `…/{id}/accept`, `…/{id}/decline` | Người được mời | 2 |
| GET | `/api/identity/organizations/{orgId}/members/{userId}/external-event-access` | Quản lý thành viên BTC | 2 |

- `DELETE /members/{memberId}` trả kèm số ca trực bị ảnh hưởng để giao diện hiển thị trước khi xác nhận.
- Đợt 1, `POST /members` từ chối vai trò Đợt 2 với lỗi `ROLE_NOT_AVAILABLE`.
- `PUT /{eventId}/payout` tách khỏi `UpdateEventCommand` (H3). Khi flag bật, `UpdateEventCommand` bỏ qua mọi trường tài
  khoản nhận tiền (giữ giá trị đang lưu), để form sửa sự kiện mang dữ liệu cũ hoặc bị ẩn trường không ghi đè được tài
  khoản vừa đổi; giao diện gọi riêng `/payout` khi các trường này đổi. `GET`, `PUT`, submit và hủy sự kiện chỉ trả trường
  này cho người có `event.payout.update` hoặc `event.finance.read`.
- Cập nhật OpenAPI và TypeScript DTO.

### 5.2. Giao diện cấp BTC

```text
Trung tâm ban tổ chức
├── Tổng quan
├── Sự kiện
├── Đơn hàng
├── Tra cứu vé
├── Địa điểm & sơ đồ
└── Thành viên BTC & quyền
```

- Trang Thành viên BTC hiển thị vai trò cấp tổ chức và số sự kiện được phân công. Quy trình thêm và gỡ thành viên BTC giữ
  nguyên.
- Danh sách sự kiện và đơn hàng cấp BTC dùng `AccessibleEventIdsAsync` thay cho điều kiện `OrganizerId`.
- Đợt 2: khi cho thành viên rời BTC, hộp xác nhận liệt kê các quyền sự kiện dạng bên ngoài còn lại của người đó và có lựa
  chọn "Thu hồi luôn" (Q9).

### 5.3. Giao diện cấp sự kiện

Thay hành vi chuyển hướng hiện tại của `EventTeamPage` bằng trang nhân sự riêng.

```text
Sự kiện / Summer Festival / Nhân sự sự kiện

Nhân sự sự kiện                          + Thêm nhân sự

Thành viên (24)     Lời mời (3)     Lịch sử          ← hai tab sau có từ Đợt 2

Tìm kiếm nhân sự...       Vai trò ▾       Trạng thái ▾

Họ tên              Nguồn       Vai trò        Thời hạn          ⋯
Nguyễn Minh Anh     BTC         Quản lý        Không giới hạn
Trần Hoàng Nam      Bên ngoài   Bán vé         31/03/2027
Lê Ngọc Mai         BTC         Soát vé        Không giới hạn
```

- Một bảng chính, phân cách bằng đường kẻ và khoảng trắng, hạn chế khung nhóm.
- Drawer Thêm nhân sự: **Chọn từ BTC** (Đợt 1) và **Mời qua email** (Đợt 2). Nhập email của thành viên BTC thì drawer
  tự chuyển sang Chọn từ BTC (Q8).
- Chọn nhiều vai trò, xem trước quyền sẽ có, đặt hạn.
- Chủ và quản trị BTC hiện ở một khối riêng phía trên bảng với nhãn "Kế thừa từ BTC", không phải bản ghi để thu hồi.
  Nếu họ cũng được gán `event_scanner` thì có thêm một dòng trong bảng.
- Trạng thái "Tạm khóa" hiển thị khi thành viên BTC đang bị tạm ngưng (Q4).
- Khi thu hồi, hiển thị số ca trực bị ảnh hưởng và các quyền còn lại từ nguồn khác.
- Màn hình phân ca chỉ liệt kê nhân sự từ `GET /{eventId}/staff`.

`EventAccessProvider` gọi `GET /{eventId}/access` và cấp quyền cho menu, route guard và từng nút thao tác. Khi đổi sự
kiện, provider hủy request cũ và xóa dữ liệu của sự kiện trước.

### 5.4. Tài khoản cộng tác viên bên ngoài (Đợt 2)

- Mục **Sự kiện được phân công** trên desktop và mobile, dùng `GET /api/catalog/events/assigned`.
- Người ngoài BTC mở thẳng sự kiện được giao, không cần chọn tổ chức. Không tạo membership BTC ngầm.
- Đợt 1 cũng hiện mục này cho thành viên nội bộ chỉ có quyền qua phân công.

---

## 6. Check-in, thu hồi và đồng bộ offline

### 6.1. Điều kiện được quét vé

```text
Bản ghi nhân sự sự kiện có hiệu lực (mục 3.2)
        ↓
Có vai trò event_scanner
        ↓
Phân ca còn hiệu lực cho đúng suất diễn và cổng
        ↓
Thời điểm quét nằm trong khoảng hiệu lực của ca
        ↓
Được phép quét
```

### 6.2. Thay đổi trong Admission

| Thay đổi | Đợt | Phụ thuộc flag |
|---|---|---|
| `IsAssignedAsync` kiểm thêm thành viên BTC `active` qua `IOrganizationStaffDirectory`, đóng lỗ hổng H6 | 1 | Không |
| `GrantAssignmentAsync` kiểm `event.gates.manage` và `IEventStaffDirectory` thay cho `STAFF_NOT_ACTIVE_ORG_MEMBER`, ghi `EventMemberId` | 1 | Có |
| Kẹp `ValidUntil` của ca theo `expires_at` của bản ghi nhân sự | 1 | Có |
| Khi quét, lấy ca, tải dữ liệu offline và đồng bộ: kiểm `GetScannerEligibilityAsync` | 1 | Có |
| Cho phép người ngoài BTC được xếp ca | 2 | Có |

Mỗi lần quét có thêm một truy vấn có index. Cần đo độ trễ ở Phase 1.7. Không được cache kết quả lâu hơn một request.

### 6.3. Thu hồi

Thu hồi được **ghi sẵn vào bảng**, không chỉ tính lúc kiểm tra, để vẫn có hiệu lực khi tắt flag (Q11):

| Sự kiện | Hành động |
|---|---|
| Thu hồi bản ghi nhân sự hoặc gỡ `event_scanner` | Trong cùng giao dịch, Catalog ghi outbox `EventMemberScannerRevoked`. Admission xử lý và đặt `RevokedAt` cho các ca liên quan |
| Thành viên rời BTC | Identity ghi outbox `OrganizationMemberLeft`. Catalog đặt `revoked_at`, `revoke_reason = org_left` cho mọi bản ghi `internal` của tổ chức đó, rồi Admission thu hồi ca như trên |
| Bản ghi nhân sự hết hạn | Ca đã bị kẹp hạn nên tự hết. Một job định kỳ ghi `revoke_reason = expired` để dữ liệu nhất quán |
| Tạm ngưng thành viên BTC | Không ghi gì vào Catalog hay Admission. Chặn tính tại thời điểm kiểm tra (Q4) |

Trong khoảng thời gian outbox chưa xử lý xong, điều kiện có hiệu lực ở mục 3.2 vẫn chặn quyền ngay ở request kế tiếp.

### 6.4. Đồng bộ offline

Thiết bị mất mạng không nhận được thu hồi ngay, nên backend kiểm tra lại khi đồng bộ. Mỗi lượt quét được so với thời
điểm quét:

- Chấp nhận nếu tại thời điểm quét, ca và bản ghi nhân sự đều còn hiệu lực. Ca có `EventMemberId` thì bản ghi còn hiệu
  lực tại thời điểm quét phải đúng là bản ghi đó: người bị thu hồi rồi được phân công lại không làm ca cũ sống lại trước
  khi Admission xử lý tin thu hồi. Ca cũ chưa gắn `EventMemberId` chỉ xét theo người và thời điểm.
- Vai trò `event_scanner` phải được gán (`assigned_at`) từ trước thời điểm quét.
- Cấp lại cùng (nhân viên, suất, cổng) mà khác bản ghi nhân sự, hiệu lực hoặc quyền thì ca cũ được đóng từ lúc cấp lại
  và tạo ca mới, không sửa tại chỗ. Tin kẹp hạn chỉ áp lên ca cấp trước thời điểm của tin, để tin cũ đến muộn không cắt
  ca vừa cấp theo hạn mới.
- Từ chối nếu thời điểm quét sau `revoked_at` của ca hoặc bản ghi nhân sự, sau `expires_at`, hoặc sau `suspended_at` khi
  người đó vẫn đang bị tạm ngưng.
- Giới hạn đã biết: một chu kỳ tạm ngưng rồi khôi phục xảy ra trọn trong lúc thiết bị mất mạng sẽ không bị phát hiện, vì
  `suspended_at` đã bị xóa. Chấp nhận giới hạn này ở phiên bản đầu.

Ứng dụng Android đang dùng WebView của trang `/scanner`, nên phải kiểm thử cả web và Android.

---

## 7. Migration và bảo toàn dữ liệu

Thêm schema trước, đổi hành vi sau. Migration production chạy bằng bước release riêng theo quy trình dự án. Không tự chạy
migration hoặc sửa dữ liệu VPS trong quá trình phát triển.

| Bước | Đợt | Nội dung |
|---|---|---|
| M01 | 1 | Identity: `membership_generation`, `suspended_at`, hai mã quyền tổ chức mới và gán cho `org_owner`, `org_admin` |
| M02 | 1 | Catalog: `event_members`, `event_member_roles` |
| M03 | 1 | Admission: `EventMemberId` nullable và index |
| M04 | 1 | Công cụ chuyển dữ liệu phân ca hiện có |
| M05 | 1 | Đối chiếu dữ liệu, bật `EventMembershipV1` |
| M06 | 2 | Catalog: `event_invitations`, `event_invitation_roles` |

### 7.1. Quy tắc chuyển dữ liệu (M04)

- Giữ nguyên toàn bộ thành viên BTC, vai trò và người tạo sự kiện.
- Chủ và quản trị BTC nhận quyền kế thừa, không tạo bản ghi nhân sự cho từng sự kiện.
- Không tự phân công mọi thành viên BTC vào mọi sự kiện.
- Từ các ca chưa thu hồi và chưa hết hạn, xác định sự kiện qua `show_id`. Với mỗi cặp (sự kiện, người), tạo một bản ghi
  `internal` có vai trò `event_scanner` và `organization_membership_generation = 1`, rồi gắn `EventMemberId` cho các ca.
  Áp dụng cả với chủ và quản trị BTC đang có ca (Q1).
- Thành viên đang bị tạm ngưng vẫn được tạo bản ghi, vì tạm ngưng chỉ chặn tạm thời (Q4).
- Giữ nguyên ca đã kết thúc hoặc đã thu hồi để phục vụ lịch sử, không gắn `EventMemberId`.
- Đưa vào báo cáo ngoại lệ, xử lý trước khi bật flag: ca không xác định được sự kiện, ca có `OrganizationId` khác tổ chức
  sở hữu sự kiện, ca của người đã rời BTC.
- Công cụ hỗ trợ dry-run, chạy lại an toàn (không tạo bản ghi trùng nhờ unique index), và báo cáo số bản ghi trước và sau.

### 7.2. Feature flag `EventMembershipV1`

- Xây cơ chế flag đọc từ cấu hình (`Features:EventMembershipV1`) qua `IOptionsMonitor`, đổi được mà không cần build lại (H7).
- Flag tắt: các điểm đã chuyển dùng lại điều kiện `OrganizerId` cũ. Cấp ca dùng điều kiện thành viên BTC cũ. Bản sửa H6
  vẫn chạy.
- Chỉ bật khi schema, backend, dữ liệu và frontend đã tương thích.
- Rollback: tắt flag, giữ nguyên bảng mới. Thu hồi đã ghi vẫn có hiệu lực, không khôi phục ca cũ. Từ Đợt 2, cộng tác viên
  bên ngoài tạm mất quyền truy cập cho đến khi bật lại (Q11).

---

## 8. Thứ tự triển khai

Tạo nhánh `feat/event-membership` từ `feat/organizer-event-flow` (H12). Mỗi phase một commit riêng.

### Đợt 1

| Phase | Nội dung | Điều kiện hoàn thành |
|---|---|---|
| 1.1 | Hạ tầng feature flag, `EventPermissionMatrix`, ERD, M01 đến M03, gom luồng đổi trạng thái thành viên BTC | Tạo DB mới và nâng cấp DB cũ thành công |
| 1.2 | `IEventAccessEvaluator`, vòng đời bản ghi nhân sự, sửa H6 | Kiểm thử quyền theo nguồn, theo tổ chức và theo sự kiện đạt |
| 1.3 | API thành viên nội bộ, audit, outbox thu hồi | Phân công, đổi vai trò, thu hồi qua API đạt |
| 1.4 | Danh sách đầy đủ điểm `OrganizerId` (H1, H2). Catalog, sơ đồ, Media chuyển sang evaluator. Tách tài khoản nhận tiền (H3). Đọc địa điểm theo Q10 | Quản lý sự kiện sửa đúng sự kiện được giao, không đổi được tài khoản nhận tiền |
| 1.5 | Admission: nhân sự đủ điều kiện, cấp ca, kẹp hạn, thu hồi, offline sync | Thu hồi có hiệu lực đúng thời điểm, cả khi tắt flag |
| 1.6 | Thiết kế trong `ticketing.pen`, frontend: trang nhân sự, `EventAccessProvider`, phân ca, "Sự kiện được phân công" cho nội bộ | Hai cấp thành viên hoạt động độc lập trên giao diện |
| 1.7 | M04 dry-run trên bản sao DB, đo độ trễ quét, E2E, tài liệu, M05 | Đạt tiêu chí Đợt 1 ở mục 9 |

### Đợt 2

| Phase | Nội dung | Điều kiện hoàn thành |
|---|---|---|
| 2.1 | M06, API lời mời, email qua Notification | Luồng mời, gửi lại, thu hồi, chấp nhận, từ chối đạt |
| 2.2 | Giao diện người ngoài, tab Lời mời và Lịch sử, cảnh báo khi rời BTC | Cộng tác viên mở đúng sự kiện được giao |
| 2.3 | Vai trò bán vé, kế toán, điều phối cổng. Tách dữ liệu tài chính ở Booking, Payment, Ticketing và các controller ở `Ticketing.Api` theo mục 4.3. Mở đơn hàng và báo cáo vận hành cho quản lý sự kiện | Mỗi vai trò chỉ nhận đúng trường được phép |
| 2.4 | E2E cuối cùng, tài liệu | Đạt tiêu chí cuối cùng ở mục 9 |

---

## 9. Kiểm thử và tiêu chí nghiệm thu

Dữ liệu kiểm thử: hai BTC, ba sự kiện thuộc BTC A và một sự kiện thuộc BTC B. Mỗi sự kiện có nhiều suất diễn, hạng vé GA
và ghế ngồi, lịch diễn đến cuối tháng 3/2027.

### 9.1. Đợt 1

| Tình huống | Kết quả mong đợi |
|---|---|
| Chủ BTC mở sự kiện do người khác tạo | Toàn quyền nghiệp vụ phía BTC, kể cả tài khoản nhận tiền |
| Quản trị BTC quản lý nhân sự | Phân công, đổi vai trò, đổi hạn, thu hồi được |
| Người tạo sự kiện thông thường | Giữ quyền cũ, không quản lý nhân sự được |
| Người tạo bị tạm ngưng, rồi rời BTC | Tạm ngưng thì bị khóa, rời thì mất quyền trên sự kiện mình tạo (Q5) |
| Nhân viên nội bộ chỉ được giao sự kiện A | Không thấy B và C nếu không có nguồn quyền khác. Gọi API của B nhận 404 |
| Quản lý sự kiện | Sửa thông tin, lịch, vé, sơ đồ được. Không đổi được tài khoản nhận tiền, không gửi duyệt, không hủy, không thấy đơn hàng |
| Quản lý sự kiện sao chép sơ đồ địa điểm do người khác tạo | Sao chép được, sơ đồ gốc không đổi (Q10) |
| Chủ BTC chưa có `event_scanner` | Không được xếp ca (Q1) |
| Nhân viên soát vé chưa được xếp ca | Chưa quét được |
| Thành viên BTC bị tạm ngưng | Không quét được ở request kế tiếp. Khôi phục thì ca cũ chưa hết hạn quét lại được (Q4) |
| Nhân viên bị thu hồi quyền | Mất quyền ở request kế tiếp. Ca liên quan có `RevokedAt` |
| Tắt flag sau khi thu hồi | Ca đã thu hồi vẫn không quét được |
| Quét offline trước và sau thời điểm thu hồi | Lượt trước được chấp nhận, lượt sau bị từ chối |
| Thành viên rời rồi gia nhập lại BTC | Không tự khôi phục phân công cũ, `membership_generation` tăng |
| Hai người cùng cập nhật một bản ghi nhân sự | Người sau nhận `409` |
| M04 chạy lại | Không tạo bản ghi trùng, báo cáo trước và sau khớp |
| Khôi phục phiên bản ứng dụng | Dữ liệu thành viên, đơn hàng và lịch sử check-in được giữ nguyên |

### 9.2. Đợt 2

| Tình huống | Kết quả mong đợi |
|---|---|
| Cộng tác viên chưa thuộc BTC | Chấp nhận lời mời và mở đúng sự kiện, không có membership BTC |
| Chấp nhận bằng tài khoản có email khác email được mời | Bị từ chối |
| Mời email đang là thành viên BTC | Không tạo lời mời, giao diện chuyển sang phân công nội bộ (Q8) |
| Chấp nhận lời mời đồng thời với thu hồi | Chỉ một trạng thái cuối hợp lệ |
| Cộng tác viên vào BTC rồi rời BTC | Quyền bên ngoài còn nguyên. Hộp xác nhận rời BTC có cảnh báo và tùy chọn thu hồi (Q9) |
| Một người tham gia nhiều BTC | Mỗi sự kiện có quyền độc lập |
| Bán vé | Thấy tổng tiền từng đơn, email đã che. Không thấy phí, thực nhận, doanh thu, tài khoản ngân hàng, không xác nhận thu tiền được |
| Kế toán | Xem, đối soát, xuất báo cáo tài chính. Không xác nhận thu tiền được |
| Quản lý sự kiện | Thấy đơn hàng và báo cáo vận hành, không thấy doanh thu (Q2) |
| Tắt flag | Người ngoài mất quyền truy cập, bật lại thì có lại (Q11) |

Mỗi đợt chạy unit test, integration test PostgreSQL, kiểm thử API, Vitest, TypeScript, ESLint, production build và E2E
trên trình duyệt. Kiểm tra cả giao diện lẫn dữ liệu thực tế API trả về, nhất là các trường bị ẩn theo mục 4.3.

**Tiêu chí hoàn thành Đợt 1:** một thành viên nội bộ có thể là quản lý sự kiện A và nhân viên soát vé sự kiện C, mỗi sự
kiện có phạm vi quyền độc lập, và không nhận thêm quyền quản trị BTC ngoài ý muốn.

**Tiêu chí hoàn thành cuối cùng:** một tài khoản có thể là quản lý sự kiện A, kế toán sự kiện B và nhân viên soát vé sự
kiện C, mỗi sự kiện có phạm vi quyền độc lập, và không nhận thêm quyền quản trị BTC ngoài ý muốn.

---

## 10. Rủi ro còn lại

| Rủi ro | Cách xử lý |
|---|---|
| Sót điểm kiểm tra `OrganizerId` | Lập danh sách ở Phase 1.4 bằng tìm kiếm toàn mã. Thêm test kiến trúc cấm `OrganizerId ==` trong các khu vực đã chuyển |
| Độ trễ quét tăng vì có thêm truy vấn | Đo ở Phase 1.7. Nếu vượt ngưỡng, gộp kiểm tra nhân sự vào cùng truy vấn ca trực |
| Outbox thu hồi bị chậm | Điều kiện có hiệu lực ở mục 3.2 vẫn chặn ngay khi flag bật. Theo dõi độ trễ outbox |
| Tạm ngưng rồi khôi phục trong lúc thiết bị mất mạng | Giới hạn đã biết, ghi trong mục 6.4 |
| Phạm vi lớn so với thời gian đồ án | Đợt 1 tự đứng được. Đợt 2 có thể lùi mà không phải sửa lại Đợt 1 |
