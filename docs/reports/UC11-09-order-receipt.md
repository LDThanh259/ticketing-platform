# UC11-09 — Xem biên nhận của đơn đã thanh toán

## 1. Tóm tắt chức năng

Người mua đọc thông tin người mua đã lưu trên order khi order thuộc actor hiện tại và có trạng thái Paid. Backend chỉ project họ tên, email và số điện thoại từ order; order chưa thanh toán, không tồn tại hoặc thuộc người khác cùng trả 404. Response được gắn Cache-Control: no-store và flow không ghi database.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC11-09 |
| Name | Xem biên nhận của đơn đã thanh toán |
| Description | Đọc receipt PII của order đã Paid trong owner scope. |
| Actors | Người mua vé đã đăng nhập. |
| Priority | Must have |
| Trigger | GET /api/booking/orders/{id:guid}/receipt |
| Preconditions | Authenticated session; order thuộc actor và Status=Paid. |
| Postconditions | Không đổi dữ liệu; response không được cache. |
| Basic flow | Resolve actor → SELECT receipt projection có filter OrderId/ActorId/Status=Paid → set Cache-Control no-store → trả response. |
| Alternative flow | Không có. |
| Exception flow | 401 actor thiếu; 404 order thiếu, không thuộc actor hoặc chưa Paid. |
| Business rules | Chỉ đơn đã Paid được đọc receipt; PII lấy từ snapshot order, không từ request. |
| Non-functional requirements | Owner scope ở query; Cache-Control no-store cho response PII. |

## 3. Sequence diagram

![UC11-09 — Xem biên nhận của đơn đã thanh toán](../diagrams/sequence/by-usecase/seq-UC11-09.png)

File chỉnh sửa: [seq-UC11-09.drawio](../diagrams/sequence/by-usecase/seq-UC11-09.drawio).

## 4. Bảng dữ liệu liên quan

### public.orders — chỉ đọc projection receipt

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; filter theo OrderId |
| ActorId | uuid | NOT NULL; filter theo actor hiện tại |
| Status | varchar(32) | NOT NULL; filter bằng Paid |
| BuyerFullName | varchar(200) NULL | PII trong receipt snapshot |
| BuyerEmail | varchar(254) NULL | PII trong receipt snapshot |
| BuyerPhone | varchar(20) NULL | PII trong receipt snapshot |
| Buyer-consent check | — | Buyer fields cùng TermsAccepted/TermsVersion/TermsAcceptedAt all-null hoặc đầy đủ và TermsAccepted IS TRUE |

Không join user profile; receipt lấy buyer snapshot trên orders. Quan hệ vật lý của order tới hold/FeePolicy không được truy vấn trong use case này.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc receipt → GET /api/booking/orders/{id:guid}/receipt

- Handler: `BookingPublicEndpoints.GetOrderReceiptAsync` → `BookingQueries.GetPaidOrderReceiptAsync`.
- Access: authenticated session; actor lấy từ `ICurrentUserContext`; read rate limit.
- Request: route `{id}` là OrderId UUID.
- Response: 200 `OrderReceiptView { buyerFullName, buyerEmail, buyerPhone }`; header `Cache-Control: no-store`.
- Errors: 401 thiếu actor; 404 nếu không tồn tại, không thuộc actor hoặc Status khác Paid.
- Đọc/ghi theo thứ tự: LINQ projection SELECT BuyerFullName/BuyerEmail/BuyerPhone với WHERE Id=@orderId AND ActorId=@actorId AND Status=Paid; không có DML.

~~~sql
SELECT "BuyerFullName", "BuyerEmail", "BuyerPhone"
FROM "orders"
WHERE "Id"=@orderId AND "ActorId"=@actorId AND "Status"='Paid';
~~~

- Transaction/lock/rollback: SELECT-only; không có transaction, lock hoặc rollback.
