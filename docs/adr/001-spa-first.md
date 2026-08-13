# ADR-001: SPA-first, SSR giới hạn cho authentication

**Trạng thái:** Accepted  
**Ngày:** 2026-08-13

## Context

Sản phẩm có seat map, Map Editor, checkout, realtime, dashboard và scanner với state tương tác lớn. Code MVC/Razor hiện tại là PoC, không phải constraint production.

## Decision

Business frontend dùng SPA. SSR/server pages chỉ giữ cho login/OIDC callback/logout/MFA/reset/access-denied khi identity flow yêu cầu. SEO public routes dùng metadata, sitemap và prerender/static generation; SSR public route chỉ thêm qua ADR dựa trên số liệu.

## Consequences

- Cần client routing, state/data cache, code splitting và frontend observability.
- Frontend deploy độc lập và tái sử dụng design system/API client.
- SEO và initial-load performance trở thành workstream rõ ràng.
- Backend thiết kế API-first; Razor PoC không được mặc định tái sử dụng.

## Rejected alternatives

- SSR toàn bộ: không phù hợp canvas/realtime interaction.
- Hybrid theo từng Razor page: tăng coupling và không đạt mục tiêu SPA thống nhất.

## Review triggers

SEO/performance không đạt sau prerender/code splitting hoặc security review yêu cầu server-managed UI cho luồng cụ thể.

