# UC14-04 — Thu hồi phân công soát vé

## 1. Tóm tắt chức năng

Quản trị viên organization thu hồi một assignment thuộc organization của mình. API bắt đầu transaction, tìm assignment theo ID và organization, đặt RevokedAt cùng UpdatedAt nếu chưa bị thu hồi, ghi audit rồi commit. Gọi lại với assignment đã thu hồi là idempotent và vẫn ghi nhận audit theo luồng handler. ID của organization khác được xử lý như không tồn tại để tránh lộ dữ liệu. Không xóa vật lý assignment vì cần giữ lịch sử vận hành.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-04 |
| UC Name | Thu hồi phân công soát vé |
| Description | Đánh dấu assignment đã thu hồi trong phạm vi organization. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | POST /api/admission/internal/assignments/{assignmentId:guid}/revoke |
| Pre-Condition(s) | Đã đăng nhập, MFA, có organization context và permission quản lý assignment. |
| Post-Condition(s) | Assignment có RevokedAt; audit được ghi cùng transaction. |
| Basic Flow | 1. Client gửi assignmentId.<br>2. API xác thực permission.<br>3. Mở transaction và tìm assignment theo ID + organization.<br>4. Nếu chưa thu hồi, ghi RevokedAt và UpdatedAt.<br>5. Ghi audit, commit và trả thông tin assignment. |
| Alternative Flow | - Assignment đã revoked: không đổi thời điểm revoke; thao tác trả thành công idempotent.<br>- Assignment không có hoặc thuộc organization khác: trả 404. |
| Exception Flow | - Không có quyền: 401/403.<br>- Audit hoặc database lỗi: rollback cả thay đổi assignment.<br>- Organization context thiếu: truy cập bị từ chối. |
| Business Rule(s) | - Không hard-delete assignment.<br>- Truy vấn luôn giới hạn OrganizationId.<br>- Thu hồi không kiểm tra show còn hoạt động hay không. |
| Non-Functional Requirement | Mutation và audit cùng PostgreSQL transaction để giữ tính nhất quán. |

## 3. Sequence diagram

![UC14-04 — Thu hồi phân công soát vé](../diagrams/sequence/by-usecase/seq-UC14-04.png)

File chỉnh sửa: [seq-UC14-04.drawio](../diagrams/sequence/by-usecase/seq-UC14-04.drawio).

## 4. Bảng dữ liệu liên quan

### public.check_in_assignments

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID assignment | PK |
| StaffUserId | uuid | Nhân viên | NOT NULL; không FK vật lý |
| ShowId | uuid | Suất | NOT NULL |
| GateId | uuid | Cổng | NOT NULL; FK ghép với ShowId → gates |
| OrganizationId | uuid | Organization sở hữu assignment | NOT NULL; dùng filter bảo mật |
| Permission | varchar(64) | Permission được cấp | NOT NULL |
| ValidFrom | timestamptz | Bắt đầu hiệu lực | NOT NULL |
| ValidUntil | timestamptz NULL | Hết hiệu lực | NULL |
| RevokedAt | timestamptz NULL | Thời điểm thu hồi | NULL; được cập nhật |
| GrantedBy | uuid | Người cấp | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL; cập nhật khi revoke lần đầu |

### public.audit_logs

Ghi một dòng audit với ID, actor_user_id, action admission.assignment.revoked, target_type/target_id, metadata_json, ip_address, user_agent và created_at. Các cột tương ứng: uuid actor/ID, text cho action/target/IP/agent, jsonb metadata, timestamptz created_at; actor tham chiếu users với SET NULL. Audit insert dùng chung transaction với UPDATE assignment.

## 5. Mapping hành động người dùng và database

### 5.1 Thu hồi assignment → POST /api/admission/internal/assignments/{assignmentId:guid}/revoke

- Handler: AdmissionEndpoints.RevokeAssignmentAsync.
- Access: PrivilegedMfa; permission admission.assignment.manage theo organization header.
- Request: assignmentId route; không body.
- Đọc/ghi: transaction đọc assignment WHERE Id=@id AND OrganizationId=@org. Nếu RevokedAt IS NULL thì UPDATE RevokedAt=@now, UpdatedAt=@now; nếu đã có thời điểm thì không đổi dòng assignment.
- Ghi audit: INSERT audit_logs với action admission.assignment.revoked, cùng transaction.
- Response 200: id, staffUserId, showId, gateId, permission, revokedAt, revokedBy.
- Lỗi: 404 ASSIGNMENT_NOT_FOUND cho ID không có/ngoài org; 403 thiếu permission; lỗi lưu audit/DB rollback.
- Transaction/lock/rollback: transaction bao mutation và audit; commit khi thành công, rollback khi 404 hoặc lỗi trước commit.
