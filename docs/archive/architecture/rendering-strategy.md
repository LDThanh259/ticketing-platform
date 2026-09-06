# Chiến lược frontend: SPA-first và SSR cho xác thực

**Trạng thái:** Recommended  
**Phạm vi:** Customer Web, Map Editor, Organizer Portal và Admin Portal  
**Cập nhật:** 2026-08-13

## 1. Quyết định

Frontend production được xây dựng theo hướng **Single-Page Application (SPA)**. ASP.NET Core hoạt động chủ yếu như API backend và chỉ giữ server-rendered endpoints/pages cho luồng xác thực khi cần.

- SPA chịu trách nhiệm routing phía client, layout, navigation và state giao diện.
- Các phân hệ Customer, Organizer và Admin có thể nằm trong một monorepo nhưng phải có ranh giới module và quyền truy cập rõ ràng.
- Map Editor, seat map, checkout, dashboard và ticket wallet đều là route/view của SPA.
- Authentication endpoints, callback từ Identity Provider, logout và các trang lỗi xác thực có thể do server render.
- Server luôn là nguồn dữ liệu có thẩm quyền đối với identity, permission, giá, inventory, hold, order và payment status.

Quyết định này dành cho kiến trúc mục tiêu. Code ASP.NET Core MVC/Razor hiện tại chỉ là PoC và không được dùng làm ràng buộc cho việc lựa chọn frontend production.

## 2. Lý do chọn SPA

- Map Editor và seat map có state tương tác phức tạp: zoom, pan, selection, polygon, seat state, countdown và realtime events.
- Checkout, ticket wallet và dashboard cần chia sẻ navigation, session context, notification và client-side data cache.
- Organizer/Admin có nhiều bảng, filter, biểu đồ, wizard và thao tác liên tục; SPA tạo trải nghiệm nhất quán hơn so với tải lại từng trang.
- Một frontend architecture thống nhất giúp tái sử dụng design system, API client, error handling, authorization guard và observability.
- Frontend có thể build, kiểm thử và triển khai độc lập với backend API.

## 3. Phạm vi SSR được giữ lại

SSR không phải cơ chế render chính của ứng dụng. Chỉ giữ cho các luồng xác thực hoặc tích hợp bắt buộc chạy qua server:

- Login page nếu hệ thống tự cung cấp giao diện đăng nhập.
- OAuth/OIDC authorization request và callback.
- Logout, access denied, account locked và authentication error.
- Email confirmation, reset password hoặc MFA challenge nếu identity system yêu cầu server-managed flow.

Sau khi xác thực thành công, server điều hướng người dùng trở lại SPA. Không đưa business UI như seat map, checkout hoặc dashboard vào các Razor View xác thực.

## 4. Ma trận render theo màn hình

| Màn hình | Cách render | Ghi chú |
|---|---|---|
| Landing, danh mục, tìm kiếm | SPA/CSR | Dùng CDN, API caching, metadata service hoặc prerender tĩnh nếu cần SEO |
| Chi tiết sự kiện | SPA/CSR | Client tải event snapshot; inventory động lấy riêng và không cache công khai |
| Customer seat map | SPA/CSR | Canvas, zoom/pan, selection và realtime chạy phía client |
| Map Editor | SPA/CSR | Module tương tác độc lập, có autosave/versioning |
| Cart/Checkout | SPA/CSR | Server tính lại giá, kiểm tra hold và quyết định kết quả |
| Payment return/status | SPA route | SPA gọi server để xác minh; không tin dữ liệu callback trên URL |
| Tài khoản/Vé của tôi | SPA/CSR | Dữ liệu theo user; QR động là component riêng |
| Organizer/Admin | SPA/CSR | Route guards chỉ phục vụ UX; API vẫn bắt buộc kiểm tra quyền |
| Check-in scanner web | SPA/PWA | Hỗ trợ camera, offline storage và background sync |
| Login/OIDC callback/MFA | Server/SSR | Ngoại lệ dành cho authentication flow |

## 5. SEO và khả năng chia sẻ liên kết

SPA cần giải quyết SEO như một yêu cầu độc lập, không chuyển toàn bộ ứng dụng về SSR:

- Public event pages phải có URL ổn định và canonical URL.
- Cung cấp sitemap, structured data và metadata cho social preview.
- Có thể prerender/static-generate landing và event detail tại build time hoặc qua dịch vụ prerender/cache khi yêu cầu SEO được xác nhận.
- Bot/social crawler không được nhận dữ liệu inventory, order hoặc dữ liệu cá nhân.
- Đo lường khả năng index thực tế trước khi bổ sung cơ chế render phức tạp hơn.

Nếu SEO trở thành yêu cầu kinh doanh trọng yếu và prerender không đáp ứng, có thể bổ sung SSR cho **public marketing/event routes** như một ngoại lệ sau ADR riêng; điều này không thay đổi SPA cho phần ứng dụng giao dịch.

## 6. Ranh giới trách nhiệm

### SPA quản lý

- Client routing, layout, navigation và presentation state.
- Viewport, zoom, pan, selection và bản nháp polygon.
- Form state, loading/error state, countdown hiển thị và optimistic feedback có thể hoàn tác.
- Data cache ngắn hạn, reconnect và đồng bộ realtime.

### Server quản lý và xác nhận

- Authentication, session/token lifecycle, permission và tenant scope.
- Giá cuối cùng, phí, discount và tổng tiền.
- Inventory, hold, order, payment và ticket state chính thức.
- Idempotency, concurrency control, audit log và chống gian lận.

Client state không bao giờ là bằng chứng cho việc giữ ghế, thanh toán thành công hoặc sở hữu vé.

## 7. Kiến trúc triển khai đề xuất

- SPA được build thành static assets và phân phối qua CDN/edge.
- Backend cung cấp versioned HTTP APIs và realtime channel (SSE hoặc WebSocket theo ADR riêng).
- Authentication ưu tiên Authorization Code Flow with PKCE hoặc Backend-for-Frontend/session cookie tùy threat model.
- Không lưu access token dài hạn trong `localStorage`; lựa chọn token storage phải được threat-model trước khi triển khai.
- API client thống nhất xử lý correlation ID, retry có giới hạn, cancellation, error contract và idempotency key.
- Tách bundle theo route/module; Map Editor, scanner và admin analytics không nằm trong initial bundle của customer landing page.

## 8. Cấu trúc frontend logic

Có thể tổ chức theo domain:

```text
src/
  app/                 # bootstrap, routing, providers
  auth/                # session, guards, callback integration
  customer/            # discovery, event, seat map, checkout, tickets
  organizer/           # event setup, map editor, sales operations
  admin/               # moderation, finance, risk, system operations
  shared/              # design system, API client, telemetry
```

Không bắt buộc chọn framework trong tài liệu này. React, Vue hoặc Angular phải được đánh giá bằng ADR dựa trên năng lực đội ngũ, ecosystem, accessibility, testing và bundle/runtime cost.

## 9. Quan hệ với các PoC hiện tại

`project_plan.md` và `preview_booking_plan.md` chỉ chứng minh khả năng dùng Konva.js và mô phỏng booking. Khi xây production:

- Có thể tái sử dụng thuật toán hình học hoặc schema đã được kiểm chứng.
- Không mặc định tái sử dụng Razor View, global JavaScript state hoặc file JSON persistence.
- Cần tách `map-definition`, `inventory`, `booking` và `payment` thành các API/domain contract độc lập.
- Việc migration từ PoC sang SPA là một implementation plan riêng, không phải mục tiêu của hai PoC.

## 10. Tiêu chí xem xét lại

Quyết định SPA-first được xem xét lại khi dữ liệu đo lường cho thấy:

- SEO của public routes không đạt mục tiêu dù đã prerender/static generation.
- Initial load hoặc Core Web Vitals không đạt ngân sách hiệu năng sau code splitting và CDN caching.
- Chi phí client state/routing lớn hơn lợi ích triển khai độc lập.
- Security review yêu cầu chuyển một luồng nhạy cảm cụ thể sang server-managed UI.

Mọi thay đổi phạm vi SSR cần ADR riêng và không nên dựa trên cấu trúc của code demo.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
