# Báo cáo chức năng — UC09-01: Tạo địa điểm tổ chức

## 1. Tóm tắt chức năng

Organizer có permission tạo venue mới trong organization hiện hành. Handler lấy user/org context, chuẩn hóa tên và địa chỉ, tạo Venue với owner IDs rồi lưu vào Catalog. ClientId có thể dùng làm venue ID để retry; nếu ID đã thuộc cùng scope trả venue cũ, còn scope khác trả Conflict. API trả HTTP 200 và không phát outbox.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC09-01 |
| UC Name | Tạo địa điểm tổ chức |
| Description | Tạo venue thuộc organizer và organization hiện tại. |
| Actor(s) | Ban tổ chức có catalog.events.create. |
| Priority | Should have |
| Trigger | POST /api/catalog/venues |
| Pre-Condition(s) | Đăng nhập; organization context; permission tạo event/venue. |
| Post-Condition(s) | Venue được lưu hoặc resource hiện hữu cùng scope được trả lại. |
| Basic Flow | 1. Client gửi tên và địa chỉ.<br>2. API xác thực actor/org.<br>3. Handler kiểm tra ClientId nếu có.<br>4. Tạo Venue và SaveChanges.<br>5. Trả VenueDto. |
| Alternative Flow | ClientId đã thuộc cùng organizer/org: trả venue hiện tại; nếu khác scope, conflict. |
| Exception Flow | Thiếu actor/org 401/403; tên rỗng hoặc database lỗi theo lỗi API chung. |
| Business Rule(s) | Tên bắt buộc và được trim; venue lưu organizerId và organizationId của request context. |
| Non-Functional Requirement | Idempotent retry khi ClientId được gửi; không có outbox hoặc external call. |

## 3. Sequence diagram

![UC09-01 — Tạo địa điểm tổ chức](../diagrams/sequence/by-usecase/seq-UC09-01.png)

File chỉnh sửa: [seq-UC09-01.drawio](../diagrams/sequence/by-usecase/seq-UC09-01.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc/ghi | Ràng buộc / quan hệ |
|---|---|---|
| venues | Id uuid; OrganizerId uuid NULL; OrganizationId uuid; Name varchar(300); Province, District, Ward varchar(100) NULL; AddressDetail varchar(500) NULL; CreatedAt, UpdatedAt timestamptz | INSERT toàn entity; Id PK; OrganizationId và Name NOT NULL; index OrganizerId. Không có FK tới Identity owner trong Catalog mapping. |

Không đọc/ghi events; event.VenueId là loose reference, không FK vật lý.

## 5. Mapping hành động người dùng và database

### 5.1 Tạo venue → POST /api/catalog/venues

- Handler: VenuesController.CreateVenue.
- Access: RequirePermission/catalog.events.create; actor từ ICurrentUserContext; organization từ X-Organization-Id.
- Request: { name, province?, district?, ward?, addressDetail?, clientId? }.
- Response: HTTP 200, ApiResponse<VenueDto>.
- Errors: 401/403; Conflict nếu ClientId thuộc owner/org khác; validation khi name rỗng; lỗi DB theo middleware.
- DB: nếu ClientId có, SELECT venues theo ID và kiểm tra scope; nếu không có row thì tạo Id=ClientId. INSERT venues và SaveChanges.

~~~sql
SELECT * FROM public.venues WHERE "Id"=@clientId;
INSERT INTO public.venues
("Id","OrganizerId","OrganizationId","Name","Province","District","Ward","AddressDetail","CreatedAt","UpdatedAt")
VALUES (@id,@actorId,@organizationId,@name,@province,@district,@ward,@addressDetail,now(),now());
~~~

Transaction/lock/rollback: SaveChanges tạo INSERT Catalog; không custom row lock hoặc outbox. Lỗi SaveChanges rollback đơn vị lưu của EF.
