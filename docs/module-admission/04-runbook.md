# Admission — Runbook vận hành soát vé (Phase 9)

> Phạm vi: luồng check-in online/offline và cấp/thu hồi phân công cổng.
> Các ngưỡng cấu hình bên dưới là giá trị mặc định; event lead phải điền đầu mối trực thật trước
> khi mở cổng.

## Trước giờ mở cổng

Điền người thật và số điện thoại cho từng show; không mở cổng khi còn dòng `[điền trước sự kiện]`.

| Vai trò | Người trực | Điện thoại | Dự phòng |
|---|---|---|---|
| Trưởng cổng | [điền trước sự kiện] | [điền trước sự kiện] | [điền trước sự kiện] |
| On-call API/Operations | [điền trước sự kiện] | [điền trước sự kiện] | [điền trước sự kiện] |
| Điều phối sự kiện | [điền trước sự kiện] | [điền trước sự kiện] | [điền trước sự kiện] |

### Đơn Paid chưa phát hành đủ vé

Worker tự thử lại tối đa 10 lần (`Ticketing:PaidTicketReconciliation:MaxAttempts`). Sau lần thứ
10, order bị dừng tự động, metric `ticketing_ticket_issuance_failed_orders` bật alert
`PaidOrderTicketIssuanceParked`, còn ví khách chuyển sang hướng dẫn liên hệ hỗ trợ sau 10 phút
kèm mã order. Admin/on-call lấy danh sách xử lý từ database Ticketing:

```sql
SELECT "OrderId", "AttemptCount", "LastErrorCode", "LastFailedAt"
FROM ticket_issuance_failures
WHERE "AttemptCount" >= 10
ORDER BY "LastFailedAt" DESC;
```

Điều tra lỗi theo mã order và `LastErrorCode`, sửa nguyên nhân trước khi mở lại retry. Nếu cấu hình
`MaxAttempts` thấp hơn 10, dùng chính ngưỡng cấu hình đó trong truy vấn. Không xóa bản ghi thất bại
khi chưa xác nhận order đang `Paid` và số vé hiện có so với `order_items.Quantity`;
đối soát lại bằng các alert `IssuedTicketForNonPaidOrder` và `PaidOrderTicketQuantityMismatch`.

### Mạng/API mất kết nối

Trước giờ mở cổng, mỗi staff mở `/scanner` khi còn mạng và chọn **Tải gói offline** cho đúng
show/cổng. Gói chỉ được cấp khi staff đang có assignment; mỗi bundle có một audit row trong
`offline_check_in_bundles`. Tải lại trong khi bundle còn hiệu lực cho cùng assignment sẽ dùng lại bundle đó.
Gói chỉ chứa ticket ID, token version, ghế/section và public keys;
không chứa tên, email, điện thoại, QR hay private key. Gói dùng tối đa 12 giờ và đồng bộ tối đa
7 ngày sau hết hạn. Mở scanner online trước sự kiện ít nhất một lần để cache ứng dụng.

Khi mất mạng, scanner xác minh chữ ký QR bằng public key đã tải, đối chiếu snapshot vé và lưu
event ID + QR token trong IndexedDB. AES-GCM ở đây chỉ là bảo vệ sơ bộ: khóa nằm cùng origin trong
IndexedDB nên không chống được mã độc/XSS hoặc người có quyền chạy code cùng origin. Màn hình ghi
rõ **chờ đồng bộ**, chưa phải kết quả cuối của server. Khi có mạng, scanner tải delta ticket
version/trạng thái mỗi phút và staff có thể bấm **Đồng bộ**. Server xác minh lại chữ ký bằng key
ring gồm cả key `Retired`, ID vé, show và trạng thái hiện tại; claim thời gian được kiểm theo giờ
server lúc phát bundle. Nếu hai thiết bị cùng nhận một vé, `ScannedAt` sớm nhất trong cửa sổ hợp lệ
thắng kể cả khi đồng bộ sau. Đây là thời điểm do client báo cáo, không thể xác minh khi offline;
quy tắc winner chỉ best-effort. Clock rollback trong cửa sổ hợp lệ vẫn có thể đổi winner và attribution
cổng/staff, nên cần đối chiếu audit khi có dấu hiệu chỉnh giờ. Giờ thiết bị và giờ server nhận đều
được lưu; lệch trên 5 phút phát cảnh báo. Device ID chỉ là gợi ý điều tra.

QR của vé đã bị thu hồi sau lúc tải gói vẫn có thể được nhận offline theo chính sách đã chấp nhận.
Server ghi thêm `offline_revoked_admissions` và cảnh báo `AdmissionRevokedTicketAdmittedOffline`
để Operations kiểm tra khoản hoàn tiền. Vé đã thu hồi trước khi tải gói không nằm trong snapshot.
Người cầm QR được phép
sử dụng vé; chuyển tiếp email hoặc ảnh QR được xem là chuyển giao quyền vào cổng. Cổng không
đối chiếu tên/email với giấy tờ. Các event offline được lưu riêng để đối soát; QR không được lưu
trong database. Đăng xuất sẽ xóa bundle, queue và khóa IndexedDB; nếu còn lượt chưa đồng bộ,
scanner yêu cầu xác nhận vì hàng đợi trên thiết bị sẽ bị xóa.

Nếu scanner/device không dùng được, Operations xuất danh sách đối chiếu từ PostgreSQL cho từng
show, mã hóa file, giới hạn quyền đọc cho trưởng cổng và xóa file sau sự kiện. **Không xuất QR
đã ký, private key hoặc token.** Nếu list bị lộ, thu hồi file và tạo lại trước khi mở cổng.

```sql
SELECT left(replace(t."Id"::text, '-', ''), 12) AS ticket_code,
       t."Id" AS ticket_id,
       t."ShowId" AS show_id,
       t."SectionId" AS section_id,
       t."SeatLabel" AS seat,
       t."Status" AS status,
       (ci."TicketId" IS NOT NULL) AS checked_in,
       ci."CheckedInAt" AS checked_in_at
FROM tickets t
LEFT JOIN check_ins ci ON ci."TicketId" = t."Id"
WHERE t."ShowId" = :'show_id'::uuid
  AND t."Status" = 'Issued'
ORDER BY t."Id";
```

`ticket_code` là 12 ký tự đầu của UUID bỏ dấu gạch ngang. Trước khi dùng, kiểm tra mã trùng
trong file xuất; nếu có, đối chiếu bằng `ticket_id` đầy đủ. File giữ cả trạng thái check-in để
nhân viên không nhận vé đã dùng. Đây là snapshot: nếu có refund/thu hồi vé sau giờ xuất, xuất lại
file trước khi mở cổng; khi không thể truy vấn trạng thái hiện tại, báo trưởng cổng để đối soát
với Operations. Khi API/mạng gián đoạn, trưởng cổng ghi vé đã cho vào sổ giấy
theo mã vé, cổng, giờ và staff; gọi on-call để báo tình hình. Khi kết nối lại, quét lại qua API
theo thứ tự ghi nhận và đối chiếu các vé trùng trước khi kết thúc ca. Không tự sửa DB để nhập
lịch sử thủ công.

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
| Scanner đã đăng nhập trả 429 | Staff đó đã vượt 30 lần quét/phút? | Kiểm tra retry loop; nếu tải thật cao, tăng `Admission:RateLimit:CheckInPerStaff` |
| Đồng bộ offline trả 429 | Staff đó đã vượt 30 request đồng bộ/phút? | Mỗi request nhận tối đa 100 sự kiện; kiểm tra retry loop rồi tăng `Admission:RateLimit:OfflineSyncPerStaff` nếu cần |
| Request ẩn danh trả 429 | IP đã vượt 600/phút? | Kiểm tra IP/proxy và traffic; ngưỡng là `Admission:RateLimit:CheckInPerIp` |
| Scanner không gửi `X-XSRF-TOKEN` | Cookie `XSRF-TOKEN` còn không? | Đăng nhập lại; nếu SPA dùng domain khác thì phải sửa CORS/CSRF, không tắt CSRF |
| Một vé quét lúc nào cũng `ALREADY_USED` | Đúng một dòng `check_ins` cho vé đó | Xem `first_checked_in_at`; nếu là quét nhầm đi mục 1 |
| Scanner offline | Gói offline còn hạn? | Dùng gói đã tải; ghi cục bộ là **chờ đồng bộ**, đối soát sau khi có mạng |
| Mọi vé trả `QR_KEYS_UNAVAILABLE` (503) | Health `ticketing:qr-signing` / `ticketing:admission-qr` | Lỗi cấu hình khóa, KHÔNG phải lỗi vé — xem mục 4 |

> Check-in offline chỉ dùng được với gói vé đã tải trước; không có gói hợp lệ thì dừng nhận vé
> và chuyển sang danh sách/sổ giấy ở phần trên. Kết quả nghiệp vụ scan online được ghi vào
> `scan_attempts` (fingerprint SHA-256, không lưu QR thô), cùng gate/staff/device/IP/correlation.
> Alert `AdmissionTicketSeenAtMultipleGates` báo vé hợp lệ đã được chấp nhận ở cổng khác trong
> 5 phút; tra chi tiết:

```sql
SELECT "AttemptedAt", "TicketId", "Outcome", "GateId", "StaffUserId", "DeviceId", "ClientIp", "CorrelationId"
FROM scan_attempts
WHERE "TicketId" = :'ticket_id'::uuid
ORDER BY "AttemptedAt" DESC;
```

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

## 5c. Preflight migration trên bản sao dữ liệu production

Restore bản sao gần nhất của production vào môi trường scratch và chạy các truy vấn dưới đây
trước khi áp migration Admission/Ticketing. Không chạy migration lần đầu trên DB đang phục vụ.

```sql
-- Unique index chỉ cho một assignment chưa thu hồi trên mỗi staff/show/gate.
SELECT "StaffUserId", "ShowId", "GateId", COUNT(*) AS duplicates
FROM check_in_assignments
WHERE "RevokedAt" IS NULL
GROUP BY "StaffUserId", "ShowId", "GateId"
HAVING COUNT(*) > 1;

-- Các dòng trả về phải được xử lý trước khi VALIDATE constraint.
SELECT "Id", "Status" FROM tickets WHERE "Status" NOT IN ('Issued', 'Revoked');
SELECT "Id", "TokenVersion" FROM tickets WHERE "TokenVersion" < 1;

-- Kiểm tra dữ liệu assignment/check-in có trỏ tới đúng show của gate.
SELECT ci."Id", ci."GateId", ci."ShowId"
FROM check_ins ci JOIN gates g ON g."Id" = ci."GateId"
WHERE g."ShowId" <> ci."ShowId";
SELECT a."Id", a."GateId", a."ShowId"
FROM check_in_assignments a JOIN gates g ON g."Id" = a."GateId"
WHERE g."ShowId" <> a."ShowId";
```

Sau khi xử lý mọi dòng trả về, chạy `has-pending-model-changes` cho cả hai context từ đúng
checkout sẽ deploy. Đặt connection string trỏ vào bản sao/scratch database:

```powershell
$env:ADMISSION_DB = '<scratch Admission connection string>'
dotnet ef migrations has-pending-model-changes --project production/backend/src/Modules/Ticketing.Admission/Ticketing.Admission.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context AdmissionDbContext

$env:TICKETING_DB = '<scratch Ticketing connection string>'
dotnet ef migrations has-pending-model-changes --project production/backend/src/Modules/Ticketing.Ticketing/Ticketing.Ticketing.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context TicketingDbContext
```

`tickets` check constraints được tạo `NOT VALID` rồi `VALIDATE`; unique assignment không hỗ trợ
`NOT VALID` nên migration chủ động dừng nếu truy vấn duplicate phía trên còn dòng. Chưa có bản
sao dữ liệu production được cung cấp trong workspace, vì vậy preflight trên dữ liệu thật vẫn là
bước chưa kiểm chứng.

---

## 4. Xoay vòng / thu hồi khóa ký QR (D5/D6)

Quy trình (chưa có tool tự động — làm tay theo cấu hình, mỗi lần đổi khóa cần rollout):

Private key production phải được inject từ secret manager hoặc file secret của môi trường triển khai;
không đặt nội dung PEM trong biến môi trường. `production/docker-compose.yml` chỉ dùng local và tự tạo
khóa development trong Docker volume `qr-signing-key`; nó không dùng `TICKETING_QR_PRIVATE_KEY_FILE`.
Nếu một deployment dùng bind mount file secret vào container, API chạy bằng UID 1654 (`app`). Trên Linux
host, tạo file ngoài Git rồi giới hạn quyền cho đúng tiến trình API:

```bash
sudo chown 1654:1654 "$TICKETING_QR_PRIVATE_KEY_FILE"
sudo chmod 0400 "$TICKETING_QR_PRIVATE_KEY_FILE"
```

Bind mount với nguồn file giữ quyền của file host; `uid/gid/mode` trong Compose bị bỏ qua, nên cần
xác minh quyền đọc trong container trước khi rollout. File secret manager ngoài Compose chưa được
tích hợp hay kiểm chứng.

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
| `ticketing.admission.check_in.scans_by_gate` | `gate_id`, `result` | Số lần quét theo cổng và kết quả sau khi assignment đã được xác nhận |
| `ticketing.admission.check_in.duration` | `result` | Độ trễ (ms) theo kết quả |
| `ticketing.admission.check_in.http.responses` | `status_code` | HTTP response của toàn endpoint, gồm 429 |
| `ticketing.admission.check_in.http.duration` | `status_code` | Độ trễ HTTP toàn request (ms), gồm thời gian trong limiter |
| `ticketing.admission.offline.anomalies` | `type` | Đồng hồ lệch, cửa sổ assignment/bundle sai, vé thu hồi sau khi tải bundle |

Không có nhãn ticket/show/staff/token. `gate_id` chỉ được gắn sau khi xác thực assignment và
được dùng cho dashboard ngày diễn; số cổng là tập nhỏ, hữu hạn theo show. Tra chi tiết từ
`check_ins` và `offline_check_in_events`, không từ metric.

Cảnh báo mặc định được cấu hình trong `production/observability/alerts.yml`; Operations điều chỉnh
ngưỡng sau khi có baseline tải thật:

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

Trong giờ diễn, import `production/observability/dashboards/admission-day-of.json` vào Grafana và
chọn data source Prometheus đang scrape OTel Collector.
Nó hiển thị kết quả scan, tỉ lệ HTTP 429/5xx và p95 toàn request. Chi tiết theo cổng tra bằng
`check_ins` (chỉ các lần được nhận); các lượt thất bại sẽ có theo dõi riêng khi `scan_attempts`
được triển khai.

Import JSON vào Grafana và chọn data source Prometheus đang scrape OTel Collector. Với bài tải,
dùng staging đã seed một vé hợp lệ và một cổng, cùng 25 bearer token của 25 staff được phân công
đúng show/cổng. Lưu token dưới dạng JSON array trong file chỉ người chạy đọc được, rồi chạy từ
thư mục repo:

```powershell
$env:BASE_URL = 'https://staging.example.com'
$env:SHOW_ID = '<show-guid>'
$env:GATE_ID = '<gate-guid>'
$env:QR_TOKEN = '<valid-signed-qr-token>'
$env:TOKEN_FILE = 'C:\secure\admission-staff-tokens.json'
k6 run --summary-export admission-k6-summary.json production/load-tests/admission-check-in.k6.js
```

Mặc định bài tải chạy 50 request/giây trong 30 giây, chia vòng qua 25 staff. Kết quả đạt khi
p95 dưới 200 ms, không có 429, response ngoài `200`/`TICKET_ALREADY_USED` và iteration bị rơi.
Không commit token hoặc summary có dữ liệu staging. Local Compose lấy proxy CIDR từ
`REVERSE_PROXY_KNOWN_PROXY_0` mặc định là `172.31.254.2`, địa chỉ tĩnh của Nginx trên network
`ticketing-platform_admission-proxy`. Nếu cần khai báo CIDR thay thế, lấy subnet bằng
`docker network inspect ticketing-platform_admission-proxy` và không dùng CIDR rộng hơn cần thiết.
Với Production, cấu hình `ReverseProxy:KnownProxies` hoặc `ReverseProxy:KnownNetworks` theo địa
chỉ thực của ingress; startup đã fail nếu không có mục hợp lệ.

---

## 6. Retention và bảo trì

- **Bản ghi idempotency**: giữ **7 ngày** (`Admission:IdempotencyRetention:RetentionDays`), job
  quét mỗi 60 phút, xoá theo lô 500. Chỉ xoá bản ghi **ĐÃ HOÀN TẤT**; bản ghi `InProgress` không
  bao giờ bị xoá. Đặt `RetentionDays = 0` để tắt hẳn (không phải "xoá tất cả").
- **Snapshot gói offline**: giữ danh sách vé tới 7 ngày sau khi gói hết hạn
  (`Admission:IdempotencyRetention:OfflineBundleRetentionDays`), đúng cửa sổ đồng bộ. Bundle
  metadata có event được giữ để FK lịch sử không đứt; event offline được giữ cùng thời hạn đối
  soát với `check_ins`, không chứa QR.
- **Bảng `scan_attempts`**: giữ 30 ngày (`Admission:IdempotencyRetention:ScanAttemptRetentionDays`),
  job dọn theo lô. Mã thiết bị là ID ngẫu nhiên của scanner; token gốc không được lưu.
- **Bảng `check_ins`**: **không tự động xoá**. Đây là dữ liệu đối soát cổng; thời hạn lưu giữ
  không có chu kỳ xóa tự động vì bản ghi cũng là chốt chống check-in lần hai. Chỉ archive theo
  quy trình có giữ lại consumed marker duy nhất cho mỗi ticket.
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
