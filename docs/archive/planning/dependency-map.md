# Dependency map

## 1. Capability flow

```mermaid
flowchart LR
  A["Sprint 00: Decisions & spikes"] --> B["Sprint 01: Foundation"]
  B --> C["Sprint 02: Catalog & publish"]
  C --> D["Sprint 03: GA booking"]
  D --> E["Sprint 04: VNPAY"]
  E --> F["Sprint 05: Ticket & check-in"]
  B --> G["Sprint 06: Reserved inventory"]
  C --> G
  G --> H["Sprint 07: Map Editor"]
  F --> I["Sprint 08: Pilot hardening"]
  H --> I
```

## 2. Decision dependencies

| Work | Phụ thuộc bắt buộc |
|---|---|
| Production scaffold | React/TypeScript ADR, PostgreSQL ADR, ASP.NET Core module layout |
| JWT/BFF session | Keycloak realm/client, issuer/audience, cookie/domain topology, CSRF design |
| GA hold | Physical schema, locking benchmark, idempotency contract |
| VNPAY | Merchant sandbox, signing/IPN contract, late-success/refund workflow |
| Ticket issuance | OrderPaid event/outbox, signing key management |
| Check-in | Ticket token contract, authorization/device scope |
| Reserved seating | Stable map/seat identity, inventory unit schema, concurrency tests |
| Map publish | Schema versioning, immutable map version, asset upload security |
| Pilot | Capacity profile, load results, threat mitigations, runbooks, restore drill |

## 3. External dependencies

- Keycloak realm/client và optional Google OAuth client.
- VNPAY sandbox/merchant credentials và IPN endpoint registration.
- Hosting/CDN/database/object storage environments.
- Domain/DNS/TLS.
- Email delivery provider nếu ticket confirmation thuộc pilot.
- Organizer pilot và data/event assets.

Mỗi external dependency cần owner, required-by sprint, lead time và fallback trong task tracker.

## 4. Critical path

Critical path ban đầu:

```text
DB/locking decision
→ schema/migrations
→ GA hold/order
→ VNPAY webhook
→ ticket issuance
→ pilot hardening
```

Frontend framework/Map Engine có thể spike song song, nhưng reserved seating không được vượt trước stable seat identity và locking model.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
