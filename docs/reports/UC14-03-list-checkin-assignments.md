# UC14-03 — Xem danh sách phân công

## 1. Tóm tắt chức năng

Quản trị viên organization xem các assignment của một show. API kiểm tra MFA, organization context, quyền quản lý và quyền sở hữu show trước khi truy vấn assignment theo show lẫn organization. Danh sách được sắp theo gate rồi nhân viên; kết quả giữ lại các assignment đã thu hồi hoặc hết hạn để hỗ trợ tra cứu lịch sử. Đây là thao tác chỉ đọc, không có transaction ghi hay khóa dòng.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-03 |
| UC Name | Xem danh sách phân công |
| Description | Truy vấn các assignment của show trong organization hiện hành. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | GET /api/admission/internal/assignments?showId={guid} |
| Pre-Condition(s) | - Đã đăng nhập, MFA và có X-Organization-Id.<br>- Có quyền quản lý assignment.<br>- Show thuộc organization. |
| Post-Condition(s) | - Trả items của show; không thay đổi DB. |
| Basic Flow | 1. Client gửi showId.<br>2. API xác thực actor, permission và scope show.<br>3. Store lọc theo ShowId và OrganizationId, sắp GateId rồi StaffUserId.<br>4. API trả items gồm ID, staff/show/gate, ngày hiệu lực và revokedAt. |
| Alternative Flow | - Không có assignment: trả items rỗng.<br>- Assignment revoked/expired vẫn xuất hiện vì endpoint không áp dụng bộ lọc trạng thái hiện tại. |
| Exception Flow | - Không đăng nhập/MFA/quyền: 401/403.<br>- Show không thuộc organization hoặc không tồn tại: 404.<br>- Lỗi DB: lỗi hệ thống; không có thay đổi để rollback. |
| Business Rule(s) | - Tất cả kết quả giới hạn theo cả show và organization.<br>- Không lọc ValidUntil hoặc RevokedAt; đây là danh sách lịch sử assignment. |
| Non-Functional Requirement | - AsNoTracking, SELECT only, không transaction tường minh và không lock. |

## 3. Sequence diagram

![UC14-03 — Xem danh sách phân công](../diagrams/sequence/by-usecase/seq-UC14-03.png)

File chỉnh sửa: [seq-UC14-03.drawio](../diagrams/sequence/by-usecase/seq-UC14-03.drawio).

## 4. Bảng dữ liệu liên quan

### public.check_in_assignments

Store nạp full entity nên các cột sau được đọc; API chỉ trả một phần.

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID assignment | PK |
| StaffUserId | uuid | Nhân viên | NOT NULL; ID Identity, không FK vật lý |
| ShowId | uuid | Suất | NOT NULL |
| GateId | uuid | Cổng | NOT NULL; FK ghép GateId/ShowId → gates.Id/ShowId |
| OrganizationId | uuid | Organization | NOT NULL |
| Permission | varchar(64) | Permission | NOT NULL |
| ValidFrom | timestamptz | Bắt đầu hiệu lực | NOT NULL |
| ValidUntil | timestamptz NULL | Hết hiệu lực | NULL |
| RevokedAt | timestamptz NULL | Thời điểm thu hồi | NULL |
| GrantedBy | uuid | Người cấp | NOT NULL; không FK vật lý |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL |

Index phục vụ truy vấn: (OrganizationId, ShowId); unique partial (StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL.

Authorization dùng permission evaluator Identity và show resolver Catalog; chúng chỉ đọc. Số truy vấn vật lý Identity có thể thay đổi theo cache.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê assignment của show → GET /api/admission/internal/assignments?showId=...

- Handler: AdmissionEndpoints.ListAssignmentsAsync.
- Access: PrivilegedMfa; permission admission.assignment.manage; show phải nằm trong organization header.
- Request: query showId (GUID).
- Response 200: { showId, items: [{ id, staffUserId, showId, gateId, validFrom, validUntil, revokedAt }] }.
- Đọc: SELECT full check_in_assignments WHERE ShowId=@showId AND OrganizationId=@org ORDER BY GateId, StaffUserId. Không lọc revoked/expired.
- Lỗi: 401/403 authorization; 404 show ngoài scope/không tồn tại; lỗi DB theo handler chung.
- Transaction/lock/rollback: không có DML, transaction tường minh hay lock; không cần rollback.
