# Frontend — kỹ thuật

> Đây là đặc tả kỹ thuật và đối chiếu code/test cho mã nguồn `production/`. Acceptance local ngày 2026-09-19 đã pass; chưa có log runtime/staging.

## Kiến trúc module

Mục tiêu kỹ thuật: Cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính. Dependency chung: React 18, TypeScript, Vite 5, Konva/react-konva, React Router 6, SignalR client 8; API/BFF.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Frontend"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [main.tsx](../../production/frontend/src/main.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [HomePage.tsx](../../production/frontend/src/home/HomePage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [CatalogPage.tsx](../../production/frontend/src/catalog/CatalogPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [EventDetailPage.tsx](../../production/frontend/src/catalog/EventDetailPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [CreateEventPage.tsx](../../production/frontend/src/createEvent/CreateEventPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [MyEventsPage.tsx](../../production/frontend/src/organizer/MyEventsPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [MapEditorPage.tsx](../../production/frontend/src/map/MapEditorPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [VenueSeatingMapView.tsx](../../production/frontend/src/map/VenueSeatingMapView.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [availabilityRealtime.ts](../../production/frontend/src/shared/realtime/availabilityRealtime.ts) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [auth.tsx](../../production/frontend/src/shared/auth.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [UsersPage.tsx](../../production/frontend/src/admin/users/UsersPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [RolesPage.tsx](../../production/frontend/src/admin/roles/RolesPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [PermissionsPage.tsx](../../production/frontend/src/admin/permissions/PermissionsPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [OrgMembersPage.tsx](../../production/frontend/src/admin/orgs/OrgMembersPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AuditLogsPage.tsx](../../production/frontend/src/admin/audit/AuditLogsPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [NotificationsPage.tsx](../../production/frontend/src/admin/notification/NotificationsPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [TemplatesPage.tsx](../../production/frontend/src/admin/notification/TemplatesPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [PreferencesPage.tsx](../../production/frontend/src/admin/notification/PreferencesPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [DeviceTokensPage.tsx](../../production/frontend/src/admin/notification/DeviceTokensPage.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [index.tsx](../../production/frontend/src/views/admin/default/index.tsx) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [routes.ts](../../production/frontend/src/routes.ts) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

Module không có EF model snapshot hiện hữu trong production. Schema đề xuất, nếu có, được ghi trong [hợp đồng chung](../00-tong-quan/hop-dong-chung.md) và từng feature; không được migrate trước khi contract, ownership và rollback được review.

### Dependency và cấu hình

- Thư viện/service/module: React 18, TypeScript, Vite 5, Konva/react-konva, React Router 6, SignalR client 8; API/BFF.
- Biến môi trường/cấu hình: VITE_API_BASE_URL, VITE_SIGNALR_BASE_URL; chỉ cấu hình public.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="FRONTEND-001"></a>
## FRONTEND-001 — Routing và bảo vệ trang

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [main.tsx](F:/Learn/ticketing-platform/production/frontend/src/main.tsx:8) — `App (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `App (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khớp URL bằng React Router.
2. Render public/admin/organizer layout tương ứng.
3. ProtectedRoute kiểm tra session và điều hướng login.
4. Lazy load page và error boundary.
5. Backend vẫn xác minh quyền cho mỗi request.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Route /catalog bị comment nhưng EventDetailPage có navigate('/catalog'); fallback đưa người dùng về home; frontend guard không thay thế server auth.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/main.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Route `/catalog` đã mount tại `App.tsx`; back/refresh/deep link có test. Public catalog đã có paging/search server-side; public media image policy và sanitizer cũng đã có code/test. Hold/checkout và runtime/staging smoke vẫn là open gate.

<a id="FRONTEND-002"></a>
## FRONTEND-002 — Trang chủ và phân nhóm sự kiện

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ IMPLEMENTED; CHỜ RUNTIME/STAGING ACCEPTANCE |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [HomePage.tsx](F:/Learn/ticketing-platform/production/frontend/src/home/HomePage.tsx:41) — `HomePage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `HomePage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải danh mục public.
2. Chia nhóm danh mục/thời gian.
3. Áp tìm kiếm UI.
4. Render card và điều hướng event ID thật.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Home chỉ render public catalog API; mock marketing không được mount vào dữ liệu event.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/home/HomePage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Production chỉ hiển thị dữ liệu API; empty/error có trạng thái riêng; retry API không tạo card trùng. Bằng chứng: `HomePage.test.tsx`, frontend build/test pass local ngày 2026-09-19. Chưa có runtime/staging evidence.

<a id="FRONTEND-003"></a>
## FRONTEND-003 — Tìm kiếm và lọc danh mục

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ IMPLEMENTED; CHỜ RUNTIME/STAGING ACCEPTANCE |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [CatalogPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/catalog/CatalogPage.tsx:19) — `CatalogPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `CatalogPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhập query/danh mục/thời gian.
2. Gọi danh mục public và áp lọc phù hợp.
3. Hiển thị kết quả hoặc trạng thái rỗng.
4. Mở event tương ứng.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- `GET /api/catalog/events` nhận `q`, `category`, `from`, `to`, `page`, `pageSize`; filter/count/page chạy server-side trước khi materialize, `pageSize` tối đa 100. FE giữ cùng contract trong URL.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/catalog/CatalogPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Contract hiện tại: `q`/`category` là chuỗi lọc, `from`/`to` là ngày UTC (to inclusive theo ngày), `page >= 1`, `1 <= pageSize <= 100`. Response là `PagedResult<PublicEventDto>` gồm `items`, `totalCount`, `pageNumber`, `pageSize`, `totalPages`, `hasNext`, `hasPrevious`. Bằng chứng: `PublicEventSearchTests` và `CatalogPage.test.tsx` pass.

<a id="FRONTEND-004"></a>
## FRONTEND-004 — Chi tiết sự kiện và rich text

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | ĐÃ IMPLEMENTED; CHỜ RUNTIME/STAGING ACCEPTANCE |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [EventDetailPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/catalog/EventDetailPage.tsx:33) — `EventDetailPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `EventDetailPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải event public theo ID.
2. Tải venue/map/media best-effort.
3. Render mô tả đã làm sạch và lịch show.
4. Chọn show để cập nhật ticket types.
5. Hiển thị lỗi404 riêng event không public.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- FE dùng `SafeDescription` để dựng React nodes từ allowlist, không dùng `dangerouslySetInnerHTML`. Backend sanitize ở `Event.Create` và `UpdateDetails`: allowlist tag/attribute, chỉ cho scheme `http`, `https`, `mailto`; payload XSS bị loại trước persistence. Public media chỉ cho anonymous với ảnh `Ready` thuộc `Catalog`, `Visibility=Public`, và event đang Published/Completed.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/catalog/EventDetailPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Sanitizer evidence hiện có: `EventSanitizerTests` kiểm tra Create, UpdateDetails và persistence/public DTO; `SafeDescription` kiểm tra allowlist phía FE. Open gate: cần API/integration test qua HTTP và migration/cleanup cho dữ liệu description cũ nếu môi trường có dữ liệu trước sanitizer. Runtime smoke cần chứng minh anonymous media download qua reverse proxy.

<a id="FRONTEND-005"></a>
## FRONTEND-005 — Tạo sự kiện qua wizard

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [CreateEventPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.tsx:265) — `saveEvent (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `saveEvent (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate từng bước và upload banner.
2. Tạo/cập nhật venue.
3. Tạo event nháp.
4. Lưu từng show và ticket type.
5. Nếu submit gọi submit event.
6. Giữ ID đã tạo để retry phần lỗi, hiển thị trạng thái thực.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chuỗi request không atomic; sau lưu nháp event mới không chuyển sang editingEventId, retry có nguy cơ tạo event/show trùng.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/createEvent/CreateEventPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ created event ID ngay sau create thành công; checkpoint IDs show/ticket; chỉ retry phần chưa hoàn tất. Server cung cấp idempotency hoặc draft upsert; test lỗi ở show thứ2 và nhấn lưu2lần.

<a id="FRONTEND-006"></a>
## FRONTEND-006 — Sửa lịch và hạng vé trong wizard

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [CreateEventPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.tsx:265) — `saveEvent (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `saveEvent (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nạp event owner gồm show/ticket IDs.
2. Theo dõi trường lịch và hạng vé thay đổi.
3. Gửi API update từng thực thể draft.
4. Nhận DTO sau lưu và render lại.
5. Báo cụ thể phần lỗi.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- if(!editingEventId) bao toàn bộ createShow/createTicketType; khi edit dữ liệu show/ticket trên form không được persist.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/createEvent/CreateEventPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm API update show/ticket draft cho các field cho phép; hoặc khóa trường chưa hỗ trợ để không báo đã lưu sai. Dùng ID stable và expectedVersion, reject update published.

<a id="FRONTEND-007"></a>
## FRONTEND-007 — Danh sách sự kiện của organizer

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MyEventsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/organizer/MyEventsPage.tsx:36) — `MyEventsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `MyEventsPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc session và quyền read.own.
2. Tải events/mine.
3. Hiển thị status và actions phù hợp.
4. Chọn edit/map/submit/cancel.
5. Refresh dữ liệu sau action.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có UI/API thật nhưng trạng thái pending review chưa có admin review hoàn chỉnh.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/organizer/MyEventsPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test event tenant khác không xuất hiện; action lỗi giữ card và thông báo reason; tránh hiển thị Published trước response server.

<a id="FRONTEND-008"></a>
## FRONTEND-008 — Vẽ polygon và chỉnh khu vực

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:621) — `handleStageClick (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `handleStageClick (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Organizer mở event có venue.
2. Chọn Draw và đặt tối thiểu3đỉnh.
3. Enter hoàn tất/Escape hủy.
4. Kéo anchor để sửa; select/pan không làm đổi polygon ngoài ý muốn.
5. Đánh dirty và lưu request sections.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Editor có draw/select/pan; backend ownership/version vẫn thiếu, preview không chứng minh bán vé.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/MapEditorPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test canvas scale/zoom khi đặt đỉnh, polygon invalid, keyboard và beforeunload; giữ giới hạn100sections và200rows/seats; không cho save published map sau bổ sung server guard.

<a id="FRONTEND-009"></a>
## FRONTEND-009 — Chỉnh hàng và layout ghế

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:1196) — `ZoneFormCard (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `ZoneFormCard (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhập nhãn hàng/số ghế.
2. Sinh hoặc dùng danh sách seats chi tiết.
3. Toggle IsActive và tọa độ ghế thêm tay.
4. Tính capacity bằng ghế active.
5. Lưu stable IDs/SeatNumber.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có detailed seats; preview panel dựng row seatCount và có thể không phản ánh đủ tọa độ/disabled seats như dữ liệu thật.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/MapEditorPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đồng nhất preview DTO với editorZoneToRequest thay tạo bản rút gọn; test reload giữ đúng seat IDs,tọa độ và IsActive; nhãn hàng không trùng.

<a id="FRONTEND-010"></a>
## FRONTEND-010 — Upload và xoay ảnh nền map

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:454) — `handleBgFile (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `handleBgFile (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Chọn file ảnh.
2. Upload Media.
3. Lưu URL tương đối theo asset.
4. Xoay ảnh90độ cùng transform tọa độ polygon.
5. Save rotation và reload viewer.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Code có rotation và media API; bảo vệ upload/asset và version map chưa đủ.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/MapEditorPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Kiểm thử4lần xoay trở về tọa độ gốc, ảnh thiếu/404 và restart storage; chỉ accept media Ready thuộc actor hoặc public.

<a id="FRONTEND-011"></a>
## FRONTEND-011 — Lưu map và liên kết hạng vé

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:487) — `saveMap (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `saveMap (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Validate tổng capacity.
2. Lưu map.
3. Gửi thay đổi ticketType section.
4. Reload IDs server.
5. Chỉ xóa dirty của phần lưu thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- pendingRelinksRef.clear và setDirty(false) chạy dù có relinkFailures; mất yêu cầu retry liên kết lỗi.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/MapEditorPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chỉ bỏ key relink thành công; giữ phần lỗi và dirty=true; dùng saved result để map section mới trước relink; validate server cùng show/venue, không chỉ FE.

<a id="FRONTEND-012"></a>
## FRONTEND-012 — Nhập và xuất JSON map

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:559) — `exportJson (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `exportJson (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Export phiên bản schema và hình học hiện tại.
2. Người dùng import file.
3. Validate version, số lượng, kiểu dữ liệu và tọa độ.
4. Preview thay đổi rồi cập nhật draft state.
5. Save qua API bình thường.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có import/export local; chưa có map version publication; nhập JSON không thay thế validate backend.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/MapEditorPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Version schema rõ ràng; reject unknown version, file quá lớn và ID ngoại venue; không tự publish sau import; test round-trip detailed seats/rotation.

<a id="FRONTEND-013"></a>
## FRONTEND-013 — Viewer sơ đồ và chọn khu vực

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [VenueSeatingMapView.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/VenueSeatingMapView.tsx:21) — `VenueSeatingMapView (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `VenueSeatingMapView (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Render map venue.
2. Zoom/pan và legend text.
3. Chọn section để highlight hạng vé tương ứng.
4. Hiển thị capacity/giá từ Catalog.
5. Giữ chọn UI tách khỏi trạng thái Held server.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Viewer chỉ chọn khu vực; chưa có public hold/checkout nên không tạo đặt vé thật.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/map/VenueSeatingMapView.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Thêm seat/GA selection với inventory IDs đúng show, snapshot và hold API sau khi Booking sẵn sàng; disable buy với lý do rõ khi capability chưa bật.

<a id="FRONTEND-014"></a>
## FRONTEND-014 — Đồng bộ availability và reconnect

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [availabilityRealtime.ts](F:/Learn/ticketing-platform/production/frontend/src/shared/realtime/availabilityRealtime.ts:151) — `AvailabilitySignalRClient (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `AvailabilitySignalRClient (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tải snapshot.
2. Subscribe show.
3. Áp batch có version mới cho mỗi target.
4. Gap/malformed/reconnect tải snapshot lại.
5. Đổi show không áp event cũ.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Client có SignalR/SSE fallback; chưa thấy wiring client vào EventDetailPage/VenueSeatingMapView; chuỗi snapshot trước subscribe có cửa sổ bỏ lỡ.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/shared/realtime/availabilityRealtime.ts`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Mount client theo selectedShow; subscribe rồi lấy snapshot với buffer updates/reconcile hoặc snapshot lần2 sau join; test gap trong lúc load và reconnect sang instance khác.

<a id="FRONTEND-015"></a>
## FRONTEND-015 — Đăng nhập và phiên BFF trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [auth.tsx](F:/Learn/ticketing-platform/production/frontend/src/shared/auth.tsx:53) — `AuthProvider (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `AuthProvider (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Lấy session cùng credentials.
2. Guest chỉ xem phần public.
3. Login chuyển BFF/OIDC.
4. Callback reload session và permissions.
5. Logout POST cùng CSRF và xóa state UI.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có auth provider; chưa có runtime checkpoint của multi-tab logout và token rotation trong audit.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/shared/auth.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test user locked/banned, expiry, callback fail và two-tab logout; không lưu access/refresh token vào localStorage; giữ UI permission chỉ là hiển thị.

<a id="FRONTEND-016"></a>
## FRONTEND-016 — Quản trị tài khoản

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [UsersPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/users/UsersPage.tsx:37) — `UsersPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `UsersPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/users/UsersPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-017"></a>
## FRONTEND-017 — Quản trị vai trò

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [RolesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/roles/RolesPage.tsx:29) — `RolesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `RolesPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/roles/RolesPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-018"></a>
## FRONTEND-018 — Quản trị quyền

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [PermissionsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/permissions/PermissionsPage.tsx:18) — `PermissionsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `PermissionsPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/permissions/PermissionsPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-019"></a>
## FRONTEND-019 — Quản trị quyền thành viên tổ chức

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [OrgMembersPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/orgs/OrgMembersPage.tsx:7) — `OrgMembersPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `OrgMembersPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/orgs/OrgMembersPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-020"></a>
## FRONTEND-020 — Tra cứu audit trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [AuditLogsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/audit/AuditLogsPage.tsx:32) — `AuditLogsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `AuditLogsPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/audit/AuditLogsPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-021"></a>
## FRONTEND-021 — Quản lý thông báo trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [NotificationsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/NotificationsPage.tsx:25) — `NotificationsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `NotificationsPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/notification/NotificationsPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-022"></a>
## FRONTEND-022 — Quản lý template trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [TemplatesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/TemplatesPage.tsx:12) — `TemplatesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `TemplatesPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/notification/TemplatesPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-023"></a>
## FRONTEND-023 — Cấu hình nhận thông báo trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [PreferencesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/PreferencesPage.tsx:18) — `PreferencesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `PreferencesPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/notification/PreferencesPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-024"></a>
## FRONTEND-024 — Quản lý thiết bị trên SPA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [DeviceTokensPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/DeviceTokensPage.tsx:11) — `DeviceTokensPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `DeviceTokensPage (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/admin/notification/DeviceTokensPage.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ endpoint mapping theo phụ lục API; test403,404,409 và phiên hết hạn; không hiển thị success trước response; trường concurrency token giữ nguyên từ DTO.

<a id="FRONTEND-025"></a>
## FRONTEND-025 — Dashboard doanh thu và báo cáo organizer

### Ví dụ contract tĩnh

Request GET /api/organizer/events/{id}/report: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | GET /api/organizer/events/{id}/report |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [index.tsx](F:/Learn/ticketing-platform/production/frontend/src/views/admin/default/index.tsx:1) — `Task<OrganizerReport> GetOrganizerReportAsync(Guid eventId, DateTime fromUtc, DateTime toUtc, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<OrganizerReport> GetOrganizerReportAsync(Guid eventId, DateTime fromUtc, DateTime toUtc, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

eventId UUID; from/to UTC bắt buộc, from<to, tối đa366ngày.

### Response

200 {grossAmountMinor,currency:'VND',paidOrders,soldTickets,checkedIn,asOf};403/404.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực tenant/event scope.
2. Query orders Paid và checkins đã commit.
3. Tổng gross=sum AmountMinor của Paid theo cửa sổ UTC.
4. Hiển thị count/status/currency và asOf.
5. Export CSV có quyền riêng và audit.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Dashboard theme/charts dùng dữ liệu mẫu; chưa có reporting API từ orders/payment/checkin.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/views/admin/default/index.tsx`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo GET /api/organizer/events/{id}/report và /orders/export; report chỉ doanh thu gross chưa đối soát payout; CSV escape công thức bắt đầu =,+,-,@; masking email/phone theo permission.

<a id="FRONTEND-026"></a>
## FRONTEND-026 — Trang theme mẫu và template nguồn

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [routes.ts](F:/Learn/ticketing-platform/production/frontend/src/routes.ts:1) — `routes (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `routes (hàm/component TypeScript; xem nguồn)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Định tuyến trang dashboard/data-tables/marketplace/profile/rtl/theme-lab.
2. Render các component theme.
3. Tách dữ liệu mẫu khỏi các màn hình nghiệp vụ.
4. Không dùng số mẫu làm báo cáo vận hành.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Một số route admin trong `src/views` vẫn dùng sample data; không được xem là báo cáo vận hành thật.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/frontend/src/routes.ts`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Ẩn route demo trên production build hoặc gắn nhãn rõ dữ liệu mẫu; inventory UI phải phân biệt dashboard demo và reporting thật; không cần refactor template không được bundle.

## Phụ lục schema DTO/model

Không nhận diện DTO C# trực tiếp cho nhóm này; contract đề xuất nằm ở từng chức năng.
