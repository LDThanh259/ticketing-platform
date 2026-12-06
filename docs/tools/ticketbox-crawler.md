# Crawl dữ liệu sự kiện Ticketbox

`scripts/crawl_ticketbox.py` lấy dữ liệu sự kiện công khai từ Ticketbox và ghi vào một file JSON UTF-8 để khảo sát, chuẩn bị dữ liệu hoặc làm đầu vào cho quy trình import của Ticketing Platform. Tool sử dụng **Python 3.10 trở lên và thư viện chuẩn**, không cần cài thêm package.

Tool chỉ đọc dữ liệu công khai, không đăng nhập, không tải file ảnh, không gọi API ghi của project và không thay đổi database. File xuất là dữ liệu trung gian; nó không phải tập request có thể gửi trực tiếp để tạo sự kiện.

## Chạy nhanh

Chạy tại thư mục gốc của repository:

```powershell
python scripts/crawl_ticketbox.py
```

Mặc định mỗi lượt tải tối đa 50 sự kiện mới hoặc bản ghi còn thiếu chi tiết rồi bổ sung vào file tích lũy. Sự kiện đã crawl đầy đủ được bỏ qua trước khi gửi request chi tiết:

```text
data/ticketbox/events.json
```

Thông tin suất diễn nằm ở `events[].shows[]`; loại vé thực tế thuộc từng suất ở `shows[].ticketTypes[]`, gồm ID, giá, mô tả, trạng thái, lịch bán và giới hạn mỗi đơn nếu nguồn công khai cung cấp. Nhóm vé được giữ riêng ở `shows[].ticketGroups[]`. Không gộp loại vé của các suất hoặc các ngày khác nhau.

## Chạy nhiều lần, lịch chạy và khoảng nghỉ

Tool lưu trạng thái bền vững và chỉ mục chống trùng ở `data/ticketbox/events.sqlite3`. File `events.json` là toàn bộ dữ liệu đã biết, không chỉ là 50 sự kiện của lượt mới. SQLite là trạng thái crawler cục bộ, không phải database của ứng dụng. File `events.changes.json` được giữ để tương thích với cơ chế lưu trữ; quy trình sử dụng thông thường chỉ cần file dữ liệu tích lũy và checkpoint.

Chạy một lượt với khoảng nghỉ ngẫu nhiên 2–5 giây giữa các request:

```powershell
python scripts/crawl_ticketbox.py --limit 100 --delay-min 2 --delay-max 5
```

Tiếp tục từ checkpoint của lần trước, tải thêm tối đa 100 sự kiện mới hoặc bản ghi cần hoàn thiện:

```powershell
python scripts/crawl_ticketbox.py --resume --limit 100
```

Chạy liên tục trong 24 giờ; sau mỗi lượt nghỉ ngẫu nhiên 15–40 phút:

```powershell
python scripts/crawl_ticketbox.py --watch --hours 24 --limit 100 --interval-min 900 --interval-max 2400 --delay-min 2 --delay-max 5
```

Chạy hằng ngày tại nhiều thời điểm theo giờ Việt Nam UTC+7:

```powershell
python scripts/crawl_ticketbox.py --at 08:00 --at 12:30 --at 20:00 --limit 100 --delay-min 2 --delay-max 5
```

Chế độ `--at` chờ đến mốc giờ tiếp theo. Thêm `--run-immediately` nếu muốn chạy ngay trước khi theo lịch. `--max-runs 3` giới hạn ba lượt; Ctrl+C lưu tiến độ và dừng. Scheduler chạy trong tiến trình Python: cần giữ tiến trình hoạt động và máy không ngủ. Lệnh trên không tự cài Windows Task Scheduler, service hoặc automation của Codex.

Trong chế độ lặp/lịch, tool tự tiếp tục scan chưa xong; khi đã duyệt hết danh sách sẽ bắt đầu scan mới ở lượt sau để phát hiện sự kiện mới. Sự kiện đã có đủ chi tiết vẫn được bỏ qua. Dùng `--restart-scan` nếu muốn luôn bắt đầu lại trang 1; tùy chọn này không yêu cầu tải lại sự kiện đã có. Khi chạy một lượt thông thường, scan bắt đầu từ trang 1 trừ khi có `--resume`.

Các lượt chạy luôn tuần tự. Khóa hệ điều hành ngăn hai tiến trình cùng sửa kho trạng thái hoặc cùng file output. Khoảng nghỉ giữa lượt được tính sau khi lượt trước kết thúc; không tạo chuỗi chạy bù cho những mốc giờ đã lỡ.

## Chống trùng và chỉ bổ sung sự kiện mới

- Tool kiểm tra sự kiện đã có bằng ID công khai `sourceId` hoặc URL chi tiết đã chuẩn hóa, bỏ tham số theo dõi. Nếu có đủ trường để đối chiếu thông tin cơ bản, tên chuẩn hóa cùng thời gian bắt đầu chính xác cũng có thể nhận diện bản trùng; không chỉ dựa vào tên hoặc ngày chung chung.
- Sự kiện đã crawl đầy đủ được bỏ qua trước khi gọi API chi tiết và API vé. Nội dung đã lưu giữ nguyên; tool không theo dõi biến động giá, lịch diễn, số lượng hay trạng thái của các bản ghi đó qua các lượt chạy.
- Bản ghi mới từng tải thất bại hoặc chỉ hoàn thành một phần vẫn được retry để hoàn thiện. Bản ghi tạo bằng `--summary-only` có thể được bổ sung chi tiết trong lần crawl đầy đủ đầu tiên; nó chưa được xem là sự kiện đã crawl đầy đủ.
- Suất diễn có `sourceKey` chứa ID sự kiện, ID suất và thời gian bắt đầu. Một số sự kiện trải nghiệm tái sử dụng cùng ID suất cho nhiều ngày, vì vậy ID suất đơn lẻ không đủ.
- Loại vé có `sourceKey` nằm trong ngữ cảnh suất diễn, tránh trộn vé giữa các ngày.
- `crawlMetadata` ghi nhận thông tin xử lý bản ghi, gồm trạng thái lần thử tải. Đây là metadata hỗ trợ phục hồi, không cần dùng để theo dõi biến động sự kiện trong quy trình thông thường.
- Sự kiện vắng mặt trong một bộ lọc hoặc một lượt chưa đầy đủ không bị tự xóa. Đây không phải bằng chứng sự kiện đã bị hủy.

Kho SQLite và định dạng changes/patch vẫn được giữ để tương thích, phục vụ bản ghi mới và việc hoàn thiện bản ghi thiếu. Chúng không làm phát sinh request kiểm tra lại giá hoặc cập nhật sự kiện đã đầy đủ. Crawler không gửi HTTP PATCH hay sửa Catalog của ứng dụng.

## Phân trang, batch và phục hồi

Tool duyệt các trang tìm kiếm theo `hasMore`, kiểm tra trang bị lặp/sai schema và chống trùng sự kiện giữa các trang. `--page-size` có alias `--batch-size`. Ngoài khoảng nghỉ từng request, giữa các trang có khoảng nghỉ ngẫu nhiên mặc định 3–7 giây; chỉnh bằng `--batch-pause-min` và `--batch-pause-max`.

Trang chỉ chứa sự kiện đã có vẫn được duyệt tiếp để tìm sự kiện mới ở các trang sau. Việc gặp nhiều ID đã biết không đồng nghĩa API bị lặp trang; kiểm tra an toàn phân trang dùng để phát hiện phản hồi sai/lặp của nguồn, không dùng để dừng khi một trang toàn sự kiện cũ.

Checkpoint lưu cả trang hiện tại và danh sách sự kiện còn chờ trong batch. Mỗi sự kiện mới được lưu ngay sau khi xử lý. Khi tiếp tục, tool xử lý phần còn chờ trước, không tải lại toàn bộ các trang đã xong. Các lỗi chi tiết được giữ trong hàng đợi retry. `--limit` chỉ tính bản ghi cần tải mới hoặc hoàn thiện, không tính sự kiện đầy đủ đã bỏ qua; `--max-pages` vẫn giới hạn số trang được đọc mỗi lần thực thi. Vì vậy `--resume` có thể tiến sang batch tiếp theo thay vì mắc kẹt ở giới hạn cũ.

Kết quả phân trang có thể thay đổi trong lúc website cập nhật; checkpoint không tạo snapshot giao dịch của website. Những scan đầy đủ tiếp theo vẫn cần thiết để phát hiện sự kiện mới chèn ở đầu danh sách.

Khi nhận HTTP 429, tool tăng thời gian chờ theo cấp số nhân có jitter, tuân thủ `Retry-After` và lưu cooldown dùng chung trong SQLite. Nếu cần chờ dài hoặc đã hết retry, lượt hiện tại dừng, giữ checkpoint; scheduler hoặc lần chạy sau không gửi request trước thời hạn cooldown. Lỗi liên tiếp ở chế độ lặp cũng làm tăng khoảng nghỉ giữa các lượt.

Lấy tối đa 10 sự kiện mới hoặc cần hoàn thiện vào kho/file riêng:

```powershell
python scripts/crawl_ticketbox.py --limit 10 --output data/ticketbox/sample.json
```

Chỉ lấy thông tin danh sách, giảm số request:

```powershell
python scripts/crawl_ticketbox.py --limit 100 --summary-only
```

Phân trang không giới hạn số lượng sự kiện, nhưng dừng khi hết dữ liệu hoặc đạt giới hạn trang:

```powershell
python scripts/crawl_ticketbox.py --limit 0 --max-pages 100 --page-size 20
```

`--limit 0` không có nghĩa là bỏ mọi giới hạn: `--max-pages` vẫn áp dụng. Trường `complete`, `stopReason`, `stats` và `errors` trong file cho biết phạm vi thực sự đã lấy được.

## Các tùy chọn

| Tùy chọn | Mặc định | Ý nghĩa |
| --- | --- | --- |
| `--output PATH` | `data/ticketbox/events.json` | File JSON đầu ra. |
| `--limit N` | `50` | Số bản ghi tối đa cần tải mới/hoàn thiện mỗi lượt; không tính sự kiện đầy đủ đã bỏ qua. `0` lấy đến hết kết quả hoặc giới hạn trang. |
| `--max-pages N` | `100` | Ngân sách số trang mỗi lần thực thi ở chế độ tìm kiếm. |
| `--page-size N` | `20` | Số kết quả mỗi trang, từ `1` đến `100`. |
| `--query TEXT` | Không lọc | Từ khóa tìm kiếm. |
| `--category CODES` | Không lọc | Mã danh mục của Ticketbox; có thể truyền nhiều mã, ngăn cách bằng dấu phẩy. |
| `--from-date YYYY-MM-DD` | Không lọc | Ngày bắt đầu bộ lọc; phải dùng cùng `--to-date`. |
| `--to-date YYYY-MM-DD` | Không lọc | Ngày kết thúc bộ lọc; phải dùng cùng `--from-date`. |
| `--event-url URL` | Không dùng | URL chi tiết HTTPS thuộc Ticketbox; có thể lặp tùy chọn để lấy nhiều URL. |
| `--summary-only` | Tắt | Chỉ lấy dữ liệu danh sách, không bổ sung thông tin qua API chi tiết. |
| `--delay-min`, `--delay-max` | `1`, `3` | Chọn ngẫu nhiên khoảng nghỉ giữa request; min tối thiểu `0.5` giây. |
| `--delay SECONDS` | Không dùng | Tùy chọn tương thích để đặt khoảng nghỉ cố định. |
| `--batch-pause-min`, `--batch-pause-max` | `3`, `7` | Khoảng nghỉ ngẫu nhiên giữa các trang, tính bằng giây. |
| `--state PATH` | `<output-stem>.sqlite3` | Kho trạng thái, chỉ mục chống trùng, checkpoint và cooldown. |
| `--changes-output PATH` | `<output-stem>.changes.json` | File tương thích changes/patch; không cần dùng trong quy trình chỉ bổ sung sự kiện mới. |
| `--resume` | Tắt ở chế độ một lượt | Tiếp tục scan có cùng bộ lọc và page size. |
| `--restart-scan` | Tắt | Luôn bắt đầu scan mới, kể cả chế độ lặp. |
| `--watch` | Tắt | Lặp tuần tự cho đến Ctrl+C hoặc đạt giới hạn. |
| `--interval-min`, `--interval-max` | `900`, `1800` | Khoảng nghỉ giữa các lượt, tính bằng giây. |
| `--at HH:MM` | Không dùng | Lịch hằng ngày UTC+7; có thể lặp nhiều mốc giờ. |
| `--hours N` | Không giới hạn | Giới hạn thời lượng, tự bật chế độ lặp. Lượt đang chạy được phép hoàn tất. |
| `--max-runs N` | `0` | Số lượt tối đa trong chế độ lặp; `0` là không giới hạn. |
| `--run-immediately` | Tắt | Chạy ngay một lượt khi dùng lịch `--at`. |
| `--timeout SECONDS` | `30` | Timeout request. |
| `--retries N` | `2` | Số lần thử lại sau lỗi có thể phục hồi; từ `0` đến `5`. |
| `--strict` | Tắt | Trả exit code khác `0` nếu kết quả có lỗi hoặc chỉ hoàn thành một phần. |

Danh mục Ticketbox và `categorySlugs` của project là hai hệ khác nhau. `--category` nhận **mã từ Ticketbox**, không nhận tên hiển thị tiếng Việt hoặc mặc nhiên nhận slug của Catalog.

Lọc theo từ khóa và khoảng ngày:

```powershell
python scripts/crawl_ticketbox.py --query "concert" --from-date 2026-12-01 --to-date 2026-12-31 --limit 20
```

Lấy các sự kiện cụ thể bằng cách thay URL mẫu bằng URL chi tiết thực tế:

```powershell
python scripts/crawl_ticketbox.py --event-url "https://ticketbox.vn/ct-musicfest-bentre-26871" --output data/ticketbox/selected.json
```

Có thể lặp `--event-url URL` cho nhiều sự kiện trong cùng lần chạy. Chế độ URL không dùng cùng `--summary-only` hoặc các bộ lọc tìm kiếm `--query`, `--category`, `--from-date`, `--to-date`. Chỉ chấp nhận URL chi tiết HTTPS hợp lệ thuộc Ticketbox; không truyền URL API hoặc URL website khác. URL ví dụ đã được kiểm tra ngày 06/12/2026; sự kiện có thể thay đổi hoặc ngừng hiển thị về sau.

## Nguồn dữ liệu và cách crawl

Các endpoint công khai được sử dụng:

- Danh sách/tìm kiếm: `GET https://api-v2.ticketbox.vn/search/v2/events`.
- Chi tiết: `GET https://api-v2.ticketbox.vn/gin/api/v2/events/{id}`.
- Chi tiết vé của một suất: `GET https://api-v2.ticketbox.vn/gin/api/v2/events/showings/{showingId}`; với suất lazy theo ngày, thêm `?date=YYYY-MM-DD`.

Tool kiểm tra và tuân thủ `robots.txt`, giới hạn tốc độ request, timeout và retry. Không dùng tài khoản, cookie hay token; không vượt cơ chế bảo vệ hoặc cố truy cập dữ liệu riêng tư. Khi nguồn từ chối truy cập hoặc thay đổi cấu trúc, kiểm tra thông báo lỗi và file xuất trước khi dùng dữ liệu. Không tắt quy tắc truy cập để tiếp tục crawl.

Chế độ mặc định lấy danh sách trước, bỏ qua sự kiện đã crawl đầy đủ, sau đó lấy chi tiết cho sự kiện mới hoặc bản ghi còn thiếu. `--summary-only` phù hợp để xem nhanh danh sách; các trường mô tả, đơn vị tổ chức, suất diễn hoặc hạng vé có thể thiếu vì nguồn danh sách không cung cấp đủ. Một lần chạy đầy đủ sau đó có thể hoàn thiện các bản ghi summary này.

Thông tin thời gian được chuẩn hóa khi nguồn cung cấp đủ dữ liệu, kèm `timezone` để giữ ngữ cảnh. Giá tiền luôn cần đọc cùng `currency`; không tự quy đổi VND sang USD. Dữ liệu nguồn không có được giữ trống hoặc ghi cảnh báo, không tự tạo ngày kết thúc, sức chứa, số vé tồn hay lịch mở bán.

### Suất diễn theo ngày và vé tải bổ sung

Một số sự kiện trải nghiệm trả danh sách `showings` có `isLazy: true` nhưng không có `ticketTypes`. Tool gọi API chi tiết suất như frontend của Ticketbox, truyền ngày địa phương theo UTC+7. API này có thể trả loại vé trực tiếp hoặc các nhóm `ticketTypeGroups` chứa mảng vé con `ticketTypes`.

Tool chỉ đưa **vé con thực tế** vào `shows[].ticketTypes[]`, với `sourceKind: "ticket-type"`. Các nhóm nằm ở `shows[].ticketGroups[]`, với `sourceKind: "ticket-type-group"` và danh sách `ticketTypeIds`. Vé giữ liên kết về nhóm qua `sourceGroupId`, `sourceGroupName` hoặc `sourceGroupIds` khi có. Giá thấp nhất của nhóm không được dùng thay giá của từng vé con. Ví dụ, một nhóm có giá từ 340.000 VND vẫn có thể chứa vé người lớn 450.000 VND và vé trẻ em 340.000 VND.

Mỗi response được kiểm tra đúng ID sự kiện nội bộ, ID suất và ngày yêu cầu trước khi ghép vào suất tương ứng. Cache request trong một event dùng ID suất cùng ngày Việt Nam; không lấy dữ liệu của một ngày rồi áp dụng cho mọi ngày dùng chung ID. Các bản ghi xuất có khóa:

```text
event.sourceKey      = ticketbox.vn:<public-event-id>
show.sourceKey       = <public-event-id>:<showing-id>:<startAt>
ticketType.sourceKey = <show.sourceKey>:<ticket-type-id>
```

Với 30 ngày lazy khác nhau, một event mới có thể cần thêm **30 request chi tiết suất**, ngoài request tìm kiếm và chi tiết event. `--limit` giới hạn số event cần tải mới/hoàn thiện mỗi lượt, không phải tổng request; `--max-pages` chỉ giới hạn trang tìm kiếm. Khoảng nghỉ và cơ chế cooldown vẫn áp dụng cho các request vé. Một suất thường đã có đủ vé trong event detail không cần gọi bổ sung. Ở các lượt sau, event đã crawl đầy đủ được bỏ qua nên không tải lại 30 ngày này.

Trong lần xác minh ngày **06/12/2026**, các event VinWonders được kiểm tra cung cấp 30 ngày từ **06/12/2026 đến 04/01/2027** trong event detail. Đây là phạm vi nguồn công khai cung cấp tại thời điểm đó, không phải cam kết cố định 30 ngày hay lịch đầy đủ cho mọi ngày trong tương lai. Tool chỉ xử lý các suất được nguồn trả về, không tự sinh ngày tương lai hoặc đoán endpoint tiếp trang. Khi nguồn báo `hasMore` hay thông tin trang tiếp theo nhưng chưa có protocol phân trang suất/vé được xác minh, tool báo lỗi thay vì đánh dấu dữ liệu đầy đủ.

API vé theo ngày đôi khi trả giờ bắt đầu/kết thúc khác giờ của suất trong event detail. Tool giữ lịch suất gốc ở `startAt`/`endAt` và lưu lịch khác từ API vé ở `sourceTicketDetailStartAt`/`sourceTicketDetailEndAt` để người dùng kiểm tra, không âm thầm thay lịch gốc.

Nếu nguồn chỉ trả nhóm giới thiệu mà không có đủ vé con, `ticketDetailsComplete` là `false`, event có `detailStatus: "partial"` và có cảnh báo/lỗi; bản ghi mới này được giữ trong hàng đợi retry để hoàn thiện. Không coi nhóm vé là loại vé thực tế để lấp chỗ trống. Sự kiện đã đầy đủ từ trước được bỏ qua ngay từ bước kiểm tra trùng.

## Cấu trúc file JSON

Object ngoài cùng có các trường:

| Trường | Nội dung |
| --- | --- |
| `schemaVersion` | Phiên bản cấu trúc xuất; hiện tại là `2` (tích lũy dữ liệu và metadata). |
| `source` | `ticketbox.vn`. |
| `crawledAt` | Thời điểm bắt đầu crawl, theo ISO 8601. |
| `completedAt` | Thời điểm hoàn tất lần chạy, theo ISO 8601. |
| `filters` | Các tham số/bộ lọc của lần chạy. |
| `runId`, `resumed` | ID scan và cờ cho biết đang tiếp tục checkpoint. |
| `stats` | Thống kê lượt xử lý và kho xuất; `eventsCrawled` là số event cần tải mới/hoàn thiện đã xử lý trong lượt, `eventsExported` là tổng event tích lũy. |
| `complete` | Cờ hoàn tất scan/phạm vi yêu cầu, đọc cùng `stopReason`; không phải cam kết bao phủ mọi lịch tương lai của Ticketbox. |
| `stopReason` | Lý do dừng, ví dụ hết dữ liệu, đạt giới hạn hoặc gặp lỗi. |
| `events` | Toàn bộ sự kiện đã chuẩn hóa được lưu trong kho tích lũy, gồm dữ liệu từ các lượt hoặc bộ lọc trước. |
| `errors` | Các lỗi được ghi nhận trong lần chạy. |
| `stateFile`, `changesFile` | Đường dẫn kho SQLite và file thay đổi được xuất. |

Mỗi phần tử `events` gồm các nhóm dữ liệu chính sau. Một số trường có thể là `null` hoặc danh sách rỗng tùy dữ liệu nguồn và chế độ chạy:

| Trường/nhóm | Nội dung |
| --- | --- |
| `sourceId`, `sourceUrl`, `sourceKey` | ID công khai, URL chi tiết và khóa nguồn ổn định; dùng đối chiếu, chống trùng khi chuẩn bị import. |
| `detailStatus`, `ticketDetailsComplete` | Trạng thái dữ liệu chi tiết được lưu và cờ đầy đủ vé công khai. Bản ghi `partial`/`failed` cần hoàn thiện; bản ghi đầy đủ được bỏ qua ở các lượt sau. |
| `crawlMetadata` | Metadata hỗ trợ lưu trữ/phục hồi và trạng thái xử lý bản ghi. |
| `title` | Tên sự kiện. |
| `descriptionHtml`, `descriptionText` | Mô tả đầy đủ dưới dạng HTML và văn bản. |
| `sourceCategories`, `categorySlugs` | Danh mục gốc và danh mục đã ánh xạ sang Catalog. |
| `startAt`, `endAt`, `timezone` | Thời gian cấp event do nguồn trả về và múi giờ; có thể chỉ là ngày đầu của event nhiều ngày. |
| `sourceEventStartAt`, `sourceEventEndAt` | Bản lưu rõ ràng thời gian cấp event của nguồn để đối chiếu với khoảng thời gian chuẩn bị import. |
| `currency`, `minPrice` | Tiền tệ và mức giá thấp nhất nếu nguồn cung cấp. |
| `images` | Các URL ảnh, gồm `descriptionImageUrls` cho ảnh trong phần mô tả; tool chỉ lưu URL. |
| `venue` | Tên địa điểm và các thành phần địa chỉ có thể xác định từ nguồn. |
| `organizer` | Thông tin đơn vị tổ chức công khai. |
| `shows` | Suất diễn có `sourceKey`, `ticketDetailsComplete`, `ticketGroups` và `ticketTypes`; lịch khác từ API vé nằm ở `sourceTicketDetailStartAt`/`sourceTicketDetailEndAt` nếu có. |
| `catalogDraft` | Bản ánh xạ hỗ trợ chuẩn bị import, có `readyToImport: false` và `missingRequirements`. |
| `warnings` | Các cảnh báo về dữ liệu thiếu, ánh xạ hoặc giới hạn import. |

Không dùng `sourceId` của Ticketbox thay cho GUID nội bộ của project. Khi xây importer sau này, nên quản lý ánh xạ nguồn bằng cặp `source` + `sourceId` để tránh tạo trùng khi crawl lại. `sourceId` dùng ID công khai (`originalId`) xuất hiện trên URL; `sourceInternalId` giữ ID nội bộ trong phản hồi API. Với sự kiện cũ, hai ID này có thể khác nhau: API chi tiết phải được gọi bằng ID công khai. `sourceOriginalId` được lưu thêm để đối chiếu dữ liệu nguồn.

## Chuẩn bị dùng trong Ticketing Platform

Các DTO đích nằm ở:

```text
production/backend/src/Modules/Ticketing.Catalog/Api/DTOs/CatalogRequests.cs
```

`catalogDraft` giúp đối chiếu các trường như `title`, `description`, `categorySlugs`, `mode`, `organizerName`, `organizerInfo`, `startAt`, `endAt`, `currency`. Mô tả đầy đủ vẫn được giữ ở trường dữ liệu nguồn; khi chuẩn bị draft phải tôn trọng giới hạn độ dài của Catalog và xem `warnings` nếu có rút gọn.

Với sự kiện nhiều suất, `catalogDraft.startAt`/`endAt` mở rộng từ thời gian cấp event để bao trùm toàn bộ lịch trong `shows[]`; không tự tạo thêm lịch hay ngày kết thúc. Thời gian cấp event gốc vẫn nằm ở `startAt`/`endAt` và `sourceEventStartAt`/`sourceEventEndAt`. Việc mở rộng khoảng thời gian được ghi trong `warnings` để kiểm tra trước khi import.

`catalogDraft.readyToImport` luôn là `false`. Danh sách `missingRequirements` chỉ rõ những gì cần giải quyết, gồm tài nguyên media/venue nội bộ, ngữ cảnh tổ chức và cấu hình sức chứa hạng vé. Để tạo sự kiện thật cần một bước import riêng có xác thực và kiểm tra nghiệp vụ:

1. Chọn tài khoản và tổ chức có quyền tạo sự kiện.
2. Đối chiếu hoặc tạo venue thuộc đúng tài khoản/tổ chức cho sự kiện offline.
3. Xác nhận quyền sử dụng ảnh rồi tải lên Media của project để nhận `bannerMediaId`. URL ảnh Ticketbox không thay thế được ID media nội bộ.
4. Kiểm tra tên, mô tả, danh mục, thời gian và currency; tạo sự kiện ở trạng thái Draft.
5. Tạo suất diễn và hạng vé sau khi có lịch bán, sức chứa và cấu hình bán vé hợp lệ. Chỉ xuất bản sau khi hoàn tất quy trình của Catalog.

Project yêu cầu banner nội bộ hợp lệ ngay khi tạo sự kiện. Sự kiện offline cần venue nội bộ. `endAt` phải sau `startAt`; thời gian mỗi show phải nằm trong khoảng thời gian sự kiện.

Chỉ ánh xạ `mode` khi nguồn thể hiện rõ cờ online/offline. Nếu không có thông tin rõ ràng, `catalogDraft.mode` là `null` để người import xác nhận; không suy đoán từ trường `type` dạng số của Ticketbox.

Catalog hiện hỗ trợ các slug:

```text
live-music
stage-art
sport
festival-market
exhibition
food
family-kids
workshop
travel-experience
```

Danh mục nguồn không ánh xạ chắc chắn được cần kiểm tra thủ công. Không tạo slug lạ để đưa vào request của Catalog.

**Không suy đoán tồn kho:** số vé đang còn mua được, trạng thái sold-out hoặc giá thấp nhất không phải tổng sức chứa. Không tự điền capacity, sơ đồ ghế, số ghế đã bán hoặc số vé còn lại nếu nguồn không cung cấp dữ liệu có ý nghĩa tương ứng. Không dùng thông tin người bán bên ngoài làm thông tin ngân hàng/đối soát của tổ chức nội bộ.

Backend mặc định USD khi bỏ trống currency của sự kiện mới. Vì vậy cần giữ currency lấy từ nguồn, đặc biệt là `VND`; không bỏ trống rồi để backend tự mặc định.

## Hiển thị nội dung và quyền sử dụng

HTML từ website bên ngoài là **nội dung không đáng tin cậy**. Ưu tiên hiển thị `descriptionText` như văn bản. Chỉ render `descriptionHtml` sau khi đi qua bộ lọc HTML phù hợp; không đưa trực tiếp vào `innerHTML` hoặc `dangerouslySetInnerHTML`.

Tên, mô tả và ảnh có thể thuộc bản quyền của Ticketbox hoặc ban tổ chức. Xác nhận quyền sử dụng và điều khoản nguồn trước khi tái sử dụng, tải ảnh, công bố lại hoặc đưa vào dữ liệu thương mại. File crawl giữ URL nguồn để thuận tiện kiểm tra; việc truy cập công khai không đồng nghĩa có quyền sao chép hay phát hành lại.

## Kiểm tra kết quả và lỗi

Ví dụ đọc file bằng Python:

```powershell
python -c "import json; p='data/ticketbox/events.json'; d=json.load(open(p, encoding='utf-8')); print('events:', len(d['events'])); print('complete:', d['complete']); print('stopReason:', d['stopReason']); print('errors:', len(d['errors']))"
```

Chạy chế độ nghiêm ngặt khi cần phát hiện kết quả thiếu qua exit code:

```powershell
python scripts/crawl_ticketbox.py --limit 20 --strict
if ($LASTEXITCODE -ne 0) { Write-Error "Crawl có lỗi hoặc chưa hoàn tất; kiểm tra file JSON và log." }
```

Không kết luận file đầy đủ chỉ vì có phần tử trong `events` hoặc lệnh đã kết thúc. Đọc `complete`, `stopReason`, `stats`, `errors` và `warnings` trước khi sử dụng. Khi lỗi mạng/giới hạn tốc độ kéo dài, thử lại sau với số lượng nhỏ và khoảng nghỉ dài hơn; không chạy nhiều tiến trình song song để né giới hạn của nguồn.

Exit code `0` nghĩa là không có lỗi trong phạm vi yêu cầu. Dừng vì `--limit` hoặc `--max-pages` vẫn ghi `complete: false` và lý do tương ứng; đó không phải lỗi mạng. Khi bật `--strict`, các trường hợp này trả `1`. Lỗi API, schema hoặc ghi file cũng trả `1`, kể cả khi chưa bật `--strict`; ngắt bằng Ctrl+C trả `130`.

Tool ghi file tạm rồi thay thế nguyên tử từng file. Nếu lỗi trước khi xử lý được bất kỳ sự kiện nào, file output cũ được giữ nguyên. Nếu đã xử lý được một phần, file JSON mới vẫn chứa **toàn bộ dữ liệu tích lũy trong SQLite**, gồm sự kiện mới và bản ghi thiếu đã hoàn thiện, cùng `errors`/`complete: false`; không rút file về chỉ còn phần vừa crawl. Các bản ghi đầy đủ đã có giữ nguyên khi việc tải sự kiện mới gặp lỗi. Nếu lỗi ghi JSON, trạng thái SQLite và checkpoint đã lưu vẫn còn để phục hồi. Hai file output và changes được thay thế riêng, không phải một giao dịch nguyên tử chung; dùng `runId` để đối chiếu nếu cần đọc file changes tương thích. Snapshot trong `data/ticketbox/` được bỏ qua bởi Git để tránh commit dữ liệu và nội dung của bên thứ ba ngoài ý muốn.

## Chạy kiểm thử

```powershell
python -m unittest discover -s scripts/tests -p "test_*ticketbox*.py" -v
```

Kiểm thử tự động và một lần crawl thực tế phục vụ hai mục đích khác nhau: test kiểm tra hành vi của tool; lần chạy thực tế xác nhận endpoint và cấu trúc dữ liệu của Ticketbox còn tương thích tại thời điểm sử dụng.
