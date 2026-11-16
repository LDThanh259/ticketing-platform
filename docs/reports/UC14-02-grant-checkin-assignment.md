# UC14-02 — Phân công nhân viên cho suất và cổng

## 1. Tóm tắt chức năng

Quản trị viên organization phân công một nhân viên đang hoạt động vào cổng của một suất diễn. Server tự đặt organization, actor, permission và khoảng hiệu lực mặc định; caller chỉ được override cửa sổ lịch khi có permission riêng và lý do hợp lệ. Giao dịch kiểm tra membership, show, gate và lịch, sau đó upsert assignment đang hoạt động và ghi audit cùng transaction. Khóa chia sẻ gate row giúp cấp assignment phối hợp với thao tác vô hiệu hóa gate.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-02 |
| UC Name | Phân công nhân viên cho suất và cổng |
| Description | Tạo hoặc cập nhật assignment check-in cho staff/show/gate. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | POST /api/admission/internal/assignments |
| Pre-Condition(s) | - Đăng nhập, MFA, có X-Organization-Id.<br>- Có quyền quản lý assignment.<br>- Staff là thành viên active; show thuộc organization; gate active và thuộc show. |
| Post-Condition(s) | - Assignment active được tạo/cập nhật.<br>- Audit admission.assignment.granted được ghi cùng transaction. |
| Basic Flow | 1. Client gửi staffUserId, showId, gateId và tùy chọn khoảng hiệu lực/override.<br>2. API kiểm tra quyền và đối chiếu organization request với header.<br>3. Kiểm tra membership, show, gate và trạng thái show.<br>4. Tính khoảng hiệu lực từ database clock; kiểm tra quyền/lý do nếu override.<br>5. Mở transaction, khóa gate bằng FOR SHARE, tạo hoặc cập nhật assignment active.<br>6. Ghi audit và commit; trả assignment. |
| Alternative Flow | - Assignment active cùng staff/show/gate thuộc cùng org: cập nhật quyền/ngày hiệu lực thay vì tạo dòng mới.<br>- Không gửi ngày: mặc định bắt đầu tại max(now, showStart−4h), kết thúc showEnd+24h.<br>- Có override hợp lệ: dùng cửa sổ do caller chỉ định. |
| Exception Flow | - Thiếu/không khớp ID hoặc organization: 400.<br>- Không có quyền: 403; nhân viên không active: 422 STAFF_NOT_ACTIVE_ORG_MEMBER.<br>- Show ngoài scope/không có: 404; show canceled hoặc gate không hợp lệ: 409/404 tương ứng.<br>- Assignment đang thuộc org khác: 403 ASSIGNMENT_OWNED_BY_ANOTHER_ORGANIZATION.<br>- Override thiếu quyền hoặc lý do dưới 10/trên 512 ký tự: 403/400.<br>- DB/audit lỗi: rollback toàn giao dịch. |
| Business Rule(s) | - Permission assignment được server đặt thành admission.checkin.execute.<br>- Gate phải active và thuộc đúng show.<br>- ValidUntil phải sau ValidFrom.<br>- Ngoài cửa sổ mặc định cần admission.assignment.schedule.override và lý do đã trim dài 10–512 ký tự.<br>- Active assignment được định danh bởi StaffUserId + ShowId + GateId với RevokedAt IS NULL. |
| Non-Functional Requirement | - Dùng database clock, transaction PostgreSQL và FOR SHARE trên gate khi relational provider.<br>- Unique partial index là hàng rào chống assignment active trùng.<br>- Ghi audit đồng transaction để không có mutation thành công thiếu audit. |

## 3. Sequence diagram

![UC14-02 — Phân công nhân viên cho suất và cổng](../diagrams/sequence/by-usecase/seq-UC14-02.png)

File chỉnh sửa: [seq-UC14-02.drawio](../diagrams/sequence/by-usecase/seq-UC14-02.drawio).

## 4. Bảng dữ liệu liên quan

### public.check_in_assignments

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID assignment | PK |
| StaffUserId | uuid | Nhân viên | NOT NULL; ID Identity, không có FK vật lý |
| ShowId | uuid | Suất diễn | NOT NULL; index cùng OrganizationId |
| GateId | uuid | Cổng | NOT NULL; FK ghép (GateId, ShowId) → gates(Id, ShowId), RESTRICT |
| OrganizationId | uuid | Organization cấp quyền | NOT NULL; index cùng ShowId |
| Permission | varchar(64) | Permission được gán | NOT NULL |
| ValidFrom | timestamptz | Bắt đầu hiệu lực | NOT NULL |
| ValidUntil | timestamptz NULL | Hết hiệu lực | NULL được phép |
| RevokedAt | timestamptz NULL | Thời điểm thu hồi | NULL nghĩa là chưa thu hồi |
| GrantedBy | uuid | Actor cấp | NOT NULL; không có FK vật lý |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL |

Unique partial index (StaffUserId, ShowId, GateId) WHERE RevokedAt IS NULL; index (OrganizationId, ShowId).

### public.gates

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID cổng | PK; alternate principal key cùng ShowId |
| ShowId | uuid | Suất sở hữu | NOT NULL |
| Code | varchar(64) | Mã cổng chuẩn hóa | NOT NULL; UNIQUE cùng ShowId |
| Name | varchar(128) | Tên cổng | NOT NULL |
| Status | varchar(32) | Active/Inactive | NOT NULL; enum dạng chuỗi |
| CreatedBy | uuid | Người tạo | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL |

Index (ShowId, Status). Gate được đọc để xác thực và khóa, không ghi ở use case này.

### public.audit_logs

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| id | uuid | ID audit | PK |
| actor_user_id | uuid NULL | Actor | FK → users.id, SET NULL |
| action | text | admission.assignment.granted | NOT NULL |
| target_type | text NULL | Loại target | NULL được phép |
| target_id | text NULL | ID assignment | NULL được phép |
| metadata_json | jsonb NULL | Metadata nghiệp vụ | NULL được phép |
| ip_address | text NULL | IP | NULL được phép |
| user_agent | text NULL | User agent | NULL được phép |
| created_at | timestamptz | Thời điểm ghi | NOT NULL |

### Bảng Identity/Catalog được xác thực

organization_members và users được dùng để xác nhận nhân viên active; permission evaluator kiểm tra quyền theo organization (có cache). Show được resolve qua shows → events.OrganizationId. Cách truy vấn vật lý authorization phụ thuộc cache; các bảng này chỉ đọc.

## 5. Mapping hành động người dùng và database

### 5.1 Cấp/cập nhật assignment → POST /api/admission/internal/assignments

- Handler: AdmissionEndpoints.GrantAssignmentAsync.
- Access: PrivilegedMfa; permission admission.assignment.manage theo organization header.
- Request: { staffUserId, showId, gateId, organizationId?, validFrom?, validUntil?, overrideReason? }. Server bỏ qua/đặt lại GrantedBy, Permission, organization và ngày mặc định; organization trong body nếu có phải khớp header.
- Response 200: { id, staffUserId, showId, gateId, organizationId, permission, validFrom, validUntil, revokedAt, grantedBy }.
- Đọc: membership active; show/event scope và lịch; gate trạng thái; DB clock; assignment active hiện có.
- Ghi: INSERT assignment mới hoặc UPDATE assignment cùng staff/show/gate; INSERT audit log. SQL tương đương dùng store EF; không phải SQL nguyên văn.
- Transaction/lock: bắt đầu transaction trước mutation; SELECT Id, ShowId, Status FROM gates WHERE Id=@id AND ShowId=@showId FOR SHARE; audit dùng cùng transaction; commit khi thành công, rollback cho mọi lỗi.
- Lỗi nghiệp vụ: 400 dữ liệu/override; 403 permission hoặc assignment thuộc org khác; 404 show/gate ngoài scope; 409 show canceled/trùng ràng buộc; 422 staff không active. Lỗi DB khác unique violation được ném lại sau rollback.
