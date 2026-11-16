# Vận hành đơn hàng, thanh toán và phát hành vé

## Màn hình được bổ sung

| Khu vực | Đường dẫn | Chức năng |
| --- | --- | --- |
| Ban tổ chức | `/org/:orgId/events/:eventId/orders` | Danh sách toàn bộ trạng thái đơn, lọc/tìm kiếm, xác nhận tiền mặt/chuyển khoản, đối soát PayPal và phát hành vé còn thiếu |
| Ban tổ chức | `/org/:orgId/events/:eventId/finance` | Doanh thu, hoàn tiền, phí nền tảng/cổng, khoản phải trả và trạng thái chi trả theo đơn |
| Ban tổ chức | `/org/:orgId/events/:eventId/team` | Thành viên tổ chức, thêm thành viên, đổi trạng thái và gán/gỡ vai trò bằng API hiện có |
| Admin | `/admin/orders` | Tra cứu đơn hàng và cùng các thao tác thanh toán/phát hành vé |
| Admin | `/admin/payment-review` | Màn hình đã có: đối soát ngoại lệ, tiếp nhận và yêu cầu hoàn tiền |
| Admin | `/admin/payouts` | Chi trả theo sự kiện (mặc định) hoặc theo đơn: đối soát → lên lịch → xác nhận, mã giao dịch; báo cáo hoàn tiền theo ngày UTC |
| Admin | `/admin/outbox` | Backlog, sự kiện cách ly, xử lý lại/bỏ qua có lý do và lịch sử thao tác |
| Admin | `/admin/media-assets` | Danh sách metadata media theo tổ chức, lọc module/trạng thái và phân trang |
| Khách mua | `/checkout/:holdId` | Hiển thị mã đơn và hướng dẫn khi BTC thu tiền trực tiếp, theo dõi xác nhận và mở ví vé sau khi Paid |

Quản lý thành viên áp dụng toàn tổ chức, không phải assignment nhân sự riêng của sự kiện. Assignment quét vé theo suất/cổng tiếp tục nằm ở Check-in. Khuyến mãi chưa có domain/API trong repo, nên vẫn giữ thông báo chưa hỗ trợ.

## Xác nhận tiền mặt / chuyển khoản

1. Khách đăng nhập, chọn vé/giữ chỗ, điền thông tin người mua và đồng ý điều khoản để tạo đơn trên checkout. Chưa mở PayPal/VNPay khi sẽ trả trực tiếp theo hướng dẫn của BTC.
2. BTC/admin mở **Đơn hàng & phát hành vé**, tìm đúng mã đơn. Chỉ đơn còn `PendingPayment`, chưa hết hạn và chưa từng có payment attempt mới hiện **Xác nhận tiền đã nhận**.
3. Kiểm tra tiền thực nhận ở ngân hàng/quỹ tiền mặt. Nhập hình thức, mã giao dịch/phiếu thu, số tiền đúng loại tiền của đơn và căn cứ xác nhận. Đánh dấu xác nhận rồi gửi.
4. Server kiểm tra quyền, tổ chức/sự kiện, số tiền/loại tiền, trạng thái đơn/suất diễn và quyền sở hữu tồn kho của hold. Payment attempt, chuyển đơn sang Paid, bán tồn kho, sự kiện `payment.confirmed` và audit biên nhận commit trong cùng transaction.
5. Consumer hiện có phát hành vé tự động. Nếu đơn Paid vẫn thiếu vé, dùng **Phát hành vé còn thiếu** cùng lý do. Issuer hiện có khóa đơn, kiểm tra Paid và dùng ID/ràng buộc duy nhất chống phát vé trùng. Gửi lại không tạo thêm bản sao hoặc khôi phục vé đã bị thu hồi.

Mã biên nhận được chuẩn hóa trim/uppercase và duy nhất trong từng tổ chức + hình thức thu. Gửi lại cùng mã cho cùng đơn/số tiền/loại tiền đã xác nhận trả `already_confirmed`. Mã đã dùng cho đơn khác bị từ chối. Không nhập lại cùng giao dịch ngân hàng bằng một mã biên nhận mới.

Không xác nhận thủ công đè lên phiên PayPal/VNPay đang treo hoặc đã hết hạn: callback có thể tới muộn. Trường hợp đã có phiên online phải đối soát phiên đó. Đơn hết hạn không được tự gia hạn/chiếm lại ghế; phải giải quyết khoản tiền đã nhận với khách và tạo giữ chỗ mới theo quy trình vận hành.

Cash ghi nhận phí thu tiền bằng 0; phí BankTransfer giữ `Unknown`, không giả định ngân hàng thu phí bằng 0. Biên nhận thủ công không được gửi sang PayPal để hoàn tiền; luồng hoàn tiền qua cổng hiện có chỉ dùng cho provider tương ứng. Chưa bổ sung thao tác hoàn tiền mặt/chuyển khoản ngoài hệ thống.

## Đối soát cổng thanh toán

Nút **Đối soát cổng thanh toán** trên đơn có PayPal hỏi provider từ server, kiểm tra reference và chuyển qua `IPaymentSettlementService` hiện có. Chỉ kết quả đã xác minh tiền/reference mới có thể Paid; tiền đến muộn chuyển sang hàng chờ hoàn tiền. Pending/Failed/Unknown không được operator tự đặt thành Paid từ giao diện.

Hàng chờ ngoại lệ/hoàn tiền hiện có vẫn nằm ở `/admin/payment-review`. VNPay hiện đi qua IPN đã xác minh; adapter trong repo chưa cung cấp truy vấn đối soát VNPay thủ công và màn hình không tạo thao tác giả cho nó.

Sau khi insert payment attempt, đường tạo checkout online kiểm tra lại khả năng thanh toán trước khi liên hệ provider. Receipt thủ công giữ unique slot của attempt Pending trong transaction trước khi đổi sang Paid, để checkout online chạy đồng thời phải chờ rồi đọc lại đơn. Không đổi attempt thành Expired chỉ vì đơn đã đổi trạng thái: điều đó không chứng minh provider chưa thu tiền.

## Quyền và phạm vi

### Chi trả theo sự kiện

Tại **Admin → Chi trả ban tổ chức → Theo sự kiện**, tìm/chọn sự kiện theo tên. Trang tổng hợp đơn của mọi suất diễn thuộc sự kiện, tách nhóm `Calculated`, `Reconciled`, `PayoutScheduled`, `PayoutConfirmed`; hiển thị khoản phải trả còn lại, đã xác nhận chi trả và chi tiết đơn phân trang. Đơn chưa thanh toán không được đưa vào khoản chi trả, kể cả khi đã có snapshot phí.

Chọn lần lượt **Đối soát sự kiện → Lên lịch chi trả → Xác nhận đã chi trả**. Mỗi bước áp dụng cho toàn bộ nhóm nguồn đang hiển thị, có preview số đơn và tổng tiền để người vận hành xác nhận. Bước cuối yêu cầu mã giao dịch; cùng mã, thời điểm và actor được ghi trên từng đơn trong nhóm. Đây là ghi nhận khoản tiền đã chuyển bên ngoài, không tự gọi ngân hàng chuyển tiền.

Backend khóa các đơn tài chính theo thứ tự ID, kiểm tra fingerprint của snapshot cùng số đơn/tổng tiền mà FE đã hiển thị, rồi ghi thay đổi và audit trong cùng transaction. Đơn đã `PayoutConfirmed` được giữ nguyên. Request dùng snapshot cũ (ví dụ có hoàn tiền, đơn mới hoặc một admin khác đã thao tác) nhận 409 và yêu cầu tải lại; không cập nhật một phần hoặc chi trả trùng. Khoản thu phát sinh sau snapshot sẽ xuất hiện ở lần tải tiếp theo và được xử lý trong đợt sau.

Sự kiện còn đơn đang hoàn tiền/chưa quyết toán, thiếu số tiền/trạng thái, sai tiền tệ hoặc khoản phải trả âm sẽ bị chặn với lý do rõ ràng. Tổng nhóm phải dương khi lên lịch/xác nhận. Không tự coi số tiền chưa biết là 0, cộng các loại tiền khác nhau hoặc tự bù trừ khoản âm. Danh sách sự kiện chỉ cần quyền `financial.payouts.manage.global`; mutation thêm `PrivilegedMfa` và CSRF như các thao tác tài chính mới.

API mới: `GET /api/admin/financial/events` (tìm kiếm/phân trang), `GET /api/admin/financial/events/{eventId}/payout` và POST cùng prefix thêm `/reconcile`, `/schedule`, `/confirm`. Body mutation gồm `expectedVersion`, `expectedOrderCount`, `expectedAmountMinor` và `referenceId` ở bước xác nhận. Contract và types FE đã cập nhật. Không cần schema migration hay trạng thái chi trả sự kiện độc lập; báo cáo BTC tiếp tục đọc trạng thái chi trả trên từng đơn. Tab **Theo đơn hàng** và deep link `?scope=order&orderId=...` vẫn hoạt động.

### Phân quyền

| Thao tác | Admin (global) | BTC (organization) |
| --- | --- | --- |
| Đọc đơn | `financial.payments.review.global` | `catalog.events.reports.read` |
| Xác nhận biên nhận | `financial.payments.confirm.manual.global` | `financial.payments.confirm.manual.org` |
| Đối soát provider | `financial.payments.review.global` | `financial.payments.review.org` |
| Phát hành vé | `ticketing.tickets.issue.global` | `ticketing.tickets.issue.org` |
| Tài chính | Quyền payout/report tương ứng | `catalog.events.reports.read` |
| Thành viên | Quyền theo tổ chức của API Identity | `identity.roles.manage.org` |

SeedCatalog thêm quyền manual/issue cho admin và organizer, thêm quyền đối soát org cho organizer. Seeder hiện có cập nhật role permissions và version; cần chạy startup seed bình thường, sau đó tải lại phiên/đăng nhập lại để FE nhận quyền mới. Không có schema migration mới.

Các mutation tài chính/phát hành mới dùng `PrivilegedMfa` theo chính sách hiện có. Thiếu quyền hoặc MFA trả 403, giao diện hướng dẫn vào Tài khoản → Bảo mật. Không có bypass phân quyền từ FE.

API BTC kiểm tra active membership, organization từ header và event thuộc đúng organizer. Admin dùng quyền global được kiểm tra ở scope global; API không tin amount/actor/show từ client để phát hành vé. Mã tiền tệ và tiền minor unit lấy từ order, giá trị biên nhận chỉ dùng để đối chiếu.

Media metadata thêm `media.assets.read.org` cho org_owner/org_admin và tiếp tục giới hạn theo tổ chức. Quyền đọc global không tự bypass membership/scope khi gọi API media có organization header. Danh sách không trả đường dẫn storage hoặc URL download riêng tư.

## API và xác minh

Các API mới dùng hai prefix:

- `/api/admin/orders`
- `/api/catalog/events/mine/{eventId}/orders`

Mỗi prefix có GET danh sách và POST `/{orderId}/manual-payment`, `/{orderId}/reconcile-payment`, `/{orderId}/issue-tickets`. Browser mutation dùng CSRF cookie/header theo apiFetch hiện có. Contract nằm trong `docs/api/openapi.yaml`; types FE được sinh lại bằng `npm run generate:api`.

Build backend và frontend đã chạy thành công; lint các file UI mới đạt. Không thêm/chạy test trong đợt này. Chưa mở live preview, chưa chạy browser flow hoặc giao dịch provider thật; cần xác minh tích hợp PostgreSQL, cạnh tranh online/manual, rollback khi audit/tồn kho lỗi, MFA/scope và thao tác redelivery trước khi rollout.
