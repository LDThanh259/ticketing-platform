# Báo cáo chức năng — UC09-02: Cập nhật địa điểm tổ chức

## 1. Tóm tắt chức năng

Organizer cập nhật tên và địa chỉ venue thuộc đúng owner/org. Handler dùng transaction riêng để khóa venue row trước khi kiểm tra event đã Published/Completed gắn với venue hay chưa. Nếu venue không tồn tại/ngoài scope hoặc đã có event công khai thì không cập nhật; nếu hợp lệ, các trường địa chỉ cùng UpdatedAt được lưu rồi trả HTTP 200.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC09-02 |
| UC Name | Cập nhật địa điểm tổ chức |
| Description | Sửa tên và địa chỉ venue chưa được event public sử dụng. |
| Actor(s) | Ban tổ chức có catalog.events.update. |
| Priority | Should have |
| Trigger | PUT /api/catalog/venues/{id:guid} |
| Pre-Condition(s) | Đăng nhập; organization context; permission update; venue thuộc actor/org. |
| Post-Condition(s) | Tên/địa chỉ/UpdatedAt thay đổi nếu venue chưa gắn event Published/Completed. |
| Basic Flow | 1. Client gửi venue ID và các trường.<br>2. API xác thực actor/org và venue scope.<br>3. Repository bắt đầu transaction, lock venue, kiểm tra event công khai.<br>4. Update Venue và commit.<br>5. Trả VenueDto. |
| Alternative Flow | Không có. |
| Exception Flow | Venue không tồn tại/không thuộc scope trả 404; đã gắn event Published/Completed trả conflict; tên không hợp lệ 400; lỗi DB rollback. |
| Business Rule(s) | Tên bắt buộc, trim; không sửa venue đã có event Published hoặc Completed. |
| Non-Functional Requirement | Venue row lock serialize update với thay đổi đồng thời; transaction bao gồm kiểm tra và update. |

## 3. Sequence diagram

![UC09-02 — Cập nhật địa điểm tổ chức](../diagrams/sequence/by-usecase/seq-UC09-02.png)

File chỉnh sửa: [seq-UC09-02.drawio](../diagrams/sequence/by-usecase/seq-UC09-02.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| venues | Id uuid; OrganizerId uuid NULL; OrganizationId uuid; Name varchar(300); Province, District, Ward varchar(100) NULL; AddressDetail varchar(500) NULL; CreatedAt, UpdatedAt timestamptz | Full entity SELECT; UPDATE Name, Province, District, Ward, AddressDetail, UpdatedAt. Id PK; OrganizationId/Name NOT NULL; index OrganizerId. |
| events | VenueId uuid; Status varchar(32) | EXISTS check VenueId và Status Published/Completed; VenueId là nullable loose reference, không FK vật lý; Status enum string, có index cùng StartAt. |

## 5. Mapping hành động người dùng và database

### 5.1 Cập nhật venue → PUT /api/catalog/venues/{id:guid}

- Handler: VenuesController.UpdateVenue → CatalogRepository.UpdateVenueIfUnpublishedAsync.
- Access: RequirePermission/catalog.events.update; actor/org context.
- Request: { name, province?, district?, ward?, addressDetail? }.
- Response: HTTP 200, ApiResponse<VenueDto>.
- Errors: 401/403; 404 khi ID hoặc owner/org không khớp; Conflict nếu event Published/Completed đã dùng venue; 400 khi name rỗng.
- DB theo thứ tự: BEGIN; SELECT venue scoped FOR UPDATE; EXISTS event public theo VenueId; nếu có thì rollback/return false; nếu không UPDATE venue fields và UpdatedAt; SaveChanges; COMMIT.

~~~sql
BEGIN;
SELECT * FROM public.venues WHERE "Id"=@id FOR UPDATE;
SELECT EXISTS (
  SELECT 1 FROM public.events
  WHERE "VenueId"=@id AND "Status" IN ('Published','Completed')
);
UPDATE public.venues
SET "Name"=@name,"Province"=@province,"District"=@district,
    "Ward"=@ward,"AddressDetail"=@addressDetail,"UpdatedAt"=@now
WHERE "Id"=@id;
COMMIT;
~~~

Transaction/lock/rollback: Repository rollback nếu venue không được cập nhật hoặc có lỗi; venue row giữ lock đến commit.
