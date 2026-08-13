# ADR-008: React + TypeScript cho SPA

**Trạng thái:** Accepted

## Context

Production cần framework SPA độc lập với PoC JavaScript/Razor.

## Decision

Chọn React + TypeScript cho customer web, organizer portal và admin portal. Scanner PWA mặc định dùng cùng stack trừ khi spike thiết bị chứng minh cần khác.

Sprint 0 không còn so sánh React/Vue/Angular. Thay vào đó spike React phải kiểm chứng:

- Session bootstrap/BFF + protected route.
- Event list/detail.
- Lazy-loaded Konva seat map 10.000 seats.
- Create hold mutation + typed problem errors.
- SSE reconnect và cache invalidation.
- Accessible modal/form và component test.
- Production build/bundle report.

## Consequences

- Cần chốt router, server-state/query, forms và testing libraries bằng spike nhỏ.
- TypeScript strict và package boundaries bắt buộc.
- Konva được bọc trong `map-engine`, không để React component quản lý trực tiếp mọi canvas node.
- Bundle/code splitting và accessibility vẫn là acceptance gates.

## Guardrails

- TypeScript bắt buộc.
- Generated/validated API client từ OpenAPI.
- Không đưa toàn bộ server state vào global store.
- Framework decision ghi score/evidence, không dựa vào preference cá nhân.

## Validation

Sprint 0 benchmark React production build với Konva 1k/10k/50k seats, SSE/cache invalidation, protected route và accessible form/modal. Kết quả được dùng để chốt thư viện phụ trợ, không mở lại framework nếu không có blocker nghiêm trọng.
