# Yêu cầu phi chức năng

**Trạng thái:** Draft targets — quy mô/lịch pilot chưa chốt  
**Cập nhật:** 2026-08-13

## 1. Nguyên tắc

Mỗi NFR phải có metric, target, phạm vi đo và cách kiểm chứng. Các số dưới đây là baseline thiết kế, không phải SLA thương mại cho đến khi được Product/Operations phê duyệt.

> Quy mô và thời điểm pilot chưa được quyết định. Không dùng các con số capacity dưới đây để cam kết với organizer trước khi có traffic model và load-test evidence.

## 2. Capacity profile MVP

| Chỉ số | Baseline |
|---|---:|
| Published events | 10.000 |
| Shows/event | 20 |
| Seats/show | 50.000 |
| Concurrent viewers trên một hot show | 20.000 |
| Concurrent authenticated sessions toàn hệ thống | 50.000 |
| Peak availability reads | 5.000 RPS |
| Peak create-hold commands | 500 RPS |
| Peak payment webhooks | 200 RPS burst |
| Peak check-in/event | 100 requests/second |

Trước production phải có traffic model theo event thường/hot và headroom tối thiểu 2x cho burst ngắn.

## 3. Latency objectives

Đo server-side trong vùng triển khai chính, không gồm provider latency trừ khi ghi rõ:

| Operation | p50 | p95 | p99 |
|---|---:|---:|---:|
| Public catalog cached | 100 ms | 250 ms | 500 ms |
| Event/map snapshot | 150 ms | 400 ms | 800 ms |
| Availability snapshot | 150 ms | 400 ms | 800 ms |
| Create/release hold | 150 ms | 500 ms | 1.000 ms |
| Create order | 200 ms | 700 ms | 1.500 ms |
| Get order/payment status | 100 ms | 300 ms | 700 ms |
| Online check-in | 100 ms | 300 ms | 500 ms |

Error rate không được cải thiện giả bằng cách timeout sớm; timeout được tính failure.

## 4. Availability và reliability

- MVP service objective: 99,9% monthly cho booking API trong sales windows đã công bố.
- Public catalog target 99,9%; organizer reporting 99,5%.
- Không mất acknowledged order/payment webhook.
- Booking command ưu tiên consistency hơn availability khi source of truth không xác minh được.
- Maintenance ảnh hưởng sales window phải được organizer thông báo/approve.
- Error budget có burn-rate alerts ngắn và dài.

## 5. Durability và disaster recovery

- RPO relational transaction data ≤ 5 phút; mục tiêu PITR gần hơn nếu provider hỗ trợ.
- RTO booking core ≤ 60 phút cho MVP.
- RTO public catalog ≤ 30 phút nhờ cache/static assets.
- Backup tự động, mã hóa, tách quyền khỏi production operators.
- Restore drill ít nhất hàng quý trước scale lớn.
- Payment/order reconciliation bắt buộc sau restore/failover.

## 6. Consistency

- Zero tolerated overbooking theo invariant domain.
- Payment webhook/idempotent command xử lý at-least-once mà không nhân đôi side effect.
- Availability read model có thể lag ≤ 2 giây bình thường, ≤ 10 giây khi degraded; UI thể hiện stale nếu vượt ngưỡng.
- Organizer analytics có thể lag ≤ 5 phút, phải hiển thị thời điểm cập nhật.

## 7. Frontend performance

Đo p75 trên thiết bị/mạng mục tiêu bằng RUM:

- LCP ≤ 2,5 s.
- INP ≤ 200 ms.
- CLS ≤ 0,1.
- Initial customer JS gzip ≤ 200 KB, CSS ≤ 80 KB; map module lazy-load.
- Time-to-interactive seat map ≤ 3 s với map 10.000 seats trên thiết bị chuẩn.
- Pan/zoom target 60 FPS; p95 frame ≤ 32 ms khi degraded.
- Không tải organizer/admin/scanner bundle trên customer public route.

## 8. Scalability

- Stateless API nodes scale horizontal; session state không khóa vào một node.
- Database có connection budget và backpressure; không scale app vượt khả năng DB.
- Queue/outbox backlog có target drain time.
- Hot show được partition/cache theo `showId`; tránh global lock.
- Load shedding ưu tiên catalog/realtime trước command booking/payment.

## 9. Security

- TLS hiện hành cho transit; encryption at rest cho DB/object/backup.
- MFA cho privileged roles.
- OWASP ASVS Level 2 baseline; payment/admin critical controls review bổ sung.
- Secrets trong secret manager, rotation và least privilege.
- SAST, dependency, secret và container scan trong CI.
- Critical vulnerability: không release; High cần risk acceptance có hạn nếu chưa fix.
- Security logs và audit tamper-resistant theo khả năng nền tảng.

## 10. Privacy và compliance

- Data inventory và purpose cho mọi PII field.
- Data minimization, masking và audited export.
- Consent/terms version được lưu.
- Retention schedule theo dữ liệu và pháp lý Việt Nam được legal xác nhận.
- Data subject workflow không phá financial/audit obligations.
- Không gửi PII vào analytics/logs mặc định.

## 11. Accessibility và compatibility

- WCAG 2.2 AA cho customer purchase journey và organizer core flows.
- Hai phiên bản mới nhất của Chrome, Edge, Firefox, Safari; mobile Safari/Chrome theo traffic thực tế.
- Responsive từ 360 px viewport.
- Seat selection có alternative không phụ thuộc duy nhất vào canvas/màu.

## 12. Observability

- 100% request có correlation/trace ID.
- RED metrics cho API; USE metrics cho infrastructure.
- Business metrics: hold success/conflict/expiry, payment conversion, webhook lag, ticket issuance lag, check-in reject reasons.
- Distributed trace sampling ưu tiên error/slow/payment; không chứa secrets/PII.
- Alert phải map đến runbook và owner.

## 13. Maintainability và delivery

- Automated migration, rollback/roll-forward plan.
- API compatibility check và consumer contract tests.
- Critical module unit/integration coverage theo behavior/risk, không dùng coverage % đơn lẻ làm mục tiêu.
- Mean time to restore failed deployment mục tiêu ≤ 30 phút.
- Feature flags có expiry/owner; không tồn tại vĩnh viễn không quản lý.
- Dependency update cadence tối thiểu hàng tháng, urgent security theo SLA.

## 14. Operational degradation

| Dependency lỗi | Chế độ |
|---|---|
| Redis/cache | Bypass/DB có rate limit; booking consistency không đổi |
| Realtime | Polling/refetch snapshot; hiển thị stale state |
| Email/SMS | Order/ticket vẫn thành công; retry delivery |
| Analytics | Transaction tiếp tục; dashboard hiển thị lag |
| Payment provider | Không tạo attempt mới hoặc báo unavailable; không mất webhook đã nhận |
| Object storage map image | Fallback/error rõ; không cho hold sai map nếu identity không tải được |

## 15. Load/chaos acceptance gates

- Đạt target latency/error ở 1x expected peak trong 60 phút.
- Chịu burst 2x trong 5 phút mà không vi phạm inventory invariant.
- Recovery sau kill app node/queue publisher/expiry worker.
- Duplicate/reordered webhook không tạo side effect trùng.
- Database failover theo RTO và reconciliation thành công.
- Realtime disconnect/reconnect không làm client giữ state sai không thể phục hồi.

## 16. Các số cần Product/Ops xác nhận

- Quy mô và lịch mở bán của pilot.
- SLA thương mại với organizer.
- RPO/RTO ngân sách hạ tầng cho phép.
- Thiết bị/mạng mục tiêu tại cổng check-in.
- Retention/audit theo pháp lý.
- Performance budget theo analytics thiết bị người dùng thật.
