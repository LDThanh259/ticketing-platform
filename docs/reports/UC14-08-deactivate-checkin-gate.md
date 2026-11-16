# UC14-08 — Vô hiệu hóa cổng soát vé

## 1. Tóm tắt chức năng

Quản trị viên tạm dừng một gate thuộc organization của mình bằng cách chuyển Status sang Inactive. API đọc gate, kiểm tra show scope, mở transaction, cập nhật trạng thái nếu cần và ghi audit trong cùng transaction. Lệnh lặp lại trên gate đã Inactive là idempotent về dữ liệu. Gate không bị xóa; lịch sử check-in và assignment vẫn giữ nguyên.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-08 |
| UC Name | Vô hiệu hóa cổng soát vé |
| Description | Chuyển gate sang trạng thái Inactive. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | POST /api/admission/internal/gates/{gateId:guid}/deactivate |
| Pre-Condition(s) | Đã đăng nhập, MFA, có organization context và permission quản lý assignment. |
| Post-Condition(s) | Gate Inactive; audit được ghi cùng transaction. |
| Basic Flow | 1. Client gửi gateId.<br>2. API kiểm tra quyền, đọc gate và kiểm tra organization của show cha.<br>3. Mở transaction, đặt Status=Inactive và cập nhật UpdatedAt nếu trạng thái thay đổi.<br>4. Ghi audit admission.gate.deactivated; commit và trả GateView. |
| Alternative Flow | Gate đã Inactive: giữ nguyên UpdatedAt và trả trạng thái hiện tại; luồng audit vẫn được thực hiện. |
| Exception Flow | - Gate không tồn tại hoặc show ngoài organization: 404.<br>- Thiếu permission/MFA: 401/403.<br>- Lỗi cập nhật/audit: rollback. |
| Business Rule(s) | - Không hard-delete gate.<br>- Gate inactive không được dùng cho check-in hoặc cấp assignment mới.<br>- Assignment/check-in lịch sử không bị xóa hoặc sửa bởi hành động này. |
| Non-Functional Requirement | UPDATE trạng thái và audit đồng transaction; UPDATE lấy row lock độc quyền PostgreSQL, phối hợp với FOR SHARE từ check-in/cấp assignment. |

## 3. Sequence diagram

![UC14-08 — Vô hiệu hóa cổng soát vé](../diagrams/sequence/by-usecase/seq-UC14-08.png)

File chỉnh sửa: [seq-UC14-08.drawio](../diagrams/sequence/by-usecase/seq-UC14-08.drawio).

## 4. Bảng dữ liệu liên quan

### public.gates

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID gate | PK |
| ShowId | uuid | Show sở hữu | NOT NULL |
| Code | varchar(64) | Mã gate | NOT NULL; unique cùng ShowId |
| Name | varchar(128) | Tên gate | NOT NULL |
| Status | varchar(32) | Active/Inactive | NOT NULL; được cập nhật |
| CreatedBy | uuid | Actor tạo | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL; cập nhật khi đổi trạng thái |

### public.audit_logs

INSERT ghi id, actor_user_id, action admission.gate.deactivated, target_type/target_id, metadata_json gồm showId, code, previousStatus, status, ip_address, user_agent, created_at. Mapping PostgreSQL dùng uuid, text, jsonb, timestamptz; actor FK → users.id SET NULL.

## 5. Mapping hành động người dùng và database

### 5.1 Deactivate gate → POST /api/admission/internal/gates/{gateId:guid}/deactivate

- Handler: AdmissionEndpoints.DeactivateGateAsync.
- Access: PrivilegedMfa; admission.assignment.manage.
- Request: gateId route; không body.
- Đọc: SELECT gate theo ID; resolve show → event → organization và kiểm tra scope.
- Ghi: nếu status khác Inactive, UPDATE gates SET Status='Inactive', UpdatedAt=@now WHERE Id=@id. INSERT audit_logs cùng transaction.
- Response 200: GateView gồm id, showId, code, name, status, createdBy, createdAt, updatedAt.
- Lỗi: 404 gate không tồn tại/ngoài org; 403 permission; lỗi DB/audit rollback.
- Transaction/lock/rollback: bắt đầu transaction trước SetStatusAsync; commit sau audit; trạng thái không đổi vẫn trả thành công idempotent.
