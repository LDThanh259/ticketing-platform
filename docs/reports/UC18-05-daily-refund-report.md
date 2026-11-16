# UC18-05 — Xem báo cáo hoàn tiền theo ngày

## 1. Tóm tắt chức năng

Admin tài chính xem tổng hợp refund theo một ngày lịch UTC. API quy đổi ngày thành khoảng nửa mở `[00:00 UTC, ngày kế tiếp)`, lọc payment attempt có status Refunded và group theo currency. Response gồm số refund và tổng gross amount minor unit; phí provider không được cộng. Đây là query `AsNoTracking`, không ghi dữ liệu, mở transaction ghi hoặc lấy row lock.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC18-05 |
| Name | Xem báo cáo hoàn tiền theo ngày |
| Description | Tổng hợp count và gross amount của payment attempt đã refund theo currency trong ngày UTC. |
| Actors | Admin tài chính đã xác thực, MFA step-up và có quyền `financial.payments.review.global`. |
| Priority | Should have |
| Trigger | GET `/api/admin/payments/refunds/daily?date=YYYY-MM-DD` |
| Preconditions | Caller đáp ứng authorization/MFA/permission; query date parse được thành DateOnly. |
| Postconditions | Trả ngày UTC và totals theo currency; không thay đổi dữ liệu. |
| Basic flow | Chuyển date thành UTC start/end → lọc attempt Refunded trong khoảng → group currency → tính count/gross amount → sort currency và trả response. |
| Alternative flow | Nếu không có refund trong ngày, totals là danh sách rỗng. |
| Exception flow | Date không parse được bị model binding từ chối; authorization không đạt bị middleware từ chối. |
| Business rules | Khoảng ngày gồm start, không gồm end; chỉ tính attempt `Status=Refunded`; `grossRefundedMinor` cộng `AmountMinor`; không tính provider fees. |
| Non-functional requirements | Query `AsNoTracking`, tổng hợp trong database và dùng cancellation token. |

## 3. Sequence diagram

![UC18-05 — Xem báo cáo hoàn tiền theo ngày](../diagrams/sequence/by-usecase/seq-UC18-05.png)

File chỉnh sửa: [seq-UC18-05.drawio](../diagrams/sequence/by-usecase/seq-UC18-05.drawio).

## 4. Bảng dữ liệu liên quan

### payment_attempts — nguồn dữ liệu báo cáo

Query aggregate phía database, không materialize entity đầy đủ; các cột được đọc là Status, RefundedAt, Currency và AmountMinor.

| Cột | Kiểu | Mô tả và ràng buộc |
|---|---|---|
| Id | uuid | PK; được đếm gián tiếp bởi `COUNT(*)` |
| AmountMinor | bigint | NOT NULL; CHECK > 0; cộng gross refund |
| Currency | varchar(10) | NOT NULL; CHECK currency catalog; group/order |
| Status | varchar(40) | NOT NULL; CHECK payment enum; lọc Refunded |
| RefundedAt | timestamptz NULL | Cận thời gian báo cáo; NULL không thỏa filter |
| Indexes | — | UNIQUE (ActorId, OrderId, IdempotencyKey); UNIQUE ProviderReference; (OrderId, Status); (Provider, Status, NextReconciliationAt); unique partial OrderId cho Pending/UnknownPendingReconciliation và cho Paid |

Không đọc `provider_fee_records`; response đặt `providerFeesIncluded=false`. Không có DML hay quan hệ được join.

## 5. Mapping hành động người dùng và database

### 5.1 Đọc báo cáo ngày → GET `/api/admin/payments/refunds/daily`

- Handler: `PaymentEndpoints.DailyRefundReport`.
- Access: authenticated + `PrivilegedMfa` + `financial.payments.review.global`.
- Request: query `date` kiểu DateOnly.
- Response: 200 `{ date, timeZone: "UTC", providerFeesIncluded: false, totals: [{ currency, refundCount, grossRefundedMinor }] }`.
- Errors: date không hợp lệ bị model binding trả lỗi request; quyền không đạt bị authorization middleware từ chối.
- Trình tự: đặt `start` là UTC midnight và `end=start+1 day`; SELECT các attempt Refunded có `RefundedAt >= start AND RefundedAt < end`; GROUP BY Currency, `COUNT(*)`, `SUM(AmountMinor)`, sort currency. Không có filter theo provider và không join bảng phí.

~~~sql
-- SQL tương đương minh họa cho LINQ; aggregate chỉ đọc.
SELECT "Currency" AS currency,
       COUNT(*) AS "RefundCount",
       SUM("AmountMinor") AS "GrossRefundedMinor"
FROM payment_attempts
WHERE "Status" = 'Refunded'
  AND "RefundedAt" >= @startUtc
  AND "RefundedAt" < @endUtc
GROUP BY "Currency"
ORDER BY currency;
~~~

- Transaction/lock/rollback: không có DML, transaction ghi hoặc row lock; không có gì để rollback.
