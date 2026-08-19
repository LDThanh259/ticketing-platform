# Bộ tài liệu nền tảng bán vé sự kiện

## 1. Mục đích

Thư mục này mô tả **nền tảng bán vé sự kiện tổng thể** và các thử nghiệm kỹ thuật (Proof of Concept - PoC) dùng để kiểm chứng một số giả thuyết triển khai.

Hai tài liệu `project_plan.md` và `preview_booking_plan.md` **không phải kế hoạch tổng thể của sản phẩm**. Chúng chỉ mô tả hai chức năng demo trên ứng dụng ASP.NET Core MVC hiện có.

## 2. Bản đồ tài liệu

| Nhóm | Tài liệu | Vai trò |
|---|---|---|
| Sản phẩm | [`use_case.md`](use_case.md) | Phạm vi nghiệp vụ mục tiêu của nền tảng bán vé |
| Kiến trúc | [`architecture/specs.md`](architecture/specs.md) | Kiến trúc mục tiêu và các thử nghiệm kỹ thuật cần tiếp tục xác minh |
| Kiến trúc | [`architecture/rendering-strategy.md`](architecture/rendering-strategy.md) | Quyết định SPA-first và phạm vi SSR dành cho xác thực |
| PoC 01 | [`project_plan.md`](project_plan.md) | Demo tạo, chỉnh sửa và lưu sơ đồ khu vực bằng Konva.js + JSON |
| PoC 02 | [`preview_booking_plan.md`](preview_booking_plan.md) | Demo xem trước sơ đồ và mô phỏng thao tác đặt vé |

### 2.1. Tài liệu định nghĩa sản phẩm và domain

| Tài liệu | Nội dung |
|---|---|
| [`product/mvp-scope.md`](product/mvp-scope.md) | Phạm vi MVP, ngoài phạm vi, business rules và acceptance criteria |
| [`product/decision-backlog.md`](product/decision-backlog.md) | Các quyết định đã chốt, quyết định mở và mặc định an toàn |
| [`domain/domain-model.md`](domain/domain-model.md) | Bounded contexts, aggregates, state machines và domain events |
| [`requirements/non-functional.md`](requirements/non-functional.md) | Capacity, latency, SLO, DR, security và performance budgets |

### 2.2. Kiến trúc và dữ liệu

| Tài liệu | Nội dung |
|---|---|
| [`architecture/rendering-strategy.md`](architecture/rendering-strategy.md) | SPA-first, SSR giới hạn cho authentication |
| [`architecture/frontend-architecture.md`](architecture/frontend-architecture.md) | Module, state, routing, realtime, performance và testing của SPA |
| [`architecture/backend-modular-monolith.md`](architecture/backend-modular-monolith.md) | Backend modular monolith theo DDD/Clean Architecture và lộ trình tách microservice |
| [`architecture/technology-stack.md`](architecture/technology-stack.md) | PostgreSQL, ASP.NET Core/.NET 9, React/TypeScript, Keycloak/JWT và VNPAY |
| [`architecture/booking-consistency.md`](architecture/booking-consistency.md) | Transaction, idempotency, expiry, outbox và chống overbooking |
| [`data/data-model.md`](data/data-model.md) | Logical schema, constraints, indexing, PII và migration |
| [`architecture/specs.md`](architecture/specs.md) | Các thiết kế kỹ thuật thăm dò cho map, realtime, QR và surge |

### 2.3. API, security và vận hành

| Tài liệu | Nội dung |
|---|---|
| [`api/api-contract.md`](api/api-contract.md) | Quy ước API, error, pagination và booking semantics |
| [`api/openapi.yaml`](api/openapi.yaml) | Contract machine-readable ban đầu |
| [`security/authentication-authorization.md`](security/authentication-authorization.md) | BFF session, CSRF, RBAC + resource scope và MFA |
| [`security/threat-model.md`](security/threat-model.md) | STRIDE, abuse cases và security controls |
| [`testing/test-strategy.md`](testing/test-strategy.md) | Test pyramid, concurrency, chaos, performance và release gates |
| [`operations/observability.md`](operations/observability.md) | Metrics, logs, traces, SLO alerts và incident process |
| [`operations/deployment.md`](operations/deployment.md) | CI/CD, canary, migration, rollback và DR |
| [`adr/README.md`](adr/README.md) | Danh sách Architecture Decision Records |
| [`planning/README.md`](planning/README.md) | Roadmap, sprint một tuần, Definition of Ready/Done và dependency map |

## 3. Phân lớp phạm vi

### 3.1. Kiến trúc sản phẩm mục tiêu

Bao gồm discovery, sự kiện, seat map, inventory, giữ chỗ, checkout, thanh toán, phát hành vé, check-in, organizer portal và admin portal. Đây là phạm vi trong `use_case.md` và `architecture/specs.md`.

### 3.2. PoC khả thi

PoC hiện tại chỉ trả lời các câu hỏi:

- Có thể dùng Konva.js để vẽ, sửa và render zone trên ảnh nền hay không?
- Có thể chuyển cùng một dữ liệu bản đồ giữa chế độ editor và customer preview hay không?
- Có thể mô phỏng luồng chọn zone, nhập số lượng và nhận kết quả đặt vé hay không?

PoC **không chứng minh** khả năng chống overbooking, thanh toán thật, bảo mật, realtime, HA hoặc tải cao. File JSON và API `BookTicket` hiện tại không được xem là thiết kế production.

## 4. Nguyên tắc đọc tài liệu

- Nội dung gắn nhãn **Target Architecture** là định hướng, chưa mặc nhiên là quyết định triển khai.
- Nội dung gắn nhãn **PoC** chỉ dùng để kiểm chứng kỹ thuật trong phạm vi hẹp.
- Các lựa chọn lớn như Redis, message queue, microservices, SSE hoặc QR động phải được xác nhận bằng ADR, benchmark và yêu cầu tải thực tế trước khi triển khai production.
- Trạng thái inventory, giá và kết quả thanh toán luôn do server quyết định; UI phía client chỉ hiển thị và gửi ý định của người dùng.

## 5. Thứ tự đọc khuyến nghị

1. `product/mvp-scope.md` để hiểu phạm vi sẽ thực hiện trước.
2. `domain/domain-model.md` để thống nhất thuật ngữ và state machine.
3. `security/authentication-authorization.md` và `architecture/booking-consistency.md` để hiểu trust/transaction boundaries.
4. `api/api-contract.md`, `api/openapi.yaml` và `data/data-model.md` để triển khai contract/schema.
5. `architecture/rendering-strategy.md` và `architecture/frontend-architecture.md` để triển khai SPA.
6. `requirements/non-functional.md`, testing, security và operations để xác định release gates.
7. `architecture/specs.md` và hai tài liệu PoC chỉ để tham khảo các thử nghiệm/giả thuyết kỹ thuật.

## 6. Thứ tự ưu tiên khi có xung đột

1. ADR trạng thái `Accepted`.
2. MVP scope và domain invariants.
3. Security/authentication và booking consistency.
4. API/data contracts.
5. Tài liệu kiến trúc draft.
6. `architecture/specs.md` exploratory.
7. PoC plans và code demo.

Mọi xung đột ảnh hưởng tiền, inventory, identity hoặc quyền phải dừng triển khai và tạo/cập nhật ADR; không tự chọn theo tài liệu cũ hơn.
