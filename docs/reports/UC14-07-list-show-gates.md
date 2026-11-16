# UC14-07 — Xem danh sách cổng của suất diễn

## 1. Tóm tắt chức năng

Quản trị viên Admission xem các gate của một show trong organization hiện hành. API kiểm tra MFA, permission và scope show, rồi đọc full Gate entity theo ShowId và sắp xếp theo Code. Danh sách bao gồm cả gate Active và Inactive để quản trị viên có thể xem lịch sử trạng thái. Đây là thao tác chỉ đọc, không có transaction ghi hay row lock.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-07 |
| UC Name | Xem danh sách cổng của suất diễn |
| Description | Lấy danh sách gate đã cấu hình cho show thuộc organization. |
| Actor(s) | Quản trị viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | GET /api/admission/internal/shows/{showId:guid}/gates |
| Pre-Condition(s) | Đã đăng nhập, MFA, có X-Organization-Id và permission; show thuộc organization. |
| Post-Condition(s) | Trả danh sách gate; không thay đổi DB. |
| Basic Flow | 1. Client gửi showId.<br>2. API xác thực scope và permission.<br>3. GateStore đọc gate theo show, sắp theo code.<br>4. API trả showId và danh sách GateView. |
| Alternative Flow | Show chưa có gate: trả items rỗng.<br>Gate Inactive vẫn có trong kết quả. |
| Exception Flow | 401/403 authorization; 404 nếu show không thuộc organization hoặc không tồn tại; DB error theo handler chung. |
| Business Rule(s) | - Chỉ giới hạn theo ShowId sau khi show ownership đã được xác thực.<br>- Không lọc status.<br>- Không xóa gate vật lý. |
| Non-Functional Requirement | AsNoTracking; SELECT only, không transaction tường minh, không lock. |

## 3. Sequence diagram

![UC14-07 — Xem danh sách cổng của suất diễn](../diagrams/sequence/by-usecase/seq-UC14-07.png)

File chỉnh sửa: [seq-UC14-07.drawio](../diagrams/sequence/by-usecase/seq-UC14-07.drawio).

## 4. Bảng dữ liệu liên quan

### public.gates

ListAsync nạp full Gate entity, sau đó response ánh xạ toàn bộ GateView.

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID gate | PK |
| ShowId | uuid | ID show | NOT NULL |
| Code | varchar(64) | Mã gate | NOT NULL; unique cùng ShowId |
| Name | varchar(128) | Tên gate | NOT NULL |
| Status | varchar(32) | Active/Inactive | NOT NULL; enum dạng chuỗi |
| CreatedBy | uuid | Người tạo | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL |

Index unique (ShowId, Code), index (ShowId, Status), alternate principal key (Id, ShowId).

Scope show được resolve từ Catalog qua shows → events; permission được kiểm tra qua Identity. Các phụ thuộc này chỉ đọc; truy vấn vật lý Identity có thể phụ thuộc cache.

## 5. Mapping hành động người dùng và database

### 5.1 Liệt kê gate của show → GET /api/admission/internal/shows/{showId:guid}/gates

- Handler: AdmissionEndpoints.ListGatesAsync.
- Access: PrivilegedMfa; admission.assignment.manage; show thuộc organization header.
- Request: showId route.
- Đọc: SELECT full rows FROM gates WHERE ShowId=@showId ORDER BY Code.
- Response 200: { showId, items: [{ id, showId, code, name, status, createdBy, createdAt, updatedAt }] }.
- Lỗi: 401/403 thiếu quyền; 404 show ngoài scope/không tồn tại.
- Transaction/lock/rollback: read-only; không có mutation, lock hoặc rollback.
