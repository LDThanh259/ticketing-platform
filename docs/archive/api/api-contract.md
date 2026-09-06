# Quy ước API và contract MVP

**Trạng thái:** Draft contract baseline  
**Canonical machine-readable contract:** [`../../api/openapi.yaml`](../../api/openapi.yaml)  
**Cập nhật:** 2026-08-13

## 1. Nguyên tắc

- API version theo path `/api/v1` trong MVP.
- JSON dùng `camelCase`, UTF-8, timestamp RFC 3339 UTC.
- ID là opaque string/UUID; client không suy luận cấu trúc.
- Tiền dùng `{ amountMinor, currency }`, không dùng float.
- Protected API yêu cầu JWT Bearer access token. Nếu browser đi qua BFF/cookie, state-changing request đồng thời yêu cầu CSRF; idempotency áp dụng khi quy định.
- Error dùng một envelope thống nhất, không trả stack trace.
- API command trả state đã commit; event realtime chỉ là thông báo bổ sung.

## 2. Headers

| Header | Hướng | Yêu cầu |
|---|---|---|
| `X-Correlation-Id` | Request/response | Client có thể gửi; server validate hoặc tạo mới |
| `Idempotency-Key` | Request | Bắt buộc với create hold/order/payment/refund |
| `If-Match` | Request | Update resource có optimistic concurrency |
| `ETag` | Response | Map/event revision và resource hỗ trợ version |
| `X-CSRF-Token` | Request | State-changing same-origin BFF calls |
| `Retry-After` | Response | `429`, `503` hoặc operation đang xử lý |

## 3. Error envelope

```json
{
  "type": "https://docs.example.com/errors/inventory-unavailable",
  "title": "Inventory is no longer available",
  "status": 409,
  "code": "INVENTORY_UNAVAILABLE",
  "detail": "One or more selected seats cannot be held.",
  "correlationId": "01J...",
  "errors": [
    { "field": "inventoryUnitIds[1]", "code": "NOT_AVAILABLE" }
  ]
}
```

`detail` an toàn cho người dùng; log nội bộ giữ diagnostic riêng.

## 4. Pagination và filtering

- Cursor pagination: `?limit=50&cursor=opaque`.
- Response: `items`, `nextCursor`, `hasMore`.
- `limit` mặc định 20, tối đa 100 trừ export endpoint.
- Sort chỉ theo allowlist, ví dụ `sort=startsAt` hoặc `sort=-createdAt`.
- Filter sai trả `400 VALIDATION_ERROR`, không bỏ qua âm thầm.

## 5. Endpoint groups

### 5.1. Session

- `GET /api/v1/session`: trả user, memberships, auth strength và CSRF bootstrap.
- `POST /auth/login`, `GET /auth/callback`, `POST /auth/logout`: server-managed identity flow.

### 5.2. Public catalog

- `GET /api/v1/events`
- `GET /api/v1/events/{eventId}`
- `GET /api/v1/events/{eventId}/shows`
- `GET /api/v1/shows/{showId}/offerings`
- `GET /api/v1/shows/{showId}/map`
- `GET /api/v1/shows/{showId}/availability`

Public event/map response là published revision; draft dùng organizer endpoints và authorization riêng.

### 5.3. Booking

- `POST /api/v1/holds`
- `GET /api/v1/holds/{holdId}`
- `DELETE /api/v1/holds/{holdId}`
- `POST /api/v1/orders`
- `GET /api/v1/orders/{orderId}`
- `POST /api/v1/orders/{orderId}/payment-attempts`

Create hold/order/payment yêu cầu `Idempotency-Key`. `DELETE hold` idempotent theo resource state.

### 5.4. Customer ticket wallet

- `GET /api/v1/me/orders`
- `GET /api/v1/me/tickets`
- `GET /api/v1/me/tickets/{ticketId}`

Không nhận `customerId` từ client cho `/me` endpoints.

### 5.5. Organizer

- CRUD draft event/show/map versions.
- Publish/submit-review là command endpoint, không update status tùy ý.
- Inventory/pricing updates dùng version và audit.
- Order/export endpoints scoped theo organization/event.

### 5.6. Admission

- `POST /api/v1/check-ins`
- `GET /api/v1/events/{eventId}/check-in-summary`
- `POST /api/v1/check-ins/{checkInId}/undo` với step-up/permission.

### 5.7. Provider webhook

- `POST /webhooks/payments/{provider}`.
- Không dùng BFF auth/CSRF; dùng provider signature, timestamp, IP/network controls khi khả dụng.
- Raw body phải được giữ nguyên cho signature verification.

## 6. Booking request semantics

### Create hold

Reserved:

```json
{
  "showId": "show_123",
  "selection": {
    "mode": "reservedSeating",
    "inventoryUnitIds": ["unit_A1", "unit_A2"]
  }
}
```

GA:

```json
{
  "showId": "show_123",
  "selection": {
    "mode": "generalAdmission",
    "items": [{ "ticketTypeId": "tt_standard", "quantity": 2 }]
  }
}
```

Success `201`; conflict `409 INVENTORY_UNAVAILABLE`; retry cùng key trả cùng hold.

### Create order

```json
{
  "holdId": "hold_123",
  "buyer": {
    "fullName": "Nguyen Van A",
    "email": "a@example.com",
    "phone": "+84901234567"
  },
  "termsVersion": "2026-08-01"
}
```

Server không nhận total đáng tin từ client; response chứa price snapshot chính thức.

## 7. Status codes

- `200`: read/update/idempotent replay thành công.
- `201`: resource vừa tạo.
- `202`: command đã durable accept nhưng xử lý bất đồng bộ.
- `204`: release/logout không cần body.
- `400`: syntax/validation.
- `401`: session không hợp lệ.
- `403`: thiếu quyền.
- `404`: không tồn tại hoặc bị che vì tenant scope.
- `409`: state/concurrency/idempotency conflict.
- `412`: `If-Match` không khớp.
- `422`: semantic rule không thỏa khi không phải concurrency conflict.
- `429`: rate limit.
- `503`: dependency tạm thời không sẵn sàng.

## 8. Realtime contract

Event envelope:

```json
{
  "eventId": "evtmsg_123",
  "type": "inventory.changed.v1",
  "resourceId": "show_123",
  "resourceVersion": 981,
  "occurredAt": "2026-08-13T10:30:00Z",
  "data": { "changedUnitIds": ["unit_A1"] }
}
```

Client phát hiện gap/version cũ phải refetch availability snapshot. Không gửi PII qua public realtime channel.

## 9. Compatibility

- Chỉ thêm optional field là backward-compatible.
- Không đổi nghĩa enum hiện có; client phải chịu được enum mới bằng fallback.
- Breaking change cần version mới hoặc transition window.
- OpenAPI diff chạy trong CI.
- Consumer contract tests cho SPA, payment adapter và scanner.

## 10. Security và privacy

- Field-level allowlist cho response theo role.
- Mask email/phone trên organizer list trừ permission phù hợp.
- Không đưa provider secrets, QR signing secrets hoặc raw webhook vào response.
- Rate limit theo IP + session/account + resource cho hold/check-in.
- Upload dùng endpoint riêng với size/type scan và signed asset reference.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
