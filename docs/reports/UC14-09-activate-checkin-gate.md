# UC14-09 — Kích hoạt lại cổng soát vé

## 1. Tóm tắt chức năng

Quản trị viên khôi phục một gate Inactive sang Active trong organization được chọn. API đọc gate và xác thực organization của show, sau đó cập nhật status cùng UpdatedAt và ghi audit trong transaction. Nếu gate đã Active, dữ liệu không đổi và thao tác vẫn trả GateView. Lịch sử check-in và assignment được giữ lại, nhưng khả năng sử dụng assignment phụ thuộc kiểm tra gate Active ở lúc quét.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-09 |
| UC Name | Kích hoạt lại cổng soát vé |
| Description | Chuyển gate sang trạng thái Active. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | POST /api/admission/internal/gates/{gateId:guid}/activate |
| Pre-Condition(s) | Đã đăng nhập, MFA, có organization context và permission quản lý assignment. |
| Post-Condition(s) | Gate Active; audit được ghi cùng transaction. |
| Basic Flow | 1. Client gửi gateId.<br>2. API kiểm tra permission, gate và scope show.<br>3. Mở transaction, chuyển Status=Active và cập nhật UpdatedAt nếu cần.<br>4. Ghi audit admission.gate.activated; commit, trả GateView. |
| Alternative Flow | Gate đã Active: không đổi dữ liệu, trả trạng thái hiện tại. |
| Exception Flow | - Gate không tồn tại/ngoài organization: 404.<br>- Không đủ quyền: 401/403.<br>- Lỗi database/audit: rollback. |
| Business Rule(s) | - Chỉ đổi trạng thái; không tạo/xóa assignment.<br>- Gate chỉ dùng cho check-in khi Active.<br>- Gate không bị xóa vật lý. |
| Non-Functional Requirement | Mutation và audit cùng transaction; cập nhật status lấy row lock độc quyền. |

## 3. Sequence diagram

![UC14-09 — Kích hoạt lại cổng soát vé](../diagrams/sequence/by-usecase/seq-UC14-09.png)

File chỉnh sửa: [seq-UC14-09.drawio](../diagrams/sequence/by-usecase/seq-UC14-09.drawio).

## 4. Bảng dữ liệu liên quan

### public.gates

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID gate | PK |
| ShowId | uuid | Show sở hữu | NOT NULL |
| Code | varchar(64) | Mã gate | NOT NULL; unique cùng ShowId |
| Name | varchar(128) | Tên gate | NOT NULL |
| Status | varchar(32) | Active/Inactive | NOT NULL; cập nhật sang Active |
| CreatedBy | uuid | Actor tạo | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL; cập nhật khi status đổi |

### public.audit_logs

INSERT ghi id, actor_user_id, action admission.gate.activated, target_type/target_id, metadata_json gồm showId, code, previousStatus, status, ip_address, user_agent, created_at. Mapping PostgreSQL dùng uuid, text, jsonb, timestamptz; actor FK → users.id SET NULL.

## 5. Mapping hành động người dùng và database

### 5.1 Activate gate → POST /api/admission/internal/gates/{gateId:guid}/activate

- Handler: AdmissionEndpoints.ActivateGateAsync.
- Access: PrivilegedMfa; admission.assignment.manage.
- Request: gateId route; không body.
- Đọc: SELECT gate theo ID; resolve show/event và kiểm tra organization scope.
- Ghi: nếu status khác Active, UPDATE gates SET Status='Active', UpdatedAt=@now WHERE Id=@id. INSERT audit_logs cùng transaction.
- Response 200: GateView gồm id, showId, code, name, status, createdBy, createdAt, updatedAt.
- Lỗi: 404 gate không tồn tại/ngoài org; 403 thiếu permission; lỗi cập nhật/audit rollback.
- Transaction/lock/rollback: transaction bao status update và audit; commit thành công, rollback khi lỗi.
