# Admission — Runbook vận hành soát vé (Phase 9)

> Phạm vi: luồng check-in online và cấp/thu hồi phân công cổng.
> Mọi ngưỡng, retention và quy tắc SLA trong tài liệu này là **đề xuất của agent**, owner chưa
> chốt (xem `docs/product/decision-backlog.md`). Chỉ sửa ở `appsettings.json`/biến môi trường,
> không sửa trong code.

---

## 1. Quét nhầm vé (không có endpoint undo)

Phase 9 **không có** endpoint hoàn tác check-in (D2). Một lần quét nhầm là vĩnh viễn trong dữ
liệu nghiệp vụ. Quy trình hỗ trợ:

1. Staff báo lỗi kèm **mã vé (ticketId)**, **show**, **cổng**, **thời điểm quét** và **mã kết quả**
   mà scanner hiển thị.
2. Ops tra `check_ins` theo `ticket_id` để xác nhận đúng dòng cần xử lý:

   ```sql
   SELECT id, ticket_id, show_id, gate_id, staff_user_id, checked_in_at, outcome, correlation_id
   FROM check_ins WHERE ticket_id = '<ticketId>' ORDER BY checked_in_at;
   ```

3. Với vé NHẦM (quét nhầm cổng, quét nhầm người), quy trình mặc định là **không sửa dữ liệu**:
   - Nếu vẫn còn thời gian vào cổng: tái sử dụng vé bằng cách quét lại ở đúng cổng vẫn được
     (`AlreadyUsed` + `firstCheckedInAt`) — staff chấp nhận và ghi nhận việc quét lại.
   - Nếu cần vào cổng mà không quét lại được: đổi vé (issue vé mới) theo quy trình hỗ trợ chung của
     sản phẩm. **Không** xoá/sửa dòng `check_ins` bằng tay.
4. Với vé **thuộc người khác** bị quét nhầm: đây là sự cố an ninh (vé đã vào cổng sai người).
   Xử lý theo quy trình sự cố an ninh, đồng thời thu hồi phân công của staff nếu nghi ngờ lỗi hệ
   thống (mục 3).
5. Mọi sửa dữ liệu tay đều phải kèm phiếu bảo trì ghi rõ: ai, lúc nào, lý do, ticket hỗ trợ —
   và **không** chạy trên production nếu chưa có backup/point-in-time recovery theo quy trình.

> Vì sao không có undo: undo là đường lách mọi lỗi quét thành hợp lệ, và mọi lần undo đều phải
> thêm một lớp kiểm duyệt ở cổng vé lúc cao điểm. Owner có thể chốt ngược lại (mở D2) — khi đó
> phải có permission riêng, step-up MFA, lưu actor/lý do, và xử lý race undo-vs-quét mới.

---

## 2. Sự cố scanner (client quét)

| Triệu chứng | Kiểm tra | Xử lý |
|---|---|---|
| Mọi vé trả `INVALID_TOKEN` | `Admission:Qr` còn khớp `Ticketing:Qr`? Health `ticketing:admission-qr` | Sửa cấu hình, rollout lại |
| Mọi vé trả `EXPIRED_TOKEN` | Đồng hồ server lệch; key đã quá hạn? | Kiểm tra NTP; kiểm tra `NotAfter` của key |
| Scanner trả 429 liên tục | Đã vượt 120/phút theo staff, hoặc 600/phút theo IP/NAT? | Nâng ngưỡng tạm thời qua config nếu tải thật |
| Scanner không gửi `X-XSRF-TOKEN` | Cookie `XSRF-TOKEN` còn không? | Đăng nhập lại; nếu SPA dùng domain khác thì phải sửa CORS/CSRF, không tắt CSRF |
| Một vé quét lúc nào cũng `ALREADY_USED` | Đúng một dòng `check_ins` cho vé đó | Xem `first_checked_in_at`; nếu là quét nhầm đi mục 1 |
| Scanner offline | Mạng cổng | Check-in **không có** chế độ offline: vé chưa quét được là chưa vào cổng |
| Mọi vé trả `QR_KEYS_UNAVAILABLE` (503) | Health `ticketing:qr-signing` / `ticketing:admission-qr` | Lỗi cấu hình khóa, KHÔNG phải lỗi vé — xem mục 4 |

> Check-in không có chế độ offline có bộ đệm. Một máy quét rớt mạng vài giây thì không sao, nhưng
> nếu thiết kế offline buffer thì phải có cơ chế chống chấp nhận trùng khi kết nối lại — đó là
> thay đổi kiến trúc, cần owner duyệt riêng.

---

## 3. Thu hồi quyền staff (nghi ngờ lạm dụng)

```bash
# 1. Thu hồi phân công (hiệu lực ngay ở request kế tiếp — không cần chờ session hết hạn)
curl -X POST https://<api>/api/admission/internal/assignments/<assignmentId>/revoke \
  -H 'Cookie: ticketing_session=...' -H 'X-XSRF-TOKEN: ...'
```

1. Lấy danh sách phân công của staff:

   ```sql
   SELECT id, staff_user_id, show_id, gate_id, permission, valid_from, valid_until, revoked_at, granted_by
   FROM check_in_assignments WHERE staff_user_id = '<staffUserId>';
   ```

2. Thu hồi **tất cả** assignment đang hiệu lực của staff.
3. Nếu nghi ngờ credential bị lộ: khoá tài khoản qua Identity (không nằm trong phạm vi Admission),
   buộc đăng nhập lại, xoá session.
4. Kiểm tra lại hoạt động gần đây của staff:

   ```sql
   SELECT ticket_id, show_id, gate_id, checked_in_at, outcome
   FROM check_ins WHERE staff_user_id = '<staffUserId>'
   ORDER BY checked_in_at DESC LIMIT 200;
   ```

Mọi thao tác cấp/thu hồi đều ghi vào `audit_logs` với action `admission.assignment.granted` /
`admission.assignment.revoked`, metadata chỉ gồm id và scope (không có PII).

---

## 3b. Quản lý cổng (gate)

Cổng thuộc **đúng một show**. Tổ chức suy ra qua `show → event → organization`, nên mọi thao tác
cổng đều phải đi qua bước xác nhận show thuộc tổ chức trong header `X-Organization-Id`.

### Khai cổng cho một suất diễn

```bash
curl -X POST https://<api>/api/admission/internal/shows/<showId>/gates \
  -H 'Cookie: ticketing_session=...' -H 'X-XSRF-TOKEN: ...' \
  -H 'X-Organization-Id: <orgId>' \
  -H 'Content-Type: application/json' \
  -d '{"code":"A","name":"Cổng A"}'
```

Mã `code` được chuẩn hoá (cắt khoảng trắng, viết hoa) và phải **khác trong phạm vi show**: mã
trùng trong cùng show trả `409 GATE_CODE_DUPLICATE`. Cùng mã ở suất diễn khác là hợp lệ.

Xem lại cổng của show:

```bash
curl https://<api>/api/admission/internal/shows/<showId>/gates -H 'X-Organization-Id: <orgId>' ...
```

### Đóng cổng (không xoá)

```bash
curl -X POST https://<api>/api/admission/internal/gates/<gateId>/deactivate ...
curl -X POST https://<api>/api/admission/internal/gates/<gateId>/activate ...
```

Cổng `Inactive` không nhận quét vé mới và không cấp phân công mới, nhưng **lịch sử check-in cũ
vẫn đọc được để đối soát cửa**. Không có cách xoá: cổng có lịch sử bị FK `Restrict` chặn, và
ngay cả script SQL cũng không xoá được.

Triệu chứng khi staff báo "quét không được" mà phân công vẫn còn hiệu lực:

| Kiểm tra | Kết luận |
|---|---|
| `SELECT status FROM gates WHERE id = '<gateId>';` | `Inactive` → cổng đã đóng, mở lại hoặc cấp phân công cổng khác |
| `SELECT show_id FROM gates WHERE id = '<gateId>';` | Khác `showId` của phân công → phân công bị cấp sai cổng |
| Không có dòng | Cổng không tồn tại; xem mục 5b (migration) |

Cả ba trường hợp đều trả `403 CHECKIN_FORBIDDEN` — cùng một mã, không lộ ra cổng nào tồn tại.

---

## 5b. Triển khai bảng `gates` lên DB đang có dữ liệu

Rollout **hai bước**, vì lịch sử cũ đã có `gateId` mà chưa từng có bảng cổng:

| Bước | Migration | Làm gì |
|---|---|---|
| 1 | `20261002154325_AddAdmissionGates` | Tạo bảng `gates` + index. **Luôn chạy được**, tạo ra bảng RỖNG. |
| 2 | `20261002154326_AddCheckInGateForeignKeys` | Siết FK composite cho `check_ins` và `check_in_assignments`. |

**Bước 2 sẽ DỪNG** (ném exception `P0001`) nếu còn dòng lịch sử trỏ tới `gateId` không có
trong bảng `gates`:

```
Refusing to add gate foreign keys: N check-in row(s) and M assignment row(s) reference gate ids
that are not in the "gates" table. This migration does NOT invent gate rows from historical
(ShowId, GateId) pairs, because a pair carries no gate name, no organization and no active state
...
```

Đây là hành vi **cố ý**. Từ cặp `(ShowId, GateId)` không suy ra được tên cổng, tổ chức, hay cổng
đó còn dùng hay không — tự tạo cổng là bịa ra ownership mà không ai xác nhận.

Xử lý:

1. Xem cần backfill những cổng nào (dừng ở bước 1, bảng `gates` đã tồn tại):

   ```sql
   SELECT DISTINCT gate_id, show_id FROM (
       SELECT gate_id, show_id FROM check_ins
       UNION ALL
       SELECT gate_id, show_id FROM check_in_assignments
   ) h
   WHERE NOT EXISTS (SELECT 1 FROM gates g WHERE g.id = h.gate_id AND g.show_id = h.show_id);
   ```

2. **Đối chiếu với Operations** để biết mỗi cổng tên gì, rồi `INSERT` vào `gates` — một dòng
   cho mỗi cổng thật, `ShowId` bắt buộc khớp. Không bỏ trống `Code`/`Name`.
3. Chạy lại bước 2.

Nếu DB **chưa có** lịch sử nào trỏ tới cổng (môi trường mới), bỏ qua bước backfill: chạy cả
hai migration liền nhau, sau đó khai cổng qua API.

**Rollback.** Bước 2 hạ cấp được bất cứ lúc nào (chỉ gỡ FK, không đụng dữ liệu). Bước 1 **từ
chối** hạ cấp khi bảng `gates` còn dòng:

```
Refusing to drop the "gates" table: it still has rows. Re-applying the gate migrations would
recreate an EMPTY gates table while historical check-in and assignment rows keep pointing at
gates that no longer exist, so the roll-forward would fail on data this rollback just orphaned.
```

Đường lùi an toàn là **roll-forward**, hoặc rollback binary **giữ nguyên schema**.

---

## 4. Xoay vòng / thu hồi khóa ký QR (D5/D6)

Quy trình (chưa có tool tự động — làm tay theo cấu hình, mỗi lần đổi khóa cần rollout):

1. **Thêm** key mới với `Status = Active`, giữ **key cũ ở trạng thái `Retired`** — đây là bước
   quan trọng nhất: key cũ phải còn verify được trong suốt thời gian vé đã phát hành còn hiệu
   lực, nếu không thì vé đã bán sẽ không quét được.
2. **Bắt buộc khai `NotAfter` cho key `Retired`** (D5 chốt 2026-10-02). Token vé sinh theo yêu
   cầu (D7) nên **không có bản ghi** để suy ra "token cuối cùng của key này hết hạn lúc nào" —
   mốc đó phải khai tay. Thiếu `NotAfter` thì ring không dùng được và app không khởi động
   được; đó là chủ ý, vì cách duy nhất "cho chạy được" là xóa key cũ, tức làm hỏng mọi vé đã phát.
   Công thức: `NotAfter = hết hạn token cuối cùng của key cũ + clock skew`, tính từ suất diễn
   cuối cùng mà key đó ký: `giờ kết thúc suất diễn + ExpiryBuffer (mặc định 24h) + 60s`.
3. Rollout. Kiểm tra `ticketing:qr-signing` healthy và `ticketing:admission-qr` healthy.
4. Đợi tới mốc `NotAfter` đã khai, rồi chuyển key cũ sang `Status = Revoked`.
5. Thu hồi khẩn cấp (nghi ngờ lộ khóa): chuyển thẳng key sang `Revoked`. Hệ quả: **mọi vé đang
   dùng key đó sẽ không quét được** — phải phát hành lại vé hoặc bật tạm key thay thế. Ghi rõ
   điểm này vào kế hoạch ứng cứu trước khi cần đến.

Không có JWKS endpoint; public key đến Admission qua contract `ITicketQrKeyProvider` của
Ticketing. Admission không bao giờ có private key.

**Hỏng cấu hình khóa thì cổng đóng, không phải mở** (D6 chốt 2026-10-02). Provider không cấp được
key phải ném `TicketQrKeyUnavailableException` — **không** trả danh sách rỗng, vì "không có key"
và "mọi key sai" là hai chuyện khác nhau. Khi điều đó xảy ra:

| Mã trả về | HTTP | Nghĩa là gì | Phải làm |
|---|---|---|---|
| `QR_KEYS_UNAVAILABLE` | 503 | Chưa xác minh được chữ ký, **không** phải vé bị từ chối | Gọi quản trị viên cổng; không xử lý vé đó |

Bản ghi idempotency của lần quét đó được **rollback** (không ghi kết quả), nên nhân viên quét lại
sau khi cấu hình được sửa sẽ xử lý bình thường. Nếu thấy lỗi này lặp lại, kiểm tra ngay
`/health/ready` (`ticketing:qr-signing`, `ticketing:admission-qr`) — đây là lỗi deploy, không
phải lỗi máy quét.

---

## 5. Metric và cảnh báo đề xuất (Ops duyệt ngưỡng)

Meter: `Ticketing.Admission`.

| Metric | Nhãn | Ý nghĩa |
|---|---|---|
| `ticketing.admission.check_in.scans` | `result` | Số lần quét theo kết quả |
| `ticketing.admission.check_in.duration` | `result` | Độ trễ (ms) theo kết quả |

Không có nhãn id (ticket/show/gate/staff) — có id trong nhãn là chỉ số sẽ nổ và làm hỏng hệ
thống giám sát. Tra chi tiết từ `check_ins`, không từ metric.

Cảnh báo **đề xuất**, ngưỡng do Ops chốt:

| Tín hiệu | Gợi ý |
|---|---|
| `result=InvalidToken` hoặc `ExpiredToken` tăng đột ngột | Nghi token giả, key lộ, hoặc đồng hồ lệch |
| `result=Revoked` tăng đột ngột | Nghi quét vé đã hoàn, hoặc lỗi nghiệp vụ |
| `result=AlreadyUsed` tăng đột ngột | Nghi quét trùng, lỗi scanner, hoặc vé bị chép lại |
| `result=Forbidden` tăng | Nghi staff chưa được phân công hoặc bị thu hồi phân công |
| `result=IdempotencyInProgress` tăng | Client đang retry liên tục cùng một key |
| p95 `check_in.duration` vượt ngưỡng | Tranh chấp khoá vé, hoặc chờ connection |
| Health `ticketing:admission-qr` fail | Thiếu `Issuer`/`Audience` |
| Tần suất lỗi ghi `audit_logs` tăng | Audit đang hỏng (xem mục 6) |

---

## 6. Retention và bảo trì

- **Bản ghi idempotency**: giữ **7 ngày** (`Admission:IdempotencyRetention:RetentionDays`), job
  quét mỗi 60 phút, xoá theo lô 500. Chỉ xoá bản ghi **ĐÃ HOÀN TẤT**; bản ghi `InProgress` không
  bao giờ bị xoá. Đặt `RetentionDays = 0` để tắt hẳn (không phải "xoá tất cả").
- **Bảng `check_ins`**: **không tự động xoá**. Đây là dữ liệu đối soát cổng; thời hạn lưu giữ
  do chính sách dữ liệu của sản phẩm quyết định (chưa chốt — xem decision backlog).
- **Bảng `check_in_assignments`**: giữ nguyên lịch sử (cần cho audit và hỗ trợ).
- **Ghi audit hỏng**: lỗi ghi `audit_logs` **không** chặn thao tác provisioning (thiệt hại của việc
  mất lịch sử nhỏ hơn thiệt hại của việc không cấp được quyền), nhưng **phải có cảnh báo** — nếu
  im lặng, sẽ có ngày cần điều tra mà không có dữ liệu.
- **Migrations Admission**: `Down` có chốt chặn xoá khi bảng còn dữ liệu nghiệp vụ (xem report
  Phase 9). Rollback trên môi trường thật phải đi theo roll-forward, không xoá dữ liệu.

---

## 7. Vé đã vào cổng rồi khách được hoàn tiền (D15)

Khi Payment ghi event `payment.refunded` và Ticketing thu hồi vé, có một trường hợp cần con người
xử lý: **vé đã có dòng `check_ins` (Accepted) nhưng vẫn bị thu hồi**.

Chính sách đã chốt (2026-10-02): vé vẫn bị thu hồi — token chết cho mọi lần dùng sau — nhưng
**dòng `check_ins` được giữ nguyên** và mỗi vé như vậy ghi một dòng audit
`ticket.revoked_after_checkin` (metadata: `orderId`, `showId`, `reason`, `tokenVersion`,
`needsManualReview: "true"`) cùng một log cảnh báo.

Cần làm:

1. Lấy danh sách vé cần rà:

   ```sql
   SELECT id, created_at, target_id AS ticket_id, metadata_json
   FROM audit_logs WHERE action = 'ticket.revoked_after_checkin'
   ORDER BY created_at DESC;
   ```

2. Với từng vé, đối soát cổng với đơn:

   ```sql
   SELECT c.ticket_id, c.show_id, c.gate_id, c.checked_in_at, t.status, t.revoke_reason
   FROM check_ins c JOIN tickets t ON t.id = c.ticket_id
   WHERE c.ticket_id = '<ticketId>';
   ```

3. Quyết định nghiệp vụ vẫn là của con người: hoàn tiền có thể do giao dịch sai, vé bị chép lại,
   hoặc chính sách hoàn tiền áp dụng cả vé đã dùng. **Không** tự ý sửa `check_ins` để "hợp thức
   hoá" — nếu cần xử lý vé, đi theo quy trình hỗ trợ/đổi vé (mục 1).

> Hai câu hỏi con của D15 **chưa** chốt và code KHÔNG tự quyết: (1) hoàn **một phần** — hiện tại
> consumer thu hồi **toàn bộ** vé của order khi có `payment.refunded`; (2) hoàn tiền **sau khi**
> đã check-in. Cần Product + Finance chốt trước khi bật consumer ở quy mô thật.

---

## 8. Khi không biết bắt đầu từ đâu

1. Health check nào đang đỏ? → `/health/ready`, xem `ticketing:admission-qr`.
2. Một staff hay tất cả staff? → một staff: phân công; tất cả: cấu hình QR/clock.
3. Vé đó đã quét chưa? → `SELECT ... FROM check_ins WHERE ticket_id = ...`.
4. Cần correlation id để nối log với request? → scanner hiển thị mã lỗi; tra log theo mã đó
   (`CorrelationIdMiddleware` ghi vào mọi dòng log).
5. Cần biết request đó bị chặn vì lý do gì → metric `result` cho biết mã kết quả; log audit
   (`AUDIT check-in denied`) có đầy đủ id mà **không** có token.