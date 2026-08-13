# Booking consistency và chống overbooking

**Trạng thái:** Recommended design baseline  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu và invariant

Thiết kế phải giữ các invariant sau trong mọi retry, timeout và xử lý đồng thời:

1. Một reserved seat không thuộc hai active hold.
2. Tổng `held + sold` của GA không vượt capacity khả dụng.
3. Một hold chỉ chuyển thành tối đa một order hiệu lực.
4. Một payment success chỉ làm order paid một lần.
5. Mỗi order item chỉ phát hành đúng số ticket đã mua.
6. Check-in một ticket chỉ thành công một lần.

Availability hiển thị có thể eventual-consistent; quyết định hold/sell bắt buộc strongly consistent tại command boundary.

## 2. Nguồn dữ liệu chính thức

Khuyến nghị MVP dùng relational database làm **source of truth** cho inventory, hold, order và payment. Redis chỉ dùng cache/read acceleration/rate limiting khi cần, không phải bản ghi duy nhất quyết định quyền sở hữu ghế.

Lý do:

- Conditional update và unique constraint dễ kiểm chứng.
- Hold/order/payment nằm trong transaction rõ ràng.
- Recovery không phụ thuộc việc tái dựng trạng thái từ Redis TTL.
- Phù hợp modular monolith và tải MVP; benchmark quyết định khi nào cần reservation tier riêng.

## 3. Reserved seating hold transaction

Input: `showId`, danh sách `inventoryUnitIds`, `customer/session`, `idempotencyKey`.

Trong một database transaction:

1. Đọc/tạo idempotency record theo `(scope, actor, key)`.
2. Chuẩn hóa/sắp xếp unit IDs để giảm deadlock.
3. Lock các inventory rows hoặc conditional-update toàn bộ từ `Available` sang `Held`.
4. Cho phép reclaim row `Held` đã hết hạn theo server time trong cùng transaction hoặc expiry worker trước đó.
5. Xác minh số row cập nhật đúng bằng số requested; nếu thiếu, rollback toàn bộ.
6. Tạo `Hold` và `HoldItems`, đặt `ExpiresAt`.
7. Ghi outbox `InventoryHeld`.
8. Commit rồi trả cùng response cho mọi retry cùng key/fingerprint.

Không giữ một phần danh sách seat trừ khi API contract hỗ trợ explicit partial result; MVP khuyến nghị all-or-nothing.

### Conditional update minh họa

```sql
UPDATE inventory_units
SET status = 'HELD',
    active_hold_id = @hold_id,
    hold_expires_at = @expires_at,
    version = version + 1
WHERE show_id = @show_id
  AND inventory_unit_id = ANY(@unit_ids)
  AND (
       status = 'AVAILABLE'
       OR (status = 'HELD' AND hold_expires_at <= @db_now)
  );
```

Affected row count phải bằng requested count; database time là chuẩn.

## 4. General admission hold transaction

GA dùng bucket theo `(showId, ticketTypeId)`:

```text
available = sellable_capacity - sold_quantity - active_held_quantity
```

Trong transaction, lock bucket row, expire/reconcile lượng hold cần thiết hoặc dùng counter đã duy trì nhất quán, kiểm tra `requested <= available`, tăng held quantity và tạo hold items.

Constraint/check phải bảo đảm `held_quantity + sold_quantity <= sellable_capacity`. Không dùng read-then-write ngoài transaction.

## 5. Idempotency

Áp dụng cho:

- Create hold.
- Create order.
- Create payment attempt.
- Refund.
- Check-in request từ device khi có retry transport.

Record tối thiểu:

- `scope`, `actorId`, `idempotencyKeyHash`.
- Request fingerprint/hash.
- Status: Processing/Completed/FailedRetryable.
- Response status/body reference.
- Resource ID, created/expiry timestamps.

Cùng key + khác fingerprint trả `409 IDEMPOTENCY_KEY_REUSED`. Request đang xử lý trả kết quả cũ hoặc `409/425` với retry hint. Key có retention dài hơn retry window nghiệp vụ.

## 6. Chuyển hold thành order

Trong transaction:

1. Lock hold; kiểm tra `Active` và chưa hết hạn theo database time.
2. Kiểm tra actor/session sở hữu hold.
3. Load catalog price revision và tính giá tại server.
4. Tạo order + immutable price snapshots.
5. Đánh dấu hold `Converted` và liên kết order.
6. Kéo dài quyền inventory đến `order.ExpiresAt` nếu payment window khác hold window, trong giới hạn policy.
7. Ghi outbox `OrderCreated`.

Unique constraint trên `orders.hold_id` ngăn một hold tạo nhiều order.

## 7. Payment success và inventory sold

Webhook handler làm hai lớp:

### 7.1. Ingress transaction

- Xác minh signature/timestamp/provider account.
- Deduplicate theo `(provider, providerEventId)`.
- Lưu event normalized + raw payload đã mã hóa/redact.
- Trả acknowledgment nhanh sau khi durable persist.

### 7.2. Domain processing transaction

1. Lock payment attempt và order.
2. Xác minh amount/currency/order/provider reference.
3. Nếu order đã Paid, kết thúc idempotent.
4. Nếu order còn PendingPayment và reservation hợp lệ: mark payment Captured, order Paid, inventory Sold.
5. Ghi outbox `OrderPaid` để Ticketing phát hành vé.
6. Nếu order expired/cancelled: tạo `PaymentException` loại `LateSuccessRefundPending`, không phát hành ticket, không chiếm lại inventory và đưa giao dịch vào hàng chờ hoàn tiền VNPAY.

Không dựa vào browser redirect để mark Paid.

## 8. Ticket issuance

Consumer `OrderPaid`:

- Dùng inbox dedup theo event ID.
- Unique constraint `(order_item_id, sequence)` hoặc admission unit.
- Tạo đủ ticket trong transaction.
- Ghi `TicketsIssued` và delivery jobs qua outbox.
- Retry an toàn; nếu email lỗi không rollback ticket.

Order read model hiển thị `Paid, ticket issuance pending` nếu xử lý bất đồng bộ chưa xong.

## 9. Hold expiry

Không phụ thuộc duy nhất vào delayed message. Dùng kết hợp:

- Expiry worker query hold `Active AND ExpiresAt <= db_now` theo batch với row locking/skip locked.
- Khi command mới đụng inventory, cho phép reclaim hold expired trong transaction.
- Delayed job chỉ là trigger tối ưu latency, không là source of truth.

Expiry transaction kiểm tra trạng thái/ID trước khi release; không `DEL` hoặc update mù. Nếu hold đã Converted/Paid thì no-op.

## 10. Outbox và inbox

- Mọi domain event phát ra cùng transaction với state change được ghi vào outbox.
- Publisher gửi at-least-once; consumer phải idempotent qua inbox/unique constraints.
- Outbox có status, attempt, nextAttemptAt, lastError và retention.
- Poison message vào dead-letter sau ngưỡng retry và phát alert.
- Không triển khai dual write DB + MQ không có recovery.

## 11. Realtime availability

- Sau commit, outbox/event cập nhật read model và gửi SSE/WebSocket delta.
- Client nhận `resourceVersion`/sequence và deduplicate.
- Reconnect tải snapshot mới rồi tiếp tục delta.
- Availability trên UI chỉ là gợi ý; create-hold response mới là quyết định.
- CDN không cache public inventory response lâu; dùng short TTL hoặc private/no-store tùy endpoint.

## 12. Failure matrix

| Failure | Hành vi bắt buộc |
|---|---|
| Client timeout sau create hold commit | Retry cùng key trả hold cũ |
| DB deadlock | Transaction rollback, retry bounded với jitter |
| Outbox publisher down | State vẫn đúng; backlog metric/alert; publish sau |
| Duplicate webhook | Inbox/provider-event unique → no-op |
| Payment success sau expiry | Payment exception, reconciliation/refund policy |
| Ticket consumer lỗi | Order vẫn Paid; retry issuance idempotent |
| Realtime channel down | Command vẫn hoạt động; client refetch snapshot |
| Expiry worker down | On-access reclaim + alert backlog |
| Redis unavailable | Core booking vẫn đúng nếu Redis chỉ là cache |

## 13. Concurrency và isolation

- Bắt đầu với `READ COMMITTED` + explicit row locks/conditional updates/unique constraints.
- Tránh transaction dài và không gọi payment/network trong DB transaction.
- Lock rows theo thứ tự ổn định.
- Retry serialization/deadlock tối đa có giới hạn.
- Benchmark GA hot-row contention; chỉ shard bucket/reservation service khi số liệu yêu cầu.

## 14. Reconciliation jobs

- Payment provider captured nhưng order chưa Paid.
- Order Paid nhưng thiếu ticket.
- Inventory Sold không có Paid order.
- Active hold đã expiry quá grace period.
- Provider refund nhưng domain chưa Refunded và ngược lại.

Mỗi job tạo case/audit; auto-fix chỉ với rule deterministic và idempotent.

## 15. API error codes chính

- `INVENTORY_UNAVAILABLE`
- `HOLD_EXPIRED`
- `HOLD_NOT_OWNED`
- `ORDER_ALREADY_CREATED`
- `PRICE_CHANGED`
- `PAYMENT_AMOUNT_MISMATCH`
- `PAYMENT_LATE_SUCCESS`
- `REFUND_PENDING`
- `IDEMPOTENCY_KEY_REUSED`
- `CONCURRENT_MODIFICATION`

## 16. Kiểm thử bắt buộc

- 100–1.000 request đồng thời tranh cùng seat: đúng một hold thành công.
- GA capacity N với tổng request > N: tổng hold/sold không vượt N.
- Kill process ở mọi điểm giữa state change và publish: outbox phục hồi.
- Duplicate/reorder webhook: order/ticket không nhân đôi.
- Clock skew client không ảnh hưởng expiry.
- Payment success đồng thời expiry worker: kết quả theo lock/state policy, không mất tiền/vé âm thầm.
- Check-in đồng thời: đúng một accepted.

## 17. Quyết định cần benchmark/ADR

- Database engine và isolation cụ thể.
- Ngưỡng chuyển từ SQL-only sang Redis reservation front door.
- GA bucket sharding.
- SSE hay WebSocket.
- SLA/thao tác tự động hay thủ công cho hàng chờ hoàn tiền VNPAY.
- Refund bình thường có mở bán lại inventory hay không; mặc định hiện tại là không.
