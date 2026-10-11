# Bàn giao IDENTITY-MIG-001 — Chốt ADR và contract authentication đích

- Ngày: 2026-09-06
- Branch: `identity-mig-001-adr-contract`
- Commit base/head: `6e065f400e5be9c991497da09d80d18f7d9aaccc` / working tree docs change, chưa commit
- Trạng thái: DONE

## Contract và quyết định

- Trước: ADR-002 còn chọn Keycloak và ghi browser token handler pending; tài liệu migration có nhiều yêu cầu nhưng chưa có một ADR chốt giá trị cụ thể cho issuer, grant, cookie, TTL, user mapping, error code và rollback window.
- Sau: thêm [ADR-011](../adr/011-aspnet-identity-openiddict-auth-contract.md) làm contract chung cho ASP.NET Core Identity + OpenIddict. ADR-002 được đánh dấu superseded in part; phần còn hiệu lực là SPA authorization code + PKCE, không lưu token trong Web Storage và browser đi qua BFF session.
- Security/data boundary: browser chỉ giữ cookie `ticketing_session` opaque và `XSRF-TOKEN`; token OAuth ở server-side store; `public.users.id = auth.users.id = sub`; RBAC/permission vẫn do Ticketing.Identity quyết định từ DB, không lấy ASP.NET Identity role/token role làm nguồn cuối.
- Quyết định không làm: không sửa production, không thêm NuGet/schema/migration/endpoint, không xóa Keycloak, không triển khai WebAuthn/passkey, không import password hash Keycloak.

## Dependency đã xác minh

- Task/commit dependency: `IDENTITY-MIG-001` không có dependency; base từ `develop` tại `6e065f400e5be9c991497da09d80d18f7d9aaccc`.
- Config/secret/dependency runtime: task này chỉ chốt contract. Runtime secret/certificate/email sandbox sẽ được owner xác minh ở `IDENTITY-MIG-002..015`; production thiếu issuer HTTPS, signing/encryption key hoặc shared Data Protection store phải fail startup theo ADR-011.
- Lưu ý working tree: trước khi tạo branch có thay đổi sẵn ở `poC/MapEditor`; không thuộc phạm vi và không bị sửa.

## File đã đổi

| File | Thay đổi | Lý do |
|---|---|---|
| `docs/adr/011-aspnet-identity-openiddict-auth-contract.md` | ADR mới chốt issuer, endpoints, clients/grants, token/claim, cookie, TTL, account/MFA error codes, CSRF và rollback | Acceptance của `IDENTITY-MIG-001` |
| `docs/adr/002-bff-authentication.md` | Đánh dấu phần Keycloak/pending BFF bị ADR-011 thay thế | Ghi rõ phần nào thay thế ADR-002 |
| `docs/adr/README.md` | Thêm ADR-011 vào index | Giúp task sau tra cứu contract |
| `docs/module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md` | Link ADR-011 và thêm bảng contract chốt | Một nguồn contract chung cho migration |
| `docs/module-identity/05-migration-work-packages.md` | Link acceptance `IDENTITY-MIG-001` tới ADR-011 | Dependency rõ cho `IDENTITY-MIG-002` |
| `docs/module-identity/06-migration-deployment-runbook.md` | Thay placeholder TTL bằng số cụ thể và link ADR-011 | Runbook không còn "Giá trị ADR" mơ hồ |
| `docs/module-identity/07-migration-agent-prompts-and-handoff.md` | Nhắc agent task sau dùng ADR-011 làm nguồn quyết định | Bàn giao nhất quán |

## Migration/SQL

- Context/migration: Không có; ngoài phạm vi `IDENTITY-MIG-001`.
- SQL review: Không có SQL được sinh.
- Empty DB: Không áp dụng.
- Upgrade DB: Không áp dụng.
- Roll-forward/rollback: Roll-forward là merge docs; rollback là revert các docs change trong task này, không ảnh hưởng DB/runtime.

## Test evidence

```text
git status --short --branch
## identity-mig-001-adr-contract
 M docs/adr/002-bff-authentication.md
 M docs/adr/README.md
 M docs/module-identity/04-migrate-keycloak-to-aspnet-identity-openiddict.md
 M docs/module-identity/05-migration-work-packages.md
 M docs/module-identity/06-migration-deployment-runbook.md
 M docs/module-identity/07-migration-agent-prompts-and-handoff.md
 m poC/MapEditor
?? docs/adr/011-aspnet-identity-openiddict-auth-contract.md
?? docs/reports/2026-09-06-identity-mig-001-auth-contract.md
```

Build/test runtime không chạy vì task này chỉ sửa tài liệu và task card ghi ngoài phạm vi production/NuGet/schema/endpoint code.

## Negative evidence

- Case: ADR còn lựa chọn issuer/provider A/B.
- Expected/actual status: Expected không còn A/B; actual ADR-011 chốt OpenIddict issuer mới, Keycloak chỉ trong `Keycloak`/`Dual` rollback grace.
- Không lộ secret/PII: Report và ADR chỉ dùng placeholder, không chứa client secret, token, OTP, recovery code hoặc PII.

## Observability

- Log/metric/health: Không đổi runtime. ADR-011 yêu cầu task sau thêm health/readiness issuer/key và metrics login/token/cleanup mà không in secret.

## Rủi ro còn lại

1. Production domain thật cho issuer cần owner vận hành thay placeholder `https://auth.ticketing.<production-domain>` trước staging/cutover.
2. Các TTL có thể cần điều chỉnh nếu security/product owner yêu cầu, nhưng hiện đã có giá trị mặc định để task sau implement và test.
3. Working tree có thay đổi ngoài phạm vi `poC/MapEditor`; không được merge lẫn vào PR này.

## Rollback

1. Revert docs change của task này.
2. Giữ provider hiện tại là Keycloak; không có DB/runtime state cần phục hồi.

## Task kế tiếp

- `IDENTITY-MIG-002 — AuthDbContext và schema ASP.NET Identity/OpenIddict` ready về mặt contract: dùng ADR-011, tạo schema `auth`, `ApplicationUser<Guid>`, OpenIddict EF stores và đổi `Ticketing.Identity.IdentityOptions` thành `TicketingIdentityOptions`.
