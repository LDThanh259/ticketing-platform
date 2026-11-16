# Kiến trúc tổng thể — production

Ngày rà soát: 2026-09-06. Snapshot Git: `ebf425424117de0351df03be4ae81bc877f469ce`; dùng nội dung working tree hiện tại. Chủ thể bàn giao: đội phát triển và QA.

## Phạm vi và cách đọc

Chỉ rà soát mã nguồn, tests, công cụ và cấu hình trong `production/`, theo yêu cầu bổ sung của người dùng. Không đánh giá PoC, spikes, src/tests ở gốc repo như chức năng production. Tài liệu yêu cầu và báo cáo cũ ngoài production được dùng làm bằng chứng đối chiếu, không mở rộng phạm vi mã nguồn.

Bộ này là baseline bàn giao có truy vết, gồm hiện trạng và thiết kế đích được phân biệt rõ. Từng chức năng có mã ổn định, nghiệp vụ, contract/hàm, thiếu sót và acceptance. Các API đề xuất chưa tồn tại không phải API có thể gọi ngay. Quyết định adapter VNPAY theo merchant contract và capacity pilot vẫn là điều kiện cần xác nhận bằng chứng trước triển khai, không được đoán thành thông số provider.

- [Báo cáo tổng hợp theo chức năng](bao-cao-ra-soat-tong-hop.md).
- [Gói việc theo chức năng](goi-viec.md).
- [Đối chiếu báo cáo cũ](doi-chieu-bao-cao-cu.md).
- [Kiểm kê source production](kiem-ke-production.md).
- [Schema dữ liệu production](schema-du-lieu-production.md).
- [Danh mục model nghiệp vụ](danh-muc-model.md).
- [Contract chung và quyết định thiết kế](hop-dong-chung.md).
- [Hướng dẫn môi trường và nghiệm thu](van-hanh-chung.md).

## Hệ thống hiện tại

Backend là modular monolith ASP.NET Core net9.0, EF Core/Npgsql 9.0.3, PostgreSQL. Entrypoint thật là [production/backend/src/Ticketing.Api/Program.cs:32](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Api/Program.cs:32). Dockerfile build/publish project này. `production/backend/Program.cs` là bản legacy nằm ngoài thư mục compile của project thật; việc nhìn thấy middleware ở bản legacy không chứng minh nó chạy trong container.

Frontend là React 18 + TypeScript, Vite 5, React Router 6, Konva/react-konva; SignalR client 8. Giao tiếp BFF dùng cookie session và CSRF. Database là nguồn quyết định inventory; SignalR/SSE chỉ cập nhật hiển thị. Keycloak phục vụ OIDC, PostgreSQL lưu session/quyền và domain. Media có storage Local/MinIO; RabbitMQ dùng video và notification; email adapter Brevo, push FCM, SMS hiện là Telegram simulation.

```mermaid
flowchart LR
  Browser["SPA React"] --> Nginx["nginx"]
  Nginx --> API["ASP.NET API/BFF"]
  API --> Identity["Identity"]
  Identity --> OIDC["Keycloak"]
  API --> Catalog["Catalog"]
  Catalog --> Media["Media"]
  Catalog --> Map["MapDefinition"]
  Catalog --> Outbox["Outbox"]
  Outbox --> Inventory["Inventory"]
  API --> Booking["Booking: hold + internal confirm"]
  Booking --> Inventory
  Inventory --> PG["PostgreSQL"]
  Map --> PG
  Catalog --> PG
  Identity --> PG
  PG --> Listener["LISTEN/NOTIFY"]
  Listener --> Hubs["SignalR + SSE legacy"]
  Hubs --> Browser
  Media --> Storage["Local / MinIO"]
  Media --> Rabbit["RabbitMQ"]
  Rabbit --> Notification["Notification / video worker"]
  API -. "chưa triển khai" .-> Payment["Payment"]
  Payment -.-> Tickets["Ticketing"]
  Tickets -.-> Admission["Admission"]
```

Đồ thị phân biệt dependency runtime và luồng đề xuất. Payment/Ticketing/Admission được đăng ký module nhưng registration trống. Không có luồng sản xuất đầy đủ giữ chỗ → order → payment → ticket → check-in.

## Kiểm kê module

| Nhóm | Mục tiêu | Phụ thuộc và nơi sử dụng | Chức năng |
|---|---|---|---|
| [Identity](../module-identity/01-nghiep-vu.md) | Thiết lập danh tính, phiên BFF và phân quyền theo dữ liệu máy chủ. | Core, Infrastructure, Keycloak; Catalog, Media, Notification, Booking và Admission sử dụng danh tính/quyền. | 42 |
| [Catalog](../module-catalog/01-nghiep-vu.md) | Quản lý địa điểm, sự kiện, suất diễn và hạng vé; công bố danh mục. | Identity, Media reader, MapDefinition reader, Core và Infrastructure; Inventory nhận catalog.event.published; frontend đọc Catalog. | 20 |
| [MapDefinition](../module-mapdefinition/01-nghiep-vu.md) | Lưu hình học venue, khu vực, hàng và định nghĩa ghế ổn định. | CatalogVenueId là tham chiếu nghiệp vụ; Identity kiểm tra quyền; Catalog/Inventory đọc capacity/layout; Media lưu ảnh nền. | 4 |
| [Inventory](../module-inventory/01-nghiep-vu.md) | Ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời. | MapDefinition, Core, Infrastructure/PostgreSQL; Booking gọi reservation; Catalog phát event provisioning. | 12 |
| [Booking](../module-booking/01-nghiep-vu.md) | Giữ chỗ 15 phút, chuyển hold thành đơn với giá máy chủ và quyền sở hữu. | Inventory, ICatalogTicketTypeReader, Identity, CrossModuleUnitOfWork; Payment/Ticketing sẽ sử dụng order. | 8 |
| [Payment](../module-payment/01-nghiep-vu.md) | Xác minh thanh toán, đối soát và hoàn tiền an toàn. | Đề xuất: Booking/order, Inventory/UoW, outbox; Ticketing nhận sự kiện paid. | 5 |
| [Ticketing](../module-ticketing/01-nghiep-vu.md) | Phát hành một vé cho mỗi admission unit đã thanh toán và quản lý QR. | Đề xuất: Booking, Payment event, Inventory, Notification, Identity; Admission kiểm tra vé. | 3 |
| [Admission](../module-admission/01-nghiep-vu.md) | Xác minh và ghi nhận vào cổng đúng một lần. | Đề xuất: Ticketing, Identity và PostgreSQL; báo cáo đọc check-in. | 3 |
| [Media](../module-media/01-nghiep-vu.md) | Lưu, xác minh và phân phối ảnh/tệp/video phục vụ nội dung. | Identity, storage Local/MinIO, RabbitMQ, Infrastructure outbox; Catalog/MapDefinition tham chiếu Media. | 17 |
| [Notification](../module-notification/01-nghiep-vu.md) | Thông báo in-app, email, push và lịch gửi; quản lý mẫu và lựa chọn nhận. | Brevo, Firebase FCM, Telegram simulation, RabbitMQ, SignalR, PostgreSQL, Identity. | 28 |
| [Platform](../module-nen-tang/01-nghiep-vu.md) | Cung cấp contract, transaction, cache, hàng đợi, health, audit và middleware. | Core ← Infrastructure ← API composition root và modules; PostgreSQL, RabbitMQ, Serilog. | 10 |
| [Frontend](../module-frontend/01-nghiep-vu.md) | Cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính. | React 18, TypeScript, Vite 5, Konva/react-konva, React Router 6, SignalR client 8; API/BFF. | 26 |
| [Operations](../module-van-hanh/01-nghiep-vu.md) | Build, migrate, triển khai, smoke, rollback và seed có kiểm soát. | Docker Compose, PostgreSQL 16, RabbitMQ 3.13, .NET 9, Node 24, nginx, GitHub Actions. | 6 |

Dependency project/package thực được liệt kê trong phụ lục kỹ thuật từng module. Core/Infrastructure/host được nhóm trong Nền tảng; frontend component cùng một workflow được nhóm theo chức năng thay vì coi mỗi nút/component là module nghiệp vụ.

## Thuật ngữ thống nhất

| Thuật ngữ | Ý nghĩa |
|---|---|
| Event | Sự kiện; có nội dung và một hoặc nhiều show |
| Show | Suất diễn; inventory tách theo show |
| Venue | Địa điểm; Catalog sở hữu metadata |
| Section / Row / SeatDefinition | Khu vực / hàng / định nghĩa ghế; chỉ hình học và định danh |
| TicketType | Hạng vé và giá/cửa sổ bán/capacity |
| InventoryUnit | Một ghế của một show, có trạng thái Available/Held/Sold |
| InventoryBucket | Capacity GA của hạng vé/show |
| Hold | Quyền giữ chỗ tạm thời 15 phút theo DB time |
| BucketHold | Allocation GA theo hold để release đúng một lần |
| Order | Đơn hàng với giá snapshot từ server |
| PaymentAttempt | Một lần thanh toán gắn order; hiện mới là thiết kế |
| Ticket | Một quyền vào cổng sau Paid, không đồng nghĩa TicketType |
| Actor | GUID nội bộ lấy từ session, không nhận tùy ý từ body |
| Tenant / organization | Tổ chức; scope quyền phải được kiểm ở backend |
| Outbox / Inbox | Bản ghi phát event / chống xử lý trùng theo consumer |
| Ready | Tùy domain: health readiness không chứng minh media ready hoặc sẵn sàng mở bán |

## Quyền ưu tiên khi tài liệu mâu thuẫn

1. Yêu cầu người dùng hiện tại: production-only và chỉ ghi Markdown.
2. Hiện trạng thực thi: project/entrypoint/source hiện tại; comment và báo cáo cũ có thể lỗi thời.
3. Nghiệp vụ MVP tại `docs/product/mvp-scope.md`; capability rộng trong `docs/use_case.md` là roadmap, không tự đưa vào MVP.
4. Quyết định đích trong tài liệu này được gắn “đề xuất/giả định” và phải qua acceptance.

Ví dụ mâu thuẫn đã xử lý: capacity từng bị ghi immutable nhưng đã có UpdateTicketType cho Draft/PendingReview; SSE trước đây chính, hiện SignalR là hướng mặc định; không còn đúng khi nói MapDefinition chưa có API. DB cột tùy module có snake_case/PascalCase; không tự đổi tên để “chuẩn hóa”.

## Giới hạn xác minh

Audit tĩnh: không build, không chạy server, không migrate/seed, không gọi provider, không gửi notification. Những thao tác đó tạo build artifacts, dữ liệu hoặc side effect ngoài phạm vi chỉ-đọc. Các số test pass trong báo cáo cũ được ghi là lịch sử, không giả thành kết quả mới.

Tiêu chí “ĐÃ TRIỂN KHAI ĐẦY ĐỦ” của file yêu cầu bao gồm chạy được, khớp nghiệp vụ và edge cases. Khi chưa đủ bằng chứng runtime tại snapshot, chức năng có code được phân loại bảo thủ “TRIỂN KHAI DỞ DANG/THIẾU SÓT”, với lý do là thiếu chứng cứ nghiệm thu nếu chưa thấy lỗi cụ thể. Không suy rằng mọi hàm có lỗi, không dùng tỷ lệ trạng thái làm phần trăm số code đã viết.

Không module nào được chứng nhận production-ready trong audit này. Các blocker xác định được nằm ở quyền truy cập dữ liệu, HTML mô tả, transaction/outbox, Booking deployment và luồng fulfillment chưa triển khai.
