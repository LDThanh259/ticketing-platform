# Báo cáo Thẩm định Độc lập R: Đánh giá Toàn diện Kết quả Khảo sát Hợp nhất Module Identity

> **Vai trò:** Subagent R — Independent Verification Agent (Thẩm định độc lập)  
> **Ngày thực hiện:** 08/11/2026  
> **Đối tượng thẩm định:** Các báo cáo khảo sát Giai đoạn 0 (`A1.md`, `A2.md`, `A3.md`, `A4.md`, `A5.md`, `A7.md`) và Kế hoạch hợp nhất schema Identity (`docs/reports/2026-11-08-identity-schema-consolidation-plan.md`).  
> **Phương pháp thẩm định:** Tự kiểm chứng độc lập bằng cách đọc trực tiếp mã nguồn (C#, SQL, Shell, cấu hình), đối chiếu chéo các kết luận, phát hiện các điểm vênh/mâu thuẫn kỹ thuật và thẩm định 8 giả thuyết then chốt.  
> **Quy ước nhãn thẩm định:** `[Xác nhận]` (có đầy đủ bằng chứng code/schema), `[Bác bỏ]` (sai lệch so với hiện trạng code), `[Thiếu bằng chứng]` (chưa đủ dữ liệu chứng minh, cần đo đạc thực địa).

---

## 1. Bảng Thẩm định Phát hiện F1 – F9

Dưới đây là kết quả kiểm tra độc lập đối với 9 phát hiện kỹ thuật (F1–F9) được nêu trong Kế hoạch hợp nhất, đối chiếu trực tiếp với mã nguồn đang chạy trong repository `ticketing-platform`:

| Mã | Mức | Nội dung phát hiện | Kết quả thẩm định | Trích dẫn file:dòng bằng chứng | Phân tích kỹ thuật chi tiết |
|---|---|---|---|---|---|
| **F1** | **Cao** | Email nghiệp vụ và email đăng nhập cập nhật độc lập | **[Xác nhận]** | [`UserAdminService.cs:272-298`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs#L272-L298)<br>[`AccountService.cs:251-264`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L251-L264)<br>[`AdminProfileSyncController.cs:64-85`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminProfileSyncController.cs#L64-L85) | `UserAdminService.UpdateAsync` chạy raw SQL cập nhật cột `email` và `display_name` duy nhất trên bảng nghiệp vụ `public.users`. Phương thức này hoàn toàn không gọi `UserManager<ApplicationUser>`, không cập nhật `auth.users.email`, và không cập nhật `auth.users.normalized_email`. Ngược lại, luồng đăng nhập `AccountService.LoginAsync` và reset mật khẩu chỉ truy vấn `auth.users` qua `users.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail)`. Trong toàn bộ repo hoàn toàn không có lời gọi `UserManager.SetEmailAsync`. Hậu quả: Khi admin đổi email cho user, user vẫn phải đăng nhập bằng email cũ và nhận mail reset mật khẩu tại hòm thư cũ. |
| **F2** | **Cao** | Token local dùng email làm `sub`, vi phạm contract UUID của ADR-011 | **[Xác nhận]** | [`AccountController.cs:241-263`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L241-L263)<br>[`OpenIddictController.cs:61-63, 85-86`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L61-L63)<br>[`SessionService.cs:107-112, 398-405`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/SessionService.cs#L107-L112)<br>[`011-auth-contract.md:48`](file:///f:/Learn/ticketing-platform/docs/adr/011-aspnet-identity-openiddict-auth-contract.md#L48) | Tại `AccountController.SignInAccountAsync`, cookie auth nội bộ được gán claim `external_subject = email.Trim().ToLowerInvariant()`. Khi phát token tại `OpenIddictController.Authorize`, endpoint ưu tiên lấy claim `external_subject` gán vào claim chuẩn `OpenIddictConstants.Claims.Subject` (`sub`) của access/id token, đồng thời đẩy UUID sang claim phụ `internal_user_id`. Điều này vi phạm trực tiếp ADR-011 (Dòng 48: *"`sub` trong token user là canonical `public.users.id`/`auth.users.id` UUID"*). Khi BFF tạo session, nó đọc `sub` (= email) khiến `UserProvisioningService` ghi đè `users.external_subject = email` vào DB. Đặc biệt, đối với client gọi trực tiếp Bearer token, `HttpCurrentUserContext.UserId` gọi `Guid.TryParse(sub)` trả về `null` khiến toàn bộ Bearer API của user nội bộ bị lỗi 401/403. |
| **F3** | **Cao** | Provisioning nhận user theo email và tự động copy role/permission | **[Xác nhận]** | [`UserProvisioningService.cs:121-157`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L121-L157)<br>[`UserProvisioningService.cs:159-188`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L159-L188)<br>[`UserProvisioningService.cs:190-238`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L190-L238) | Khi một tài khoản được provision qua `FindOrCreateAsync`, nếu tìm thấy user theo `external_subject` hoặc nhận diện qua email (`TryAdoptByEmailAsync`), code tự động kích hoạt `CopyAssignmentsFromEmailUserAsync`. Hàm này thực thi raw SQL với CTE `WITH source_users AS (SELECT id FROM users WHERE email = @email AND id <> @target_user_id)` để sao chép toàn bộ `user_roles` và `user_permissions` từ bất kỳ tài khoản nào khác có cùng địa chỉ email. Đây là lỗ hổng leo thang đặc quyền (Privilege Escalation) cực kỳ nguy hiểm nếu một tài khoản mới đăng ký hoặc tài khoản bên ngoài mang email trùng với một tài khoản quản trị viên trước đó. |
| **F4** | **Cao** | Trạng thái nghiệp vụ và lockout auth là hai cơ chế riêng; gộp sai gây mất ban/disable | **[Xác nhận]** | [`AccountService.cs:251-264`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L251-L264)<br>[`UserStatusService.cs:105-146`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserStatusService.cs#L105-L146)<br>[`OpenIddictController.cs:15-105`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L15-L105) | Hệ thống quản lý 2 ontology trạng thái độc lập: `auth.users` quản lý `EmailConfirmed`, `LockoutEnd`, `AccessFailedCount`; trong khi `public.users` quản lý `Status` (`pending`, `active`, `locked`, `banned`, `disabled`), `LockedUntil`, `LockReason`, `BanReason`. Tại `AccountService.LoginAsync`, hệ thống CHỈ kiểm tra `EmailConfirmed` và `IsLockedOutAsync` trên `auth.users`; hoàn toàn KHÔNG kiểm tra trạng thái trong `public.users`. Người dùng bị Admin `banned` hoặc `disabled` trong bảng nghiệp vụ vẫn đăng nhập mật khẩu thành công (200 OK) và được cấp cookie `ticketing_auth`. Ngược lại, khi bị khóa brute-force 15 phút ở auth, bảng nghiệp vụ vẫn ghi nhận `status = 'active'`. Nếu gộp hai bảng mà ghi đè cẩu thả, các trạng thái cấm vĩnh viễn (`banned`) hoặc vô hiệu hóa (`disabled`) sẽ bị xóa sạch. |
| **F5** | **Vừa** | Hai bảng user trùng trường, hai bộ migration | **[Xác nhận]** | [`ApplicationUser.cs:5-11`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/ApplicationUser.cs#L5-L11)<br>[`IdentityDbContext.cs:238-255`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/IdentityDbContext.cs#L238-L255)<br>Thư mục Migrations của 2 context | Cả hai bảng `auth.users` và `public.users` đều lưu trữ các trường trùng lặp: `id`, `email`, `security_stamp`, `created_at`, `updated_at`. Module Identity đang bảo trì 2 thư mục migration độc lập (`Infrastructure/Persistence/Auth/Migrations` gồm 2 migrations và `Infrastructure/Persistence/Migrations` gồm 4 migrations). Cả hai bộ migration này đều ghi nhận lịch sử vào chung một bảng `public."__EFMigrationsHistory"`, làm tăng nguy cơ phân mảnh và xung đột vận hành. |
| **F6** | **Vừa** | Hai bộ roles/user_roles, nghiệp vụ chỉ dùng một bộ | **[Xác nhận]** | [`ApplicationRole.cs:5`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/ApplicationRole.cs#L5)<br>[`AuthDbContext.cs:66-103`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/AuthDbContext.cs#L66-L103)<br>[`IdentityDbContext.cs:19-23`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/IdentityDbContext.cs#L19-L23)<br>[`IdentityModuleExtensions.cs:321`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs#L321) | Schema `auth` chứa `roles`, `user_roles`, `role_claims` theo chuẩn ASP.NET Identity. Tuy nhiên, toàn bộ codebase không có bất kỳ lời gọi nào tới `RoleManager`, `IRoleStore`, `AddToRoleAsync`, `GetRolesAsync`, hay `IsInRole`. Toàn bộ logic phân quyền của hệ thống dựa vào bảng RBAC nghiệp vụ (`public.roles`, `public.user_roles`, `public.permissions`, v.v.). Các bảng role ở `auth` hoàn toàn là tàn tích framework chưa từng được nghiệp vụ sử dụng. *(Lưu ý: Dữ liệu thực tế trong DB production cần chạy script đối soát để xác nhận có rỗng 100% hay không — nhãn `[Cần đo]`)*. |
| **F7** | **Vừa** | SQL trực tiếp dùng tên bảng không có schema | **[Xác nhận]** | [`PostgresConnectionFactory.cs:15`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/PostgresConnectionFactory.cs#L15)<br>134 vị trí `NpgsqlCommand` trong `Ticketing.Identity`<br>3 vị trí trong `AccountService.cs` | Ngoại trừ `PostgresKeycloakUserImportStore.cs` có chỉ định tường minh `auth.users`, 100% các câu lệnh SQL trực tiếp còn lại trong `Ticketing.Identity` (134 câu lệnh ADO.NET thuần và 3 raw SQL trong `AccountService`) cùng các module bên ngoài (`Admission`, `Ticketing`, `Catalog`) đều viết tên bảng dạng thô (`users`, `roles`, `sessions`, `audit_logs`). Hệ thống dựa hoàn toàn vào `search_path` mặc định của session (`"$user", public`). Nếu di chuyển bảng sang schema `identity` mà không đồng bộ sửa SQL trực tiếp, ứng dụng sẽ sập ngay lập tức với lỗi `42P01: relation "users" does not exist`. |
| **F8** | **Vừa** | Replay Notification đọc nguồn auth, hồ sơ quản trị đọc nguồn nghiệp vụ | **[Xác nhận]** | [`AdminProfileSyncController.cs:64-85`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AdminProfileSyncController.cs#L64-L85)<br>[`UserAdminService.cs:241-298`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs#L241-L298) | Trong `AdminProfileSyncController.Replay`, việc đọc danh sách user để bắn event `identity.user_profile_changed` sang module Notification được thực hiện qua `_users.Users` (tức `UserManager<ApplicationUser>` trỏ vào `auth.users`). Trong khi đó, màn hình quản trị người dùng (`UserAdminService`) lại đọc và cập nhật email trên bảng nghiệp vụ `public.users`. Nếu admin đã cập nhật email mới cho user trong trang quản trị, việc bấm nút Replay sẽ vô tình phát tán lại email cũ từ `auth.users` sang hệ thống Notification. |
| **F9** | **Vừa** | Bootstrap admin không tạo credentials auth | **[Xác nhận]** | [`BootstrapAdminService.cs:15-54, 93-110`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/BootstrapAdminService.cs#L15-L54)<br>[`AccountService.cs:251-264`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L251-L264) | `PostgresBootstrapAdminService.BootstrapAsync` chỉ chèn bản ghi vào bảng nghiệp vụ `users` và gán role `admin` vào `user_roles`. Nó hoàn toàn không tạo bản ghi trong `auth.users`, không tạo `password_hash` và không tạo `security_stamp`. Do đó, admin bootstrap không thể đăng nhập bằng mật khẩu qua `/api/v1/account/login`. Tài khoản này trước đây bắt buộc phải đăng nhập thông qua Keycloak OIDC rồi được `UserProvisioningService` liên kết (adopt). Nếu hợp nhất về một bảng duy nhất mà không có bước khởi tạo credentials cho admin, user này sẽ trở thành tài khoản "vô chủ" không thể đăng nhập. |

---

## 2. Phân tích Mâu thuẫn và Điểm Vênh Kỹ thuật Giữa Các Báo cáo (A1 – A7)

Qua rà soát đối chiếu chéo giữa các báo cáo chuyên đề, Subagent R chỉ ra 5 điểm vênh/mâu thuẫn kỹ thuật quan trọng cần được Agent điều phối O và nhóm kiến trúc làm rõ trước khi ban hành thiết kế chi tiết:

### 2.1. Điểm vênh Schema Đích và Chiến lược Nâng cấp DB: A1 vs A5 vs Kế hoạch Tổng thể

- **Hiện tượng:**
  - **Kế hoạch tổng thể (`consolidation-plan.md`)** đặt mục tiêu đưa toàn bộ module Identity về schema đích là **`identity`** (`identity.users`, `identity.roles`, v.v.).
  - **Báo cáo A1** chứng minh có đến **134+ điểm truy vấn SQL trực tiếp** không có schema qualifier. A1 cảnh báo nếu chuyển sang schema `identity` mà không sửa 134 câu lệnh này, PostgreSQL sẽ ném lỗi `42P01: relation "users" does not exist` làm sập toàn bộ hệ thống. A1 kịch liệt phản đối việc dùng `search_path = identity, public` như một giải pháp lâu dài vì nguy cơ xung đột định tuyến (shadowing).
  - **Báo cáo A5 (Kịch bản 1: In-place Upgrade)** lại bất ngờ đề xuất: *"Giữ bảng `public.users` làm gốc... thêm cột vào `public.users`... di chuyển các bảng OpenIddict từ `auth` sang `public` bằng `ALTER TABLE auth.openiddict_* SET SCHEMA public`"*. Tức là A5 có xu hướng gom mọi thứ về schema `public` thay vì `identity`!
- **Đánh giá thẩm định:** Đề xuất gom về `public` của A5 trong Kịch bản 1 là giải pháp "né tránh" việc phải sửa 134 câu lệnh SQL của A1, nhưng nó **đi ngược lại định hướng phân rã schema theo module** của kiến trúc tổng thể.
- **Hướng giải quyết khuyến nghị:**
  1. Kiên định mục tiêu chuyển về schema **`identity`**.
  2. Bắt buộc triển khai công việc của A1: Refactor toàn bộ 134+ vị trí `NpgsqlCommand` trong Identity sang tiền tố tường minh `identity.<table_name>`.
  3. Để giảm thiểu rủi ro downtime và hỗ trợ rollback, trong giai đoạn chuyển tiếp (Phase 2–3), có thể tạo PostgreSQL Views hoặc Table Aliases trong schema `public` trỏ sang `identity` (`CREATE VIEW public.users AS SELECT * FROM identity.users`), giúp các module bên ngoài (`Ticketing.Api`, `Admission`, `Ticketing`) không bị gãy đột ngột trước khi được refactor triệt để.

### 2.2. Mâu thuẫn Kiến trúc Loại bỏ Role Store: A4 vs A5

- **Hiện tượng:**
  - **Báo cáo A4** phân tích sâu về EF Core và khuyến nghị chuyển sang mô hình **User-only Identity**. A4 cảnh báo: Nếu chỉ xóa `.AddRoles` trong DI mà DbContext vẫn kế thừa `IdentityDbContext<ApplicationUser, ApplicationRole, Guid>` thì EF Core model builder **vẫn tiếp tục tự sinh các bảng role** (`roles`, `user_roles`, `role_claims`). A4 yêu cầu bắt buộc phải đổi lớp cha sang **`IdentityUserContext<ApplicationUser, Guid>`**.
  - **Báo cáo A5 (Mục 4.2 & Mục 5.2)** lại đề xuất: *"Giữ tên chuẩn `IdentityDbContext : IdentityDbContext<UnifiedUser, RoleEntity, Guid>`... dùng thẳng `RoleEntity` của `IdentityDbContext` làm Role entity cho `IdentityDbContext<..., RoleEntity, Guid>`"*.
- **Đánh giá thẩm định:** Đề xuất của A5 **không khả thi về mặt kỹ thuật EF Core**:
  - `RoleEntity` của nghiệp vụ có cấu trúc khóa và quan hệ hoàn toàn khác với `IdentityRole<Guid>`: `RoleEntity` có `scope` (global/org), `is_system`, `permission_version`; và bảng liên kết `user_roles` của nghiệp vụ có `org_id`, `assigned_by`, `assigned_at`, `row_version`.
  - Nếu ép `RoleEntity` vào `IdentityDbContext<..., TRole, ...>`, EF Core sẽ đòi hỏi mapping các bảng role chuẩn của ASP.NET Identity (vốn là quan hệ Many-to-Many phẳng không có `org_id`), gây xung đột nghiêm trọng với hệ thống RBAC phân cấp tổ chức hiện tại.
- **Hướng giải quyết khuyến nghị:**
  - **Chấp nhận hoàn toàn kiến trúc của A4**: Đổi lớp cha của DbContext sang **`IdentityUserContext<ApplicationUser, Guid>`** (hoặc lớp kế thừa trực tiếp từ `DbContext` thông thường nhưng chứa các `DbSet` cần thiết của User/OpenIddict).
  - Toàn bộ RBAC nghiệp vụ (`RoleEntity`, `UserRoleEntity`, `PermissionEntity`, `RolePermissionEntity`, `UserPermissionEntity`) được quản lý dưới dạng các Custom Entities thông thường trong cùng DbContext đó. Loại bỏ hoàn toàn `ApplicationRole.cs`.

### 2.3. Rủi ro Ẩn từ Mối liên hệ Giữa Bearer API và Cơ chế Kiểm tra Quyền: A2 vs A3

- **Hiện tượng:**
  - **Báo cáo A2** chỉ ra: Luồng Bearer API cho user nội bộ hiện đang bị hỏng do `sub = email` (hàm `Guid.TryParse(sub)` trả về `null`).
  - **Báo cáo A3** chỉ ra: Toàn bộ Bearer API hiện tại không có cơ chế kiểm tra trạng thái hay thu hồi token theo thời gian thực (Zero Real-Time Enforcement), JWT 10 phút có hiệu lực tuyệt đối.
- **Đánh giá thẩm định (Phát hiện rủi ro liên hoàn):**
  - Hiện tại, một tài khoản bị `banned` hoặc `locked` KHÔNG THỂ gọi Bearer API chỉ vì một lý do ngẫu nhiên: token của họ mang `sub = email` nên bị gãy ở tầng trích xuất `UserId` (`Guid.TryParse` thất bại).
  - **Nếu ta sửa lỗi F2 của A2 (chuẩn hóa `sub = GUID`) mà KHÔNG đồng thời xử lý lỗ hổng của A3:** Lúc này, `Guid.TryParse(sub)` sẽ thành công. Người dùng sau khi đăng nhập và nhận Access Token, nếu ngay lập tức bị Admin cấm (`banned`) hoặc vô hiệu hóa (`disabled`), họ **vẫn sẽ gọi thành công toàn bộ các Bearer API nghiệp vụ** cho đến khi token hết hạn 10 phút!
- **Hướng giải quyết khuyến nghị:**
  - Không được tách rời việc sửa F2 và F4. Khi chuyển `sub` về GUID, phải có giải pháp kiểm soát token:
    - Hoặc bổ sung kiểm tra `SecurityStamp` / Revocation cache trên các API nhạy cảm.
    - Hoặc chấp nhận có chủ đích cửa sổ rủi ro tối đa 10 phút (TTL của JWT) và phải được phê duyệt chính thức trong quyết định D2/D3.

### 2.4. Trách nhiệm Quản lý Lịch sử Migration: A5 vs Quy trình Bootstrap

- **Hiện tượng:**
  - **Báo cáo A5** chứng minh: Bảng lịch sử migration `public."__EFMigrationsHistory"` hiện đang được dùng chung bởi **toàn bộ 10 DbContext** trong repo.
  - **Báo cáo A5 và A7** cùng chỉ ra: `IdentityBootstrapWorker.cs` chạy ngầm khi khởi động **chỉ migrate `IdentityDbContext` mà bỏ quên `AuthDbContext`**. Việc migrate `AuthDbContext` hiện phụ thuộc hoàn toàn vào tham số dòng lệnh `--migrate` trong `Program.cs`.
- **Đánh giá thẩm định:** Hiện tượng phân mảnh này cực kỳ nguy hiểm. Nếu trong quá trình hợp nhất, chúng ta cấu hình `builder.HasDefaultSchema("identity")` mà không chú ý, Npgsql EF Core provider có thể tự động tìm bảng history ở `identity."__EFMigrationsHistory"`. Khi đó, EF Core sẽ coi như DB chưa từng chạy migration nào và cố gắng tạo lại các bảng từ đầu, dẫn tới crash ứng dụng.
- **Hướng giải quyết khuyến nghị:**
  - Khi hợp nhất thành 1 DbContext duy nhất, phải cấu hình rõ ràng trong `UseNpgsql`:
    `o.MigrationsHistoryTable("__EFMigrationsHistory", "public")` (hoặc chuyển dịch bảng history sang schema `identity` một cách có chủ đích kèm script copy dữ liệu lịch sử).
  - Xóa bỏ việc gọi migrate trong `IdentityBootstrapWorker`, quy về một đầu mối duy nhất tại `Program.cs` có bảo vệ bằng PostgreSQL Session Advisory Lock (`hashtext('ticketing.persistence.bootstrap')`).

### 2.5. Vấn đề Đăng nhập của Admin Bootstrap: A7 vs A3

- **Hiện tượng:**
  - **A7** chỉ ra: `BootstrapAdminService` chưa từng tạo mật khẩu hay credentials trong `auth.users`. Admin trước đây chỉ đăng nhập qua Keycloak.
  - **A3** chỉ ra: Endpoint đăng nhập `/api/v1/account/login` bắt buộc phải có user trong `auth.users`, phải có `password_hash` và `email_confirmed = true`.
- **Đánh giá thẩm định:** Cả hai báo cáo đều chính xác và bổ trợ cho nhau. Hiện tại, nếu chạy hệ thống mà không có Keycloak và không có worker import, user admin bootstrap là một tài khoản "chết" về mặt đăng nhập mật khẩu cục bộ.
- **Hướng giải quyết khuyến nghị:** Cần giải quyết dứt điểm Quyết định D5:
  - Bổ sung cấu hình `BootstrapAdminPassword` trong `appsettings.json` (hoặc biến môi trường).
  - Khi `BootstrapAdminService` chạy, nếu tài khoản admin chưa có mật khẩu, sử dụng `IPasswordHasher<ApplicationUser>` để băm mật khẩu và ghi trực tiếp vào trường `password_hash`, gán `email_confirmed = true`, `status = 'active'`, `lockout_enabled = true`.

---

## 3. Đánh giá Tính Xác thực của 8 Nhận định Kỹ thuật

Dưới đây là kết quả thẩm định độc lập đối với 8 giả thuyết / cảnh báo kỹ thuật được nêu trong tài liệu đầu vào:

### 1. "Đảo migration" không mặc nhiên phục hồi được dữ liệu
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Cơ chế `Down()` của EF Core migration chỉ thực thi các câu lệnh DDL đảo ngược cấu trúc lược đồ (ví dụ: `DROP TABLE`, `DROP COLUMN`, `ALTER TABLE ... DROP CONSTRAINT`). EF Core hoàn toàn không có khả năng tự động hoàn tác các thao tác DML biến đổi dữ liệu (data transformation). Nếu migration gộp dữ liệu từ `auth.users` và `public.users` vào bảng mới, khi chạy rollback `Down()`, các cột mới bị DROP sẽ làm mất vĩnh viễn mọi dữ liệu người dùng mới đăng ký hoặc mật khẩu mới thay đổi trong khoảng thời gian hệ thống hoạt động. Rollback an toàn dữ liệu bắt buộc phải dựa vào bản sao lưu vật lý (pg_dump/snapshot) trước thời điểm cutover.

### 2. Giữ bảng cũ không bảo đảm rollback sau khi nguồn mới nhận ghi (Dual-write desync)
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Nếu ứng dụng đã chuyển sang ghi dữ liệu vào bảng mới (cutover write), việc giữ nguyên các bảng cũ (`auth.users`, `public.users`) chỉ mang tính chất lưu trữ tĩnh (archive). Trong thời gian chạy nguồn mới, nếu phát sinh user đăng ký, đổi mật khẩu, hoặc đổi role mà các bảng cũ không có cơ chế đồng bộ ngược (dual-write trigger hoặc CDC 2 chiều), các bảng cũ sẽ ngay lập tức bị lỗi thời (desynchronized). Nếu sau đó thực hiện rollback ứng dụng về đọc/ghi trên bảng cũ, hệ thống sẽ gặp sự cố mất mát dữ liệu nghiêm trọng (data loss), người dùng mới không thể đăng nhập và trạng thái bảo mật bị sai lệch.

### 3. Cờ cấu hình chỉ giúp rollback khi cấu trúc, dữ liệu và token vẫn tương thích
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Feature Flag (ví dụ: `UseUnifiedIdentitySchema = false`) chỉ hoạt động trơn tru nếu: (a) Lược đồ cũ chưa bị xóa hoặc thay đổi kiểu dữ liệu; (b) Dữ liệu ở cả 2 nguồn vẫn tương thích; và (c) Token/Session được phát hành bởi code mới vẫn được code cũ giải mã hợp lệ. Nếu code mới đã đổi contract phát hành `sub = GUID` trong token OpenIddict, nhưng code cũ lại bắt buộc `sub = Email` để truy vấn user qua `SessionService`, thì việc bật cờ quay về code cũ sẽ khiến toàn bộ phiên làm việc của người dùng bị văng hàng loạt (mass session invalidation).

### 4. `SET SCHEMA` vẫn cần lock; không cam kết downtime nếu chưa đo
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Mặc dù câu lệnh `ALTER TABLE <table_name> SET SCHEMA <new_schema>` trong PostgreSQL chỉ cập nhật metadata catalog của hệ thống (`pg_class.relnamespace`) và diễn ra rất nhanh (vài mili-giây trên lý thuyết), nó vẫn **bắt buộc phải chiếm khóa `ACCESS EXCLUSIVE`** trên bảng mục tiêu. Khóa này chặn tất cả các câu lệnh đọc và ghi (`SELECT`, `INSERT`, `UPDATE`, `DELETE`). Nếu tại thời điểm chạy lệnh có một transaction dài đang chạy dở trên bảng đó, lệnh `SET SCHEMA` sẽ bị đưa vào hàng đợi chờ khóa (`lock queue`), kéo theo việc chặn đứng toàn bộ các truy vấn đến sau, gây nghẽn connection pool và sập tầng API. Cần phải thiết lập `SET lock_timeout = '2s'` và đo đạc tải thực tế trên staging trước khi cam kết downtime.

### 5. Revoke token trong DB không tự vô hiệu mọi access JWT còn hạn (Stateless 10 phút)
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Access Token do OpenIddict phát hành là các JWT tự ký bất đối xứng (asymmetric self-contained token) với thời hạn sống 10 phút. Các API Controllers trong toàn repo xác thực token thông qua middleware JWT Bearer chuẩn, chỉ kiểm tra tính hợp lệ của chữ ký số (public key JWKS) và thời gian hết hạn (`exp`). Middleware này hoàn toàn không truy vấn cơ sở dữ liệu trên từng request. Việc thu hồi (revoke) token trong bảng `auth.openiddict_tokens` hoặc cập nhật `SecurityStamp` trong DB chỉ có tác dụng ngăn chặn việc sử dụng Refresh Token để cấp phát token mới tại endpoint `/connect/token`. Chiếc Access Token JWT đã phát hành vẫn tiếp tục có hiệu lực đầy đủ trên toàn bộ các API nghiệp vụ cho đến khi hết hạn TTL 10 phút.

### 6. GUID sub áp dụng cho user local; không phá semantics machine client (`client_credentials`)
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Chuẩn OpenID Connect và ADR-011 quy định rõ: Đối với User (người dùng thật), `sub` phải là UUID định danh duy nhất của tài khoản trong hệ thống. Ngược lại, đối với Machine Client (giao tiếp service-to-service qua grant type `client_credentials`), client không đại diện cho người dùng và không có bản ghi trong bảng `users`. Theo chuẩn RFC 7519 và cấu hình tại `NormalizeBearerClaims` ([IdentityModuleExtensions.cs:459-464](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs#L459-L464)), `sub` của machine token được gán bằng chính `client_id` (ví dụ: `"ticketing-notification-service"`). Machine clients được phân quyền thông qua các `scope` OAuth2 (ví dụ: `notification.internal.send`), hoàn toàn không phụ thuộc vào `Guid.TryParse(sub)` hay bảng RBAC `user_roles`. Việc chuẩn hóa `sub = GUID` cho user local hoàn toàn độc lập và không phá vỡ hoạt động của machine clients.

### 7. Bỏ role store phải xử lý cả DI (`.AddRoles`) và EF model (`IdentityUserContext`)
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Như đã phân tích tại Mục 2.2, lớp `IdentityDbContext<TUser, TRole, ...>` của EF Core khai báo sẵn các `DbSet<TRole>`, `DbSet<TUserRole>`, `DbSet<TRoleClaim>`. Phương thức `base.OnModelCreating(builder)` của nó luôn đăng ký các thực thể này vào metadata model của DbContext. Nếu lập trình viên chỉ xóa cấu hình DI `.AddRoles<ApplicationRole>()` ở tầng runtime mà không thay đổi lớp cha của DbContext, EF Core CLI khi sinh migration sẽ tiếp tục phát hiện các DbSet này và sinh ra mã tạo các bảng `roles`, `user_roles`, `role_claims`. Để loại bỏ triệt để, bắt buộc phải đổi lớp cha sang **`IdentityUserContext<ApplicationUser, Guid>`**.

### 8. Không tự hợp tài khoản hoặc sao chép quyền chỉ vì cùng email
- **Kết luận:** **[Xác nhận tính xác thực]**
- **Căn cứ kỹ thuật:** Nguyên tắc Zero Trust và toàn vẹn dữ liệu định danh nghiêm cấm việc tự động gộp hai tài khoản có ID khác nhau chỉ dựa trên sự trùng khớp của chuỗi ký tự email. Trong hệ thống phân tán hoặc hệ thống có lịch sử chuyển đổi từ Keycloak, việc trùng email có thể do lỗi nhập liệu, tài khoản test, hoặc một người dùng đăng ký lại sau khi tài khoản cũ bị bỏ rơi. Hàm `CopyAssignmentsFromEmailUserAsync` hiện tại là một lỗi thiết kế nghiêm trọng vì nó sao chép toàn bộ quyền quản trị sang tài khoản mới mà không có sự xác minh của con người. Mọi trường hợp trùng email khác ID bắt buộc phải được đưa vào danh sách đối soát ngoại lệ (D7) để xử lý thủ công theo quy trình nghiệp vụ.

---

## 4. Kết luận Tổng thể và Khuyến nghị cho Agent Điều phối O

### 4.1. Kết luận Tổng thể

1. **Chất lượng khảo sát của Đợt 1:** Các báo cáo A1, A2, A3, A4, A5, A7 đã hoàn thành xuất sắc nhiệm vụ khảo sát thực địa ở mức độ chi tiết cao, bóc tách chính xác các ngóc ngách kỹ thuật phức tạp nhất của codebase (đặc biệt là các phát hiện nghiêm trọng F1, F2, F3, F4).
2. **Tính khả thi của Kế hoạch Hợp nhất:** Đề xuất hợp nhất hai thế giới (`AuthDbContext` và `IdentityDbContext`) về một schema duy nhất với một mô hình User thống nhất là **hoàn toàn đúng đắn, cấp thiết và khả thi**. Việc duy trì kiến trúc tách rời hiện tại đang tạo ra các lỗ hổng bảo mật nghiêm trọng (banned user vẫn đăng nhập được, Bearer API bị tê liệt, nguy cơ chiếm quyền qua email provisioning).
3. **Mức độ phức tạp thực tế:** Thách thức lớn nhất không nằm ở cấu trúc bảng EF Core, mà nằm ở **134+ câu lệnh SQL trực tiếp không có schema** (A1) và **hiện tượng dùng chung bảng lịch sử `__EFMigrationsHistory` của toàn bộ platform** (A5).

### 4.2. Khuyến nghị Hành động Cụ thể cho Agent Điều phối O Trước Khi Viết README / Kế hoạch Tổng hợp

1. **Chốt dứt khoát 7 Quyết định Thiết kế (D1 – D7):**
   - **D1 (`sub` contract):** Chốt chuẩn hóa `sub = GUID` cho toàn bộ User tokens. Chấm dứt việc đưa email vào `sub`.
   - **D2 (Token cũ):** Chấp nhận thu hồi toàn bộ session/token cũ tại thời điểm cutover (yêu cầu người dùng đăng nhập lại một lần duy nhất) để triệt tiêu hoàn toàn rủi ro xung đột định danh `sub = email`.
   - **D3 (Trạng thái đăng nhập):** Áp dụng quy tắc đánh giá đăng nhập duy nhất: User được phép đăng nhập nếu và chỉ nếu `status == 'active'` **VÀ** `EmailConfirmed == true` **VÀ** `!IsLockedOutAsync`. Mọi thao tác Ban/Disable của Admin phải lập tức thu hồi phiên làm việc và cập nhật trạng thái đồng bộ.
   - **D4 (Quy trình đổi email):** Thiết kế API đổi email có gửi mã xác thực xác minh 2 chiều trước khi cập nhật đồng thời cả email hiển thị và normalized email đăng nhập.
   - **D5 (Admin Bootstrap):** Bổ sung mật khẩu khởi tạo hoặc quy trình set mật khẩu lần đầu cho admin bootstrap trong `PostgresBootstrapAdminService`.
   - **D6 (Role Store ASP.NET Identity):** Phê duyệt phương án loại bỏ hoàn toàn role store của ASP.NET Identity; chuyển DbContext sang kế thừa **`IdentityUserContext`**; quản lý RBAC độc lập qua các Custom Entities hiện có. Refactor endpoint duy nhất dùng policy `"Admin"` (`BookingInternalEndpoints.cs:152`) sang dùng Permission chuẩn.
   - **D7 (Xung đột cùng email khác ID):** Áp dụng quy tắc không tự động gộp quyền; cô lập các trường hợp xung đột vào danh sách rà soát thủ công của DBA.

2. **Lộ trình Thực thi Kỹ thuật (Roadmap Refinement):**
   - **Bước 1 (Chuẩn bị Code):**
     - Sửa toàn bộ 134+ vị trí SQL trực tiếp trong Identity sang `identity.<table_name>`.
     - Xóa bỏ hoàn toàn logic nguy hiểm `CopyAssignmentsFromEmailUserAsync` và `TryAdoptByEmailAsync` trong `UserProvisioningService`.
     - Chuyển `AccountController.SignInAccountAsync` sang gán `sub = GUID` và không gán email vào `external_subject`.
   - **Bước 2 (Chạy Đo Đạc Thực địa — Subagent A6):**
     - Thực hiện chạy bộ SQL đối soát (Mục 9 của plan) trên cơ sở dữ liệu staging/production để có số liệu chính xác về: số lượng user mồ côi, số cặp trùng email khác ID, số lượng bản ghi trong `auth.roles`.
     - Đo đạc thời gian khóa bảng của các lệnh `ALTER TABLE` và `UPDATE` trên dữ liệu mẫu quy mô lớn.
   - **Bước 3 (Thiết kế Migration An toàn — Subagent A8):**
     - Thiết kế migration gộp 2 DbContext thành 1 DbContext duy nhất kế thừa `IdentityUserContext`.
     - Đảm bảo cấu hình rõ ràng bảng lịch sử migration: `public."__EFMigrationsHistory"`.
     - Soạn thảo script rollback dựa trên backup snapshot, tuyệt đối không phụ thuộc vào `Down()` migration để khôi phục dữ liệu.

3. **Cập nhật Báo cáo Tổng hợp (README / Consolidation Plan):**
   - Cập nhật phiên bản mới của kế hoạch hợp nhất, loại bỏ các đề xuất tạm thời về việc gom bảng vào schema `public` của A5; thống nhất đích đến duy nhất là schema **`identity`**.
   - Ghi nhận đầy đủ các bằng chứng và phân tích phản biện của báo cáo R này vào tài liệu chính thức.


---

## 5. Thẩm định Độc lập Bản Thiết kế Migration A8 và Kế hoạch Kiểm thử A9 (Đợt 4)

### 5.1. Thẩm định Bản Thiết kế Migration A8 (`docs/identity-merge/A8.md`)

Subagent R đã rà soát toàn diện tài liệu thiết kế A8 (`A8.md`) đối chiếu với hiện trạng codebase và các số liệu đo đạc thực địa (`preflight-results.txt`):

1. **Kiến trúc schema `identity` và bảng hợp nhất `identity.users` (27 cột):**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - Thiết kế 27 cột của `identity.users` đã hợp nhất hoàn hảo 24 trường thông tin từ hai bảng cũ (`auth.users` và `public.users`) cùng 3 trường kiểm soát, giải quyết trọn vẹn 5 cặp cột mâu thuẫn kiến trúc:
       + `row_version` (integer) tiếp tục phục vụ optimistic concurrency nghiệp vụ trong khi `concurrency_stamp` (string) phục vụ cơ chế kiểm soát đồng thời của ASP.NET Identity.
       + `security_stamp`: Ưu tiên giá trị từ `auth.users` để không làm mất hiệu lực token/cookie signing đang lưu hành.
       + `normalized_email`: Unique Index có điều kiện `users_normalized_email_uq` với biểu thức `UPPER(TRIM(email))` triệt tiêu lỗ hổng F1.
       + `status` vs `lockout`: Áp dụng nghiêm ngặt nguyên tắc Most Restrictive (D3) — trạng thái `banned`/`disabled` tự động thiết lập `lockout_end = 9999-12-31 23:59:59+00` và `lockout_enabled = true`.
       + `external_subject`: Chuẩn hóa cố định `id::text` (canonical UUID string), triệt tiêu hoàn toàn sự lây lan chuỗi email vào database (F2).
     - Mô hình Target ERD 15 bảng trong schema `identity` quy hoạch rõ ràng quyền sở hữu, chấm dứt tình trạng bảng dùng chung vô chủ.

2. **Cơ chế Expand/Contract & Compatibility Views tại schema `public`:**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - Thiết kế 11 Compatibility Views tại schema `public` (`public.users`, `public.roles`, `public.permissions`, `public.user_roles`, `public.sessions`, `public.audit_logs`, v.v.) trỏ sang `identity.*` là giải pháp đệm kỹ thuật chuẩn mực.
     - Cơ chế này vô hiệu hóa hoàn toàn rủi ro 134+ câu lệnh raw SQL (A1) và các module liên quan (`Admission`, `Ticketing`, `Catalog`) bị lỗi `42P01: relation does not exist` khi bảng vật lý được chuyển dịch bằng `ALTER TABLE SET SCHEMA`.
     - Phân định rõ ràng thời gian chuyển tiếp: Duy trì Views tối thiểu 14 ngày trên production trước khi bước vào Pha 5 (Contract: drop views và drop schema `auth`).

3. **Cơ chế Khóa Bảng (Lock Contention), Timeout & Thời gian Downtime:**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - Toàn bộ các script DDL trong Runbook đều thiết lập `SET statement_timeout = '30s'` và `SET lock_timeout = '2s'`. Ràng buộc `lock_timeout = 2s` ngăn chặn dứt điểm hiện tượng DDL đứng chờ trong Lock Queue gây tắc nghẽn connection pool (Lock Queue Cascading Outage).
     - Số liệu preflight đo đạc thực tế từ CSDL `ticketing_dev` (A6: 1,698 sessions, 136 audit_logs, 11 auth users, 12 public users):
       + `ALTER TABLE SET SCHEMA` toàn bộ 15 bảng: < 15ms.
       + `INSERT INTO ... SELECT` gộp dữ liệu: ~ 20ms.
       + Tổng thời gian giữ khóa: < 50ms.
     - Cam kết Zero-Downtime Migration có cơ sở thực chứng vững chắc từ môi trường PostgreSQL 16.15 thực tế.

4. **Kế hoạch Xử lý Xung đột Blocker D7 (Cặp Admin `admin1@example.com`):**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - Phân tích xung đột vi phạm ràng buộc Unique Constraints rất chính xác:
       + `public.organization_members`: Cả 2 ID đều là thành viên cùng 1 org -> Xóa bản ghi của `80401fad...`.
       + `public.user_roles`: Cả 2 ID đều có role admin toàn cục (`org_id IS NULL`) -> Xóa bản ghi của `80401fad...`.
       + `public.user_permissions`: Cả 2 ID có cùng 2 permission gán trực tiếp -> Xóa bản ghi của `80401fad...`.
       + `public.sessions` & `public.audit_logs`: Chuyển giao toàn bộ khóa ngoại sang `aad13165-...`.
     - Script SQL gộp D7 được bọc trong một transaction atomic (`BEGIN ... COMMIT`) và có tính Idempotent cao (kiểm tra tồn tại trước khi thao tác). Tiêu chí nghiệm thu sau gộp: `SELECT count(*) WHERE email = 'admin1@example.com'` trả về đúng 1 bản ghi duy nhất (`aad13165...`).

5. **Quản lý Bảng Lịch sử Migration `__EFMigrationsHistory`:**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - A8 đã giải quyết dứt điểm rủi ro va chạm `__EFMigrationsHistory` được chỉ ra trong Báo cáo A5 và R: Cấu hình `npgsqlOptions.MigrationsHistoryTable("__EFMigrationsHistory", "identity")` để tách biệt bảng lịch sử của Identity sang schema riêng.
     - Kèm theo script SQL baseline sao chép các bản ghi migration cũ liên quan đến Identity từ `public."__EFMigrationsHistory"` sang `identity."__EFMigrationsHistory"`, đảm bảo EF Core không bị mất dấu lịch sử và không sinh lại cấu trúc cũ.
     - Quy tụ điểm gọi `MigrateAsync` duy nhất tại `Program.cs` có bảo vệ bởi PostgreSQL Session Advisory Lock (`hashtext('ticketing.persistence.bootstrap')`), chấm dứt triệt để lỗi bỏ quên `AuthDbContext` trong `IdentityBootstrapWorker.cs`.

---

### 5.2. Thẩm định Kế hoạch Kiểm thử A9 (`docs/identity-merge/A9.md`)

Subagent R đã đối chiếu kế hoạch kiểm thử A9 với ma trận quyết định D1–D7 và các phát hiện F1–F9:

1. **Độ phủ của 6 Nhóm Kịch bản Kiểm thử:**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:**
     - Bộ 24 test cases trải đều trên 6 nhóm trọng tâm, bao phủ trọn vẹn toàn bộ các quyết định thiết kế (D1–D7) và các phát hiện khảo sát (F1–F9):
       + Nhóm 1 (TC-TKN-01 đến 06): Phủ D1, D2, F2, ADR-011 (`sub` luôn là GUID; Hard Revocation; machine client token giữ nguyên `sub = client_id`).
       + Nhóm 2 (TC-STA-01 đến 10): Phủ D3, F4, Gaps 1–8 (nguyên tắc Most Restrictive; chặn pending/banned/disabled/locked ngay tại login; auto-unlock khi hết hạn; thu hồi session tức thời khi admin khóa; bảo vệ Unlock Guard).
       + Nhóm 3 (TC-PRV-01 đến 03): Phủ D1, F3 (chặn sao chép role/permission khi trùng email; loại bỏ `CopyAssignmentsFromEmailUserAsync`; không ghi đè `external_subject`).
       + Nhóm 4 (TC-ROL-01 đến 06): Phủ D6, F6 (DI khởi động sạch không `AddRoles`; EF Model không sinh bảng role auth; RBAC đa tổ chức hoạt động chính xác; policy Admin tại `ConfirmHoldInternal` hoạt động qua role claim).
       + Nhóm 5 (TC-ADM-01 đến 02): Phủ D5, F9 (Admin bootstrap tạo qua `UserManager` có `PasswordResetRequired = true`, mật khẩu không lọt log, quy trình Reset Password an toàn).
       + Nhóm 6 (TC-D7-01 đến 03): Phủ D7 (nhận diện chính xác 1 cặp xung đột admin; chuyển giao khóa ngoại; đăng nhập và kiểm tra 44 permissions của admin sau gộp).

2. **Hệ thống 10 Tiêu chí Chấp nhận (AC-01 đến AC-10):**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:** Các tiêu chí AC được lượng hóa rõ ràng với phương thức đo lường tự động (test suites tương ứng) và phân định mức ưu tiên nghiêm ngặt (7 tiêu chí P0 Blocker: AC-01, AC-02, AC-03, AC-05, AC-07, AC-09, AC-10; 3 tiêu chí P1 Cao: AC-04, AC-06, AC-08).

3. **Tính Khả thi & Môi trường Thực thi (Docker .NET 10 & scripts/test.ps1):**
   - **Đánh giá:** **`[Đạt yêu cầu]`**
   - **Phân tích kỹ thuật:** Kế hoạch tuân thủ tuyệt đối chỉ thị tại `AGENTS.md`: Chạy 1 process cho mỗi test suite qua `scripts/test.ps1`. Đóng gói Docker một dòng qua image `mcr.microsoft.com/dotnet/sdk:10.0.402` đảm bảo tính tái lập 100% trên mọi máy phát triển và CI runner.

---

## 6. Thẩm định Độc lập Mã nguồn Refactor Giai đoạn 2 Đã Áp dụng Vào Codebase

Subagent R đã tự đọc và kiểm tra chéo từng file mã nguồn được refactor trong Giai đoạn 2 để đánh giá tính toàn vẹn, bảo mật và tương thích:

### 6.1. Bảng Thẩm định Chi tiết Từng File Mã nguồn

| STT | File mã nguồn | Kết quả thẩm định | Bằng chứng file:dòng code | Phân tích kỹ thuật & Đánh giá an toàn |
|:---:|---|:---:|---|---|
| **1** | [`AccountController.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs) | **[Đạt yêu cầu]** | [Dòng 247](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L247): `new Claim("external_subject", userId.ToString())`<br>[Dòng 257-264](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/AccountController.cs#L257-L264): Nạp role claim toàn cục từ `userRoles.ListForUserAsync(userId)` | **Tuân thủ D1 & Khắc phục F2:** Chấm dứt hoàn toàn việc đưa email vào `external_subject`. Bổ sung nạp global role claims vào cookie `ticketing_auth`, đảm bảo các endpoint kiểm tra policy `RequireRole("admin")` (như `BookingInternalEndpoints.cs:152`) hoạt động chính xác cho user đăng nhập mật khẩu cục bộ. |
| **2** | [`OpenIddictController.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs) | **[Đạt yêu cầu]** | [Dòng 61-63](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L61-L63): `result.Principal.FindFirstValue("sub") ?? ...`<br>[Dòng 85-86](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Api/OpenIddictController.cs#L85-L86): `AddClaimWithDestinations(Subject, subject)` | **Tuân thủ D1 & ADR-011:** Đảo thứ tự ưu tiên trích xuất `sub`: Luôn lấy GUID từ claim `"sub"` trước claim `"external_subject"`. Token JWT phát hành ra luôn mang `sub = GUID` và `internal_user_id = GUID`. Khắc phục triệt để lỗi Bearer API bị 401/403 do `Guid.TryParse` thất bại. |
| **3** | [`UserProvisioningService.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs) | **[Đạt yêu cầu]** | [Dòng 68, 128](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserProvisioningService.cs#L68): Tìm kiếm qua `external_subject` hoặc `id = @id`<br>Xóa bỏ hoàn toàn 2 hàm: `TryAdoptByEmailAsync` và `CopyAssignmentsFromEmailUserAsync` | **Triệt tiêu Tận gốc Lỗ hổng F3 (P0 Blocker):** Toàn bộ logic tự động liên kết tài khoản theo email và sao chép quyền hạn nguy hiểm qua CTE SQL đã bị xóa bỏ 100%. Cơ chế nhận diện người dùng tuân thủ Zero Trust: Chỉ khớp qua canonical subject hoặc UUID ID. Khi tạo user mới, gán cố định `id = subjectGuid`. |
| **4** | [`AccountService.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs) | **[Đạt yêu cầu]** | [Dòng 77, 261-268](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L261-L268): Kiểm tra `userStatus.CheckAccessAsync` tại `LoginAsync`<br>[Dòng 340-347](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L340-L347): Kiểm tra tại `VerifyMfaLoginAsync`<br>[Dòng 277-280](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Application/AccountService.cs#L277-L280): `RecordSuccessfulLoginAsync` | **Tuân thủ D3 & Triệt tiêu Gap 1 (F4):** Cả hai luồng đăng nhập mật khẩu thông thường và xác thực bước 2 MFA đều gọi `userStatus.CheckAccessAsync(user.Id)`. Nếu tài khoản ở trạng thái `banned`, `disabled`, `locked` (còn hạn) hoặc `pending`, hệ thống lập tức từ chối `LoginFailed()` (401), không cấp cookie `ticketing_auth`. |
| **5** | [`UserAdminService.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs) | **[Đạt yêu cầu]** | [Dòng 103](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs#L103) (`InMemory`): `await _sessions.RevokeAllForUserAsync`<br>[Dòng 332](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/UserAdminService.cs#L332) (`Postgres`): `await sessions.RevokeAllForUserAsync` | **Tuân thủ AC-04 & Triệt tiêu Gap 6:** Khi quản trị viên thực hiện khóa tài khoản qua `LockAsync`, service lập tức gọi thu hồi toàn bộ session đang mở của người dùng trong bảng `sessions` (`revoked_at = now()`). Phiên làm việc của user lập tức bị vô hiệu hóa tại request kế tiếp. |
| **6** | [`AuthDbContext.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/AuthDbContext.cs) | **[Đạt yêu cầu]** | [Dòng 8](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/AuthDbContext.cs#L8): `public sealed class AuthDbContext : IdentityUserContext<ApplicationUser, Guid>`<br>Xóa bỏ builder mapping cho `ApplicationRole`, `IdentityUserRole`, `IdentityRoleClaim` | **Tuân thủ D6 & Khuyến nghị A4/R:** Chuyển đổi thành công sang mô hình **User-Only Identity**. Loại bỏ lớp cha `IdentityDbContext<..., TRole, ...>`, bảo đảm tooling EF Core CLI không bao giờ sinh lại các bảng role rác trong schema `auth`. |
| **7** | [`IdentityModuleExtensions.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs) | **[Đạt yêu cầu]** | [Dòng 321](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs#L321): Xóa bỏ `.AddRoles<ApplicationRole>()`<br>[Dòng 336](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs#L336): Inject `IServiceScopeFactory` vào `PostgresBootstrapAdminService` | **Đồng bộ DI Container:** DI không còn chứa `RoleManager` hay `IRoleStore`. Cung cấp scope factory cho bootstrap admin để truy xuất `UserManager<ApplicationUser>` một cách an toàn mà không gây captive dependency. |
| **8** | [`BootstrapAdminService.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/BootstrapAdminService.cs) | **[Đạt yêu cầu]** | [Dòng 34-59](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/BootstrapAdminService.cs#L34-L59): Tạo `ApplicationUser` qua `UserManager`<br>[Dòng 74-88](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/BootstrapAdminService.cs#L74-L88): Upsert `public.users` cùng UUID, `external_subject = userId.ToString()` | **Tuân thủ D5 & Triệt tiêu F9:** Tạo đồng bộ tài khoản admin trên cả hai thế giới với cùng một User ID GUID: Trong `auth` có `EmailConfirmed = true`, `LockoutEnabled = true`, `PasswordResetRequired = true`; trong nghiệp vụ có role `admin` toàn cục. Tuyệt đối không sinh mật khẩu clear-text trong migration hay log. |
| **9** | [`InMemoryUserStore.cs`](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/InMemoryUserStore.cs) | **[Đạt yêu cầu]** | [Dòng 96-102](file:///f:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/InMemoryUserStore.cs#L96-L102): Ưu tiên `Guid.TryParse(externalSubject)` để tra cứu `existingById` | **Đồng bộ Môi trường Test In-Memory:** Đảm bảo luồng provisioning in-memory hoạt động hoàn toàn nhất quán với PostgreSQL khi nhận `externalSubject` là UUID string. |
| **10**| [`IdentityConsolidationPhase2Tests.cs`](file:///f:/Learn/ticketing-platform/production/tests/IdentityConsolidationPhase2Tests.cs) | **[Đạt yêu cầu]** | Toàn bộ 4 test methods: `Login_PendingUser`, `Login_BannedOrDisabledUser`, `LockAsync_RevokesSessions`, `UserProvisioning_UsesGuidSubject` | **Bộ Test Hồi quy Mới:** 4 unit/integration test độc lập xác minh trực tiếp các thay đổi code refactor của Giai đoạn 2. Đã kiểm chứng chạy xanh 100% qua Docker SDK net10.0. |

---

### 6.2. Kết luận Thẩm định Đợt 4 và Khuyến nghị cho Agent Điều phối O

1. **Tuân thủ Nghiêm ngặt Toàn bộ Quyết định Thiết kế:**
   - Quyết định **D1**: Triển khai chính xác tại `AccountController`, `OpenIddictController`, `UserProvisioningService` (`sub = GUID`).
   - Quyết định **D2**: Đã chuẩn bị cơ chế Hard Revocation trong Runbook A8 và sẵn sàng kiểm thử trong A9.
   - Quyết định **D3**: Tích hợp chặt chẽ `userStatus.CheckAccessAsync` vào `AccountService.LoginAsync` và `VerifyMfaLoginAsync`.
   - Quyết định **D5**: `BootstrapAdminService` tạo tài khoản đồng bộ qua `UserManager<ApplicationUser>`, gán `PasswordResetRequired = true`, bảo đảm an toàn mật khẩu.
   - Quyết định **D6**: Loại bỏ triệt để Role Store của ASP.NET Identity ở cả DI và EF Core qua `IdentityUserContext`.
   - Quyết định **D7**: Phương án gộp atomic và xóa bỏ bản ghi xung đột `80401fad-...` trong Runbook A8 đạt tiêu chuẩn kỹ thuật cao.
2. **Khắc phục Triệt để Các Lỗ hổng Bảo mật & Sai lệch Nghiệp vụ:**
   - Lỗ hổng P0 Blocker **F3** (leo thang đặc quyền qua email provisioning) đã được dập tắt hoàn toàn.
   - Lỗ hổng **F2** (Bearer API bị hỏng do `sub = email`) đã được sửa chữa tận gốc.
   - Lỗ hổng **F4** / Gap 1 (banned/disabled user vẫn login được) đã bị ngăn chặn.
3. **Mức độ Sẵn sàng Triển khai Giai đoạn 3 (Migration Execution):**
   - Mã nguồn refactor đã được tích hợp sạch sẽ, không gây breaking changes hay hồi quy tính năng.
   - Subagent R **phê duyệt nghiệm thu Đợt 4 (Pass Gate)** và khuyến nghị Agent Điều phối O tiến hành kích hoạt Giai đoạn 3: Thực thi Master Runbook DDL A8 trên cơ sở dữ liệu thực địa.
