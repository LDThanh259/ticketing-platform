# UC14-05 — Tạo cổng soát vé

## 1. Tóm tắt chức năng

Quản trị viên organization tạo gate thuộc một show trong phạm vi organization. API kiểm tra permission/MFA, scope show, chuẩn hóa mã bằng trim và uppercase, trim tên, sau đó insert gate trạng thái Active và ghi audit trong cùng transaction. Mã gate duy nhất trong một show; nếu có request đồng thời trùng mã, unique constraint của PostgreSQL là hàng rào cuối. Gate không bị xóa vật lý để bảo toàn quan hệ với assignment và check-in.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-05 |
| UC Name | Tạo cổng soát vé |
| Description | Tạo một gate mới cho show được quản lý. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | POST /api/admission/internal/shows/{showId:guid}/gates |
| Pre-Condition(s) | Đã đăng nhập/MFA; organization context hợp lệ; có permission; show thuộc organization. |
| Post-Condition(s) | Gate Active và audit gate.created được lưu cùng transaction. |
| Basic Flow | 1. Client gửi showId, Code và Name.<br>2. API xác thực actor, permission và scope show.<br>3. Chuẩn hóa Code và Name; kiểm tra trường bắt buộc, giới hạn độ dài.<br>4. Mở transaction, kiểm tra trùng mã và insert gate Active.<br>5. Ghi audit và commit; trả GateView. |
| Alternative Flow | Mã trùng trong show trả 409 GATE_CODE_DUPLICATE. |
| Exception Flow | - Thiếu code/name hoặc vượt giới hạn: 400.<br>- Show ngoài organization/không có: 404.<br>- Thiếu permission: 403.<br>- Audit/database lỗi: rollback. |
| Business Rule(s) | - Code trim rồi uppercase invariant; tối đa 64 ký tự.<br>- Name trim; tối đa 128 ký tự.<br>- Unique (ShowId, Code).<br>- Gate mới có status Active. |
| Non-Functional Requirement | Insert và audit atomically; unique index xử lý race giữa hai request. |

## 3. Sequence diagram

![UC14-05 — Tạo cổng soát vé](../diagrams/sequence/by-usecase/seq-UC14-05.png)

File chỉnh sửa: [seq-UC14-05.drawio](../diagrams/sequence/by-usecase/seq-UC14-05.drawio).

## 4. Bảng dữ liệu liên quan

### public.gates

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID gate | PK |
| ShowId | uuid | Show sở hữu gate | NOT NULL |
| Code | varchar(64) | Mã đã chuẩn hóa | NOT NULL; UNIQUE cùng ShowId |
| Name | varchar(128) | Tên đã trim | NOT NULL |
| Status | varchar(32) | Trạng thái gate | NOT NULL; enum dạng chuỗi; giá trị ban đầu Active |
| CreatedBy | uuid | Actor tạo | NOT NULL |
| CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| UpdatedAt | timestamptz | Thời điểm sửa | NOT NULL |

Index unique (ShowId, Code), index (ShowId, Status), alternate principal key (Id, ShowId). Gate tham chiếu show logic qua Catalog; gate được tham chiếu bởi assignment/check-ins bằng composite FK có ON DELETE RESTRICT.

### public.audit_logs

INSERT audit gồm id, actor_user_id, action admission.gate.created, target_type, target_id, metadata_json, ip_address, user_agent, created_at. Kiểu mapping: uuid, text, jsonb, timestamptz; actor FK → users.id SET NULL.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo gate → POST /api/admission/internal/shows/{showId:guid}/gates

- Handler: AdmissionEndpoints.CreateGateAsync.
- Access: PrivilegedMfa; admission.assignment.manage; show phải thuộc organization header.
- Request: { code, name }.
- Chuẩn hóa/validation: code trim + uppercase; name trim; cả hai bắt buộc; max code 64, name 128.
- Đọc: resolver kiểm tra show → event → organization; GateStore kiểm tra code trùng theo show.
- Ghi: INSERT gates với Status=Active, CreatedBy actor, timestamps; INSERT audit_logs action admission.gate.created. EF SQL dưới đây mô tả tương đương.
- Response 200: GateView gồm id, showId, code, name, status, createdBy, createdAt, updatedAt.
- Lỗi: 400 input; 403 permission; 404 show ngoài scope/không tồn tại; 409 GATE_CODE_DUPLICATE cho check trùng hoặc unique violation 23505.
- Transaction/lock/rollback: transaction bắt đầu trước mutation; audit cùng transaction; commit thành công, rollback nếu conflict/audit/DB lỗi.
