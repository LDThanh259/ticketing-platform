# Báo cáo chức năng — UC09-03: Xem địa điểm tổ chức

## 1. Tóm tắt chức năng

Client đọc thông tin venue theo ID. Controller cho phép anonymous access và query tải Venue entity từ Catalog; venue không tồn tại trả 404. Luồng chỉ SELECT, không lọc theo owner hoặc organization, không ghi database, transaction hay lock. Response là VenueDto trong ApiResponse với HTTP 200.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC09-03 |
| UC Name | Xem địa điểm tổ chức |
| Description | Đọc thông tin địa chỉ venue theo ID. |
| Actor(s) | Khách chưa đăng nhập, ban tổ chức, client API. |
| Priority | Should have |
| Trigger | GET /api/catalog/venues/{id:guid} |
| Pre-Condition(s) | API Catalog hoạt động; ID là GUID. |
| Post-Condition(s) | Trả VenueDto hoặc not found; không đổi dữ liệu. |
| Basic Flow | 1. Client gửi venue ID.<br>2. API đọc entity theo ID.<br>3. Nếu có, ánh xạ VenueDto và trả HTTP 200. |
| Alternative Flow | Không có. |
| Exception Flow | Không có venue trả 404; lỗi database theo middleware chung. |
| Business Rule(s) | Endpoint anonymous; handler hiện không áp dụng owner/org filter. |
| Non-Functional Requirement | Read-only query; không transaction/row lock. |

## 3. Sequence diagram

![UC09-03 — Xem địa điểm tổ chức](../diagrams/sequence/by-usecase/seq-UC09-03.png)

File chỉnh sửa: [seq-UC09-03.drawio](../diagrams/sequence/by-usecase/seq-UC09-03.drawio).

## 4. Bảng dữ liệu liên quan

| Bảng | Cột đọc | Ràng buộc / quan hệ |
|---|---|---|
| venues | Id uuid; OrganizerId uuid NULL; OrganizationId uuid; Name varchar(300); Province, District, Ward varchar(100) NULL; AddressDetail varchar(500) NULL; CreatedAt, UpdatedAt timestamptz | Full entity read; Id PK; OrganizationId/Name NOT NULL; index OrganizerId. |

Event.VenueId tham chiếu lỏng, không có FK vật lý nên query này không join events.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc venue → GET /api/catalog/venues/{id:guid}

- Handler: VenuesController.GetVenue → CatalogRepository.GetVenueByIdAsync.
- Access: AllowAnonymous.
- Request: id GUID trong route; không body.
- Response: HTTP 200, ApiResponse<VenueDto>.
- Errors: 404 nếu không tồn tại; lỗi DB theo xử lý chung.
- DB: SELECT full venues row theo Id, ánh xạ response.

~~~sql
SELECT * FROM public.venues WHERE "Id"=@id;
~~~

Transaction/lock/rollback: SELECT only; không transaction tường minh, lock, DML hoặc rollback.
