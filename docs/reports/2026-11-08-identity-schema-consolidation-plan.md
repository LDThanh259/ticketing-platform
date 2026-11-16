# Báo cáo Identity: hiện trạng, kế hoạch hợp nhất schema và phân chia công việc cho agent

- Ngày rà soát: 08/11/2026
- Trạng thái: **đề xuất, chưa triển khai migration**
- Phiên bản: 2 (viết lại từ bản 1; các phần đánh dấu *[Đề xuất mới]* là nội dung bổ sung chưa có trong bản 1 và chưa được xác minh bằng code hay dữ liệu)

---

## 0. Tóm tắt điều hành

**Hiện trạng.** Module Identity chạy hai mô hình persistence trong cùng một cấu hình PostgreSQL: ASP.NET Identity/OpenIddict trong schema `auth`, và user/RBAC nghiệp vụ trong các bảng không chỉ định schema (dự kiến là `public`). Ba tên bảng trùng nhau: `users`, `roles`, `user_roles`. Chưa có cơ chế nào được xác nhận để bảo đảm dữ liệu của từng cặp đồng nhất.

**Đề xuất.** Hợp nhất về một schema `identity` với một bảng `identity.users` và một bộ RBAC `identity.roles`/`identity.user_roles` dựa trên mô hình nghiệp vụ hiện có. ASP.NET Identity tiếp tục quản lý credentials/MFA, OpenIddict tiếp tục quản lý OAuth/OIDC.

**Ba rủi ro lớn nhất.**
1. Token cục bộ có thể dùng email làm `sub` (trái contract UUID của ADR-011): đổi hoặc tái sử dụng email có thể làm đổi hoặc chiếm định danh.
2. Hai cơ chế trạng thái độc lập (trạng thái nghiệp vụ và lockout của ASP.NET Identity): gộp sai có thể làm mất ban/disable hoặc vô tình mở khóa.
3. Logic provisioning nhận user theo email và sao chép role/permission từ user cùng email: nếu hợp nhất bằng email đơn lẻ có thể gộp nhầm quyền.

**Điều kiện tiên quyết bắt buộc trước mọi migration.** Đo dữ liệu thật (số dòng, mồ côi, lệch email, dữ liệu role ở `auth`, `search_path`, kích thước bảng) và chốt quy tắc `sub`. Hiện cả hai chưa được thực hiện.

**Bước tiếp theo.** Chạy giai đoạn 0 (khảo sát chỉ đọc) theo phần 11, do các agent thực hiện song song, kết quả được người chịu trách nhiệm duyệt trước khi sang giai đoạn thiết kế.

---

## 1. Thuật ngữ

| Thuật ngữ | Nghĩa trong báo cáo |
|---|---|
| Mô hình auth | `AuthDbContext`, schema `auth`: `ApplicationUser`, `ApplicationRole`, bảng ASP.NET Identity và OpenIddict |
| Mô hình nghiệp vụ | `IdentityDbContext`: `UserEntity`, `RoleEntity`, RBAC, sessions, organizations, audit, outbox; bảng không chỉ định schema, dự kiến `public` |
| Schema đích | `identity` |
| Hợp nhất schema | Chuyển bảng về cùng schema/context/migration |
| Hợp nhất dữ liệu | Quyết định bản ghi nào là cùng một người, gộp trạng thái, role, tham chiếu |
| Expand/contract | Thêm cấu trúc mới song song, chuyển dần đọc/ghi, rồi mới xóa cấu trúc cũ |

---

## 2. Phạm vi và giới hạn bằng chứng

**Đã rà soát (bản 1):** mã nguồn, mapping EF Core, migration trong repo, đăng ký DI, luồng đăng ký/đăng nhập/session, RBAC, provisioning, bootstrap admin, đồng bộ Notification.

**Chưa thực hiện:** kết nối database đang chạy; đo số dòng, bản ghi mồ côi, email lệch, dữ liệu role ở `auth`, kích thước bảng, thời gian khóa migration; thay đổi code/database; chạy backend test. Các SQL ở phần 9 là mẫu chỉ đọc, **chưa chạy trên database thực tế** và tên cột là giả định cần đối chiếu với mapping.

Ba mức độ tin cậy dùng xuyên suốt:

- **Đã xác nhận:** thể hiện trực tiếp trong code hoặc migration.
- **Nguy cơ:** hậu quả có thể xảy ra, chưa phải sự cố quan sát được ở production.
- **Cần đo:** chỉ xác nhận được bằng kiểm tra môi trường triển khai.

---

## 3. Kiến trúc hiện tại

| Phạm vi | Mô hình auth | Mô hình nghiệp vụ |
|---|---|---|
| Context | `AuthDbContext` | `IdentityDbContext` |
| User | `auth.users` / `ApplicationUser` | `users` / `UserEntity` |
| Role | `auth.roles` / `ApplicationRole` | `roles` / `RoleEntity` |
| Gán role | `auth.user_roles`: user + role | `user_roles`: user + role + tổ chức + người gán |
| Credentials | Password hash, security/concurrency stamp | Không có password hash trong model user đã rà soát |
| Hồ sơ | Email, phone, username | Email, display name |
| Trạng thái | Email confirmed, lockout, access failed count | Pending/active/locked/banned/disabled, thời hạn/lý do khóa, phiên bản dòng |
| Phân quyền | Store chuẩn ASP.NET Identity | Permissions, role permissions, user permissions, phạm vi tổ chức |
| Liên quan | User claims/logins/tokens, role claims, bốn bảng OpenIddict | Sessions, organizations, organization members, audit logs, outbox events, cutover state |

- Runtime đăng ký hai context qua `ConnectionStrings:Postgres`; mỗi context có migration riêng.
- Factory design-time của auth hỗ trợ thêm `IDENTITY_AUTH_DB` và `IDENTITY_DB`: phải kiểm tra công cụ vận hành có nhắm cùng database hay không.
- ADR-011 chủ động quy định đăng ký ghi `auth.users` và `public.users` cùng UUID trong một transaction, và coi RBAC nghiệp vụ là nguồn quyết định quyền cuối cùng (không dựa vào role ASP.NET Identity hay role claim). Hai mô hình là **di sản thiết kế có chủ đích**, nhưng chưa có bằng chứng cần giữ hai nguồn user lâu dài.

---

## 4. Luồng đọc/ghi thực tế (đã xác nhận)

| Luồng | Hành vi |
|---|---|
| Đăng ký | `UserManager` tạo auth user, rồi insert user nghiệp vụ cùng ID ở trạng thái pending; gán role customer ở RBAC nghiệp vụ, trong transaction của auth context |
| Xác nhận email | Xác nhận auth user bằng `UserManager`, rồi update user nghiệp vụ sang active trong transaction |
| Đăng nhập mật khẩu | Tìm auth user theo normalized email; kiểm email confirmed, lockout, password, failed count, MFA |
| Cookie đăng nhập | `sub` là user GUID, nhưng `external_subject` được đặt bằng email |
| Phát token OIDC | Controller ưu tiên `external_subject` làm token `sub`; với cookie local hiện tại giá trị đó là email; GUID đi riêng trong `internal_user_id` |
| Tạo session BFF | Đọc token `sub`, provisioning theo subject/email, kiểm trạng thái nghiệp vụ, lưu session |
| Hồ sơ/quản trị user | Đọc và cập nhật bảng user nghiệp vụ; update email không cập nhật auth normalized email (trong phương thức đã rà soát) |
| Lock/ban/disable | Cập nhật trạng thái nghiệp vụ; kiểm tra ở BFF, tách khỏi lockout ASP.NET Identity |
| Quản trị role/gán role | SQL trên roles/user_roles nghiệp vụ |
| Tính permission | Permission cache lấy role assignment, role permission, user allow/deny; có kiểm tra phạm vi tổ chức |
| Bootstrap admin | Tạo/nhận user nghiệp vụ, gán role admin nghiệp vụ; **không tạo credentials auth** |
| Import Keycloak | Đọc user nghiệp vụ và auth user riêng; ghi auth user, reset event, có bước đối soát hai nguồn |
| Replay hồ sơ sang Notification | Đọc từ `UserManager<ApplicationUser>`, tức nguồn auth |

Chưa tìm thấy lời gọi nghiệp vụ tới `RoleManager`, `AddToRoleAsync`, `GetRolesAsync` hay SQL trực tiếp trên `auth.roles`/`auth.user_roles`. Điều này **chưa chứng minh** các bảng đó rỗng: có thể có dữ liệu lịch sử, công cụ ngoài repo, hoặc hành vi framework cần kiểm tra.

---

## 5. Vấn đề và tác động

### 5.1 Tiêu chí ưu tiên *[Đề xuất mới]*

- **Cao:** có thể gây sai quyền, chiếm/lộn định danh, hoặc mất dữ liệu ban/khóa; hoặc chặn cutover an toàn.
- **Vừa:** tăng chi phí bảo trì hoặc nguy cơ sai dữ liệu nhưng có thể phát hiện qua đối soát.
- **Thấp:** thẩm mỹ, đặt tên, dọn dẹp.

### 5.2 Danh sách phát hiện

| ID | Mức | Phát hiện | Tác động / việc cần làm |
|---|---|---|---|
| F1 | Cao | Email nghiệp vụ và email đăng nhập cập nhật độc lập | Admin thấy email mới nhưng login/reset vẫn dùng email auth; cần quy trình đổi email có xác minh |
| F2 | Cao | Token local có thể dùng email làm `sub`, trái contract UUID của ADR-011 | Email đổi hoặc bị tái sử dụng làm đổi/chiếm định danh; cần chuẩn hóa và xử lý token/session cũ |
| F3 | Cao | Provisioning nhận user theo email và sao chép role/permission từ user cùng email | Không dùng email đơn lẻ để tự động hợp quyền; phải xác minh quan hệ tài khoản trước |
| F4 | Cao | Trạng thái nghiệp vụ và lockout auth là hai cơ chế riêng | Không được mất ban/disable hay vô tình mở khóa khi gộp; cần một quy tắc đánh giá quyền đăng nhập duy nhất. Cần xác nhận mọi đường vào (refresh token, API dùng token còn hạn), không chỉ bước tạo session BFF |
| F5 | Vừa | Hai bảng user trùng trường, hai bộ migration | Nhiều nơi phải sửa, đối soát, bảo trì |
| F6 | Vừa | Hai bộ roles/user_roles, nghiệp vụ chỉ dùng một bộ | Dấu hiệu dư thừa ở auth; cần kiểm tra dữ liệu/dependency trước khi bỏ |
| F7 | Vừa | SQL trực tiếp dùng tên bảng không có schema | Đổi mapping EF không đổi đích SQL; `search_path` có thể đưa truy vấn vào sai bảng |
| F8 | Vừa | Replay Notification đọc nguồn auth, hồ sơ quản trị đọc nguồn nghiệp vụ | Có thể phát lại email khác email đang hiển thị; cần một nguồn hồ sơ sau migration |
| F9 | Vừa *[Đề xuất mới]* | Bootstrap admin không tạo credentials auth | Sau hợp nhất, user admin có thể thành user không đăng nhập được; cần quyết định cách đăng nhập |

Lưu ý: BFF đã kiểm tra trạng thái nghiệp vụ khi tạo session. Không kết luận mọi user bị ban đều vào được hệ thống chỉ vì `LoginAsync` không đọc trạng thái nghiệp vụ.

---

## 6. Kiến trúc đích đề xuất

### 6.1 Một user, một nguồn quyền

- `identity.users` chứa trường chuẩn ASP.NET Identity và trường nghiệp vụ cần giữ; một entity user duy nhất dựa trên `ApplicationUser`; bỏ entity/bảng user nghiệp vụ song song sau chuyển đổi.
- RBAC đích giữ ID, scope, version, org assignment, người gán, thời điểm gán, allow/deny hiện có.
- ASP.NET Identity không cần sở hữu role store nếu ứng dụng chỉ dùng RBAC riêng. **Giả thuyết cần kiểm chứng:** bỏ `.AddRoles<ApplicationRole>()` và chuyển sang user-only Identity, giữ user claims/logins/tokens cần thiết. Phải rà dependency (`[Authorize(Roles=...)]`, policy theo role, role claim trong token, thư viện ngoài) trước khi quyết định. Không chỉ bỏ DI mà để model sinh lại role tables.
- OpenIddict giữ ứng dụng, scope, authorization, token store; không gộp vào role nghiệp vụ.
- Một context Identity đích và một chủ thể sở hữu migration cho bảng của module. Có thể giữ tên `AuthDbContext`; không cần đổi tên lớp chỉ vì đổi schema.

### 6.2 Quy tắc định danh và dữ liệu

| Dữ liệu | Quy tắc đề xuất |
|---|---|
| User ID | Giữ nguyên khi hai bảng cùng ID; không tạo lại UUID |
| Cùng email, khác ID | Đưa vào danh sách xung đột; xác minh và lập mapping rõ ràng trước khi cập nhật mọi tham chiếu |
| Chỉ có ở một bên *[Đề xuất mới]* | Chỉ ở nghiệp vụ: user không đăng nhập được, quyết định có tạo credentials/mời đặt mật khẩu hay giữ như user nội bộ. Chỉ ở auth: xác định có phải tài khoản thử nghiệm/import, rồi tạo bản ghi nghiệp vụ hoặc vô hiệu hóa |
| Chuẩn hóa email *[Đề xuất mới]* | Quy tắc so khớp phải ghi rõ (trim, lowercase invariant, Unicode normalization) và dùng thống nhất cho đối soát và `NormalizedEmail` |
| `sub` trong token *[Đề xuất mới]* | `sub` = user GUID ổn định. Email chỉ là claim thông tin. Cần kế hoạch cho token/session đã phát hành mang `sub` = email |
| Trạng thái *[Đề xuất mới]* | Một trường trạng thái nghiệp vụ là nguồn sự thật; lockout của Identity chỉ là cơ chế phụ trợ (chống dò mật khẩu). Quy tắc: đăng nhập được nếu và chỉ nếu trạng thái nghiệp vụ cho phép **và** không đang lockout |
| Role cũ ở `auth` | Nếu có dữ liệu, đối chiếu với RBAC nghiệp vụ; không tự động chuyển thành quyền |

Mapping trạng thái đề xuất (cần chủ sở hữu duyệt):

| Trạng thái nghiệp vụ | Email confirmed | Cho đăng nhập | Ghi chú |
|---|---|---|---|
| pending | false | Không | Chờ xác nhận email |
| active | true | Có | Trừ khi đang lockout |
| locked | bất kỳ | Không đến hết hạn | Giữ lý do/thời hạn |
| banned | bất kỳ | Không | Không tự mở khóa khi gộp |
| disabled | bất kỳ | Không | Không tự mở khóa khi gộp |

---

## 7. Hạng mục kỹ thuật phải xử lý khi migration *[Đề xuất mới]*

1. **Tham chiếu tới user ID:** sessions, audit logs, outbox, organization members, user permissions, cutover state; kiểm tra khóa ngoại, kiểu dữ liệu, và dữ liệu đã phát hành ra ngoài (event outbox mang `sub`/email cũ).
2. **Schema và quyền:** tạo schema `identity`, grant cho role ứng dụng, kiểm tra `search_path` ở connection string/role DB; chuyển mọi SQL trực tiếp sang tên đầy đủ có schema.
3. **Lịch sử migration EF:** quyết định bảng `__EFMigrationsHistory` của hợp nhất nằm ở đâu; không để hai context cùng ghi một lịch sử khác nhau.
4. **Chuyển bảng:** ưu tiên `ALTER TABLE ... SET SCHEMA` (chỉ đổi metadata, khóa ngắn) cho bảng nhận nguyên; chỉ copy dữ liệu khi cần gộp. Đo thời gian khóa trên bản sao.
5. **Chạy song song (expand/contract):** thêm cột/bảng đích, dual-write có kiểm soát, chuyển đọc, rồi mới bỏ cấu trúc cũ; có điểm quay lại ở mỗi bước.
6. **Công cụ vận hành và import:** import Keycloak, seeding, bootstrap admin, replay Notification, script design-time phải trỏ vào mô hình mới.
7. **Token và session cũ:** quyết định thu hồi hay giữ tương thích trong khoảng chuyển tiếp.

---

## 8. Lộ trình đề xuất theo giai đoạn *[Đề xuất mới]*

| Giai đoạn | Mục tiêu | Đầu ra | Tiêu chí go/no-go để sang giai đoạn sau | Rollback |
|---|---|---|---|---|
| 0. Khảo sát chỉ đọc | Đo dữ liệu, rà code còn thiếu | Báo cáo đo, danh sách xung đột, danh sách SQL trực tiếp, kết quả rà dependency role | Mọi mục "Cần đo" có số liệu; không còn ẩn số về `search_path` | Không cần (chỉ đọc) |
| 1. Quyết định thiết kế | Chốt quy tắc `sub`, trạng thái, email, role, xử lý admin bootstrap | ADR mới/sửa ADR-011, mapping trạng thái, quy tắc email | Chủ sở hữu duyệt các quyết định ở phần 10 | Không cần |
| 2. Chuẩn bị (expand) | Tạo schema/bảng/cột đích, sửa SQL có schema, thêm kiểm thử | Migration có thể đảo, test xanh | Test đạt; migration chạy trên bản sao dữ liệu thật | Đảo migration |
| 3. Chuyển dữ liệu | Gộp bản ghi theo mapping đã duyệt | Dữ liệu ở bảng đích, báo cáo đối soát | Đối soát đạt tiêu chí phần 9 (mồ côi = 0, xung đột đã giải quyết) | Giữ bảng cũ nguyên vẹn, chuyển đọc về cũ |
| 4. Chuyển đọc/ghi | Chuyển ứng dụng sang mô hình đích, chuẩn hóa `sub` | Ứng dụng đọc/ghi một nguồn | Smoke test đăng ký/đăng nhập/MFA/OIDC/ban; không tăng lỗi | Cờ cấu hình quay về nguồn cũ |
| 5. Thu gọn (contract) | Bỏ bảng/entity/DI dư thừa | Schema sạch | Sau thời gian quan sát đã thống nhất, không còn truy cập bảng cũ | Backup trước khi xóa |

---

## 9. SQL đối soát mẫu (chỉ đọc, **chưa chạy**) *[Đề xuất mới]*

Giả định tên cột; phải đối chiếu mapping thực tế trước khi chạy. Chạy trên bản sao hoặc replica chỉ đọc.

```sql
-- 9.1 Bảng nào tồn tại ở schema nào
SELECT table_schema, table_name
FROM information_schema.tables
WHERE table_name IN ('users','roles','user_roles')
ORDER BY table_name, table_schema;

-- 9.2 Số dòng mỗi bên
SELECT 'auth.users' AS t, count(*) FROM auth.users
UNION ALL SELECT 'public.users', count(*) FROM public.users
UNION ALL SELECT 'auth.roles', count(*) FROM auth.roles
UNION ALL SELECT 'public.roles', count(*) FROM public.roles
UNION ALL SELECT 'auth.user_roles', count(*) FROM auth.user_roles
UNION ALL SELECT 'public.user_roles', count(*) FROM public.user_roles;

-- 9.3 User chỉ có ở một bên (theo ID)
SELECT 'only_auth' AS side, a.id FROM auth.users a
LEFT JOIN public.users p ON p.id = a.id WHERE p.id IS NULL
UNION ALL
SELECT 'only_business', p.id FROM public.users p
LEFT JOIN auth.users a ON a.id = p.id WHERE a.id IS NULL;

-- 9.4 Cùng ID nhưng email lệch (so khớp theo quy tắc chuẩn hóa đã chốt)
SELECT a.id, a.email AS auth_email, p.email AS business_email
FROM auth.users a JOIN public.users p ON p.id = a.id
WHERE lower(btrim(a.email)) <> lower(btrim(p.email));

-- 9.5 Cùng email, khác ID (xung đột cần xác minh thủ công)
SELECT a.id AS auth_id, p.id AS business_id, a.email
FROM auth.users a JOIN public.users p
  ON lower(btrim(a.email)) = lower(btrim(p.email)) AND a.id <> p.id;

-- 9.6 Email trùng sau chuẩn hóa trong cùng một bên
SELECT lower(btrim(email)) AS e, count(*) FROM auth.users GROUP BY 1 HAVING count(*) > 1;
SELECT lower(btrim(email)) AS e, count(*) FROM public.users GROUP BY 1 HAVING count(*) > 1;

-- 9.7 Dữ liệu role ở auth (kiểm chứng giả thuyết "bảng dư thừa")
SELECT count(*) FROM auth.user_roles;

-- 9.8 Trạng thái nghiệp vụ không cho đăng nhập nhưng auth không bị khóa
-- (cần điều chỉnh tên cột trạng thái và lockout theo mapping)
```

Tiêu chí đạt trước cutover (đề xuất): 9.3 = 0 dòng chưa có quyết định xử lý; 9.5 = 0 dòng chưa xác minh; 9.4 mọi dòng đã có quy tắc chọn email; 9.6 = 0; 9.7 đã có kết luận (rỗng, hoặc đã đối chiếu từng dòng).

---

## 10. Quyết định cần chủ sở hữu duyệt *[Đề xuất mới]*

| # | Quyết định | Phương án | Người duyệt | Hạn |
|---|---|---|---|---|
| D1 | Contract `sub` | GUID (khuyến nghị) / email | Chủ sở hữu Identity + BFF | Trước giai đoạn 2 |
| D2 | Xử lý token/session cũ | Thu hồi / giữ tương thích có hạn | Chủ sở hữu Identity + bảo mật | Trước giai đoạn 4 |
| D3 | Nguồn sự thật cho trạng thái đăng nhập | Trạng thái nghiệp vụ + lockout (đề xuất) | Chủ sở hữu Identity | Trước giai đoạn 2 |
| D4 | Quy trình đổi email có xác minh | Thiết kế mới | Chủ sở hữu Identity + sản phẩm | Trước giai đoạn 4 |
| D5 | Đăng nhập của admin bootstrap | Tạo credentials / mời đặt mật khẩu / đăng nhập ngoài | Bảo mật | Trước giai đoạn 3 |
| D6 | Bỏ role store của ASP.NET Identity | Có / không (sau rà dependency) | Chủ sở hữu Identity | Sau giai đoạn 0 |
| D7 | Xử lý cặp cùng email khác ID | Từng ca, do người phụ trách xác minh | Chủ sở hữu dữ liệu | Giai đoạn 3 |

(Người duyệt và hạn là gợi ý; cần điền tên cụ thể.)

---

## 11. Kế hoạch kiểm thử *[Đề xuất mới]*

Bộ dữ liệu mẫu phải có: user ở cả hai bên cùng ID; user chỉ ở một bên; cùng email khác ID; email lệch hoa/thường; user pending/locked/banned/disabled; user có và không có credentials; user có MFA; user admin bootstrap; token cũ mang `sub` = email.

Kịch bản: đăng ký, xác nhận email, đăng nhập mật khẩu, MFA, phát token, tạo session BFF, refresh token, đổi email, ban rồi đăng nhập lại, gán/gỡ role, tính permission theo tổ chức, import Keycloak, replay Notification, chạy và đảo migration trên bản sao.

---

## 12. Phân chia công việc cho agent

### 12.1 Nguyên tắc chung

- **Giai đoạn 0 chỉ đọc:** agent không sửa code, không chạy migration, không ghi database.
- Agent không kết nối database thật nếu chưa được cấp quyền chỉ đọc; nếu không có, agent soạn runbook/SQL để người vận hành chạy và nhận kết quả sau.
- Mọi kết luận phải kèm bằng chứng: `đường/dẫn/file:dòng` hoặc kết quả truy vấn; gán nhãn **Đã xác nhận / Nguy cơ / Cần đo**.
- Mỗi agent ghi đầu ra vào `docs/identity-merge/<mã-agent>.md` và không sửa file của agent khác.
- Không suy diễn: nếu không tìm thấy, ghi "không tìm thấy trong phạm vi đã tìm" kèm phạm vi.

### 12.2 Phân công

| Mã | Agent | Nhiệm vụ | Đầu vào | Đầu ra | Phụ thuộc |
|---|---|---|---|---|---|
| A1 | Rà SQL trực tiếp | Tìm mọi SQL/raw query/Dapper/`FromSql`/`ExecuteSql` và tên bảng không có schema; liệt kê file, dòng, bảng đích | Repo | Bảng "điểm truy cập bảng" kèm đề xuất sửa | Không |
| A2 | Rà `sub`/OIDC/token | Lần theo `external_subject`, `sub`, `internal_user_id` từ cookie → controller OpenIddict → BFF; liệt kê nơi đọc `sub` và giả định email/GUID | Repo | Sơ đồ luồng + danh sách nơi phụ thuộc, phương án chuẩn hóa | Không |
| A3 | Rà trạng thái và lockout | Lập bản đồ mọi nơi kiểm trạng thái nghiệp vụ và lockout; xác định đường vào nào (login, refresh, API trực tiếp) không kiểm | Repo | Ma trận đường vào × kiểm tra + khoảng hở | Không |
| A4 | Rà role/RBAC dependency | Tìm mọi `[Authorize(Roles)]`, policy theo role, role claim, `RoleManager`, `AddRoles`, thư viện ngoài dùng role Identity; kết luận bỏ role store có an toàn không | Repo | Kết luận có bằng chứng cho D6 | Không |
| A5 | Rà tham chiếu và migration | Liệt kê mọi bảng/cột tham chiếu user ID, khóa ngoại, history của hai context, factory design-time và biến môi trường | Repo + migration | Sơ đồ phụ thuộc, kế hoạch history | Không |
| A6 | Runbook đo dữ liệu | Hoàn thiện SQL mục 9 theo mapping thật, thêm truy vấn kích thước bảng, `search_path`, lock; soạn hướng dẫn chạy chỉ đọc | Mapping EF + mục 9 | Bộ SQL đã kiểm cú pháp + mẫu báo cáo kết quả | Mapping từ A5 (có thể song song và cập nhật sau) |
| A7 | Rà vận hành/seeding | Rà bootstrap admin, import Keycloak, replay Notification, seeding, script vận hành; xác định chúng đọc/ghi mô hình nào | Repo + scripts | Bảng công cụ × mô hình × thay đổi cần làm | Không |
| A8 | Thiết kế migration | Từ kết quả A1–A7: thiết kế expand/contract, entity/ mapping đích, thứ tự, cách đảo | Đầu ra A1–A7 + quyết định D1–D7 | Bản thiết kế migration + rủi ro khóa bảng | Sau A1–A7 và giai đoạn 1 |
| A9 | Kế hoạch kiểm thử | Biến phần 11 thành test case/automation cụ thể, dữ liệu mẫu | Đầu ra A2, A3, A8 | Bộ test + dữ liệu mẫu | Sau A2, A3 |
| R | Agent thẩm định độc lập | Không xem quá trình tạo ra kết quả; kiểm tra lại các kết luận "Cao" bằng cách tự đọc code/số liệu, tìm mâu thuẫn giữa các báo cáo | Đầu ra mọi agent | Danh sách xác nhận/bác bỏ/thiếu bằng chứng | Sau mỗi đợt |
| O | Điều phối (người hoặc agent chính) | Giao việc, tổng hợp, cập nhật báo cáo này, chuyển quyết định D1–D7 cho người duyệt | Tất cả | Bản báo cáo cập nhật | Liên tục |

### 12.3 Thứ tự thực hiện

- **Đợt 1 (song song, chỉ đọc):** A1, A2, A3, A4, A5, A7.
- **Đợt 2:** A6 (sau khi A5 có mapping), người vận hành chạy SQL đo dữ liệu; R thẩm định kết quả đợt 1.
- **Cổng duyệt:** O tổng hợp, người chịu trách nhiệm duyệt D1–D7 dựa trên bằng chứng.
- **Đợt 3:** A8, A9 (sau cổng duyệt).
- **Đợt 4:** R thẩm định thiết kế; sau đó mới mở giai đoạn 2 (có thay đổi code/migration), với agent thực thi riêng và review bắt buộc.

### 12.4 Mẫu giao việc cho một agent (ví dụ A2)

> **Vai trò:** rà soát chỉ đọc luồng định danh `sub` trong module Identity.
> **Mục tiêu:** liệt kê mọi nơi đặt, truyền và đọc `sub`, `external_subject`, `internal_user_id`; chỉ ra nơi nào giả định `sub` là email hoặc GUID.
> **Không được:** sửa file, chạy migration, ghi database.
> **Đầu ra:** `docs/identity-merge/A2.md` gồm (1) sơ đồ luồng cookie → OpenIddict → BFF, (2) bảng nơi sử dụng: file:dòng, giá trị mong đợi, rủi ro khi `sub` đổi, (3) phương án chuẩn hóa `sub` = GUID và tác động lên token/session cũ.
> **Quy tắc bằng chứng:** mỗi kết luận gắn nhãn Đã xác nhận / Nguy cơ / Cần đo và có file:dòng; điều không tìm thấy phải nêu phạm vi đã tìm.

(Các agent khác dùng cùng khuôn: vai trò, mục tiêu, giới hạn, đầu ra, quy tắc bằng chứng.)

---

## 13. Rủi ro của chính kế hoạch *[Đề xuất mới]*

| Rủi ro | Giảm thiểu |
|---|---|
| Dữ liệu thật khác giả định, làm sai mapping | Giai đoạn 0 bắt buộc đo trước; không viết migration trước khi có số liệu |
| Agent kết luận quá mức từ việc "không tìm thấy" | Bắt buộc nêu phạm vi tìm; agent R kiểm lại |
| Thay đổi `sub` làm hỏng session/token đang chạy | Quyết định D2 trước; cờ cấu hình quay lại |
| Hợp nhất nhầm hai người khác nhau cùng email | Mọi ca cùng email khác ID xử lý thủ công theo D7 |
| Mất ban/disable khi gộp trạng thái | Quy tắc D3, kiểm thử riêng ca ban/disable, đối soát trước và sau |
| Khóa bảng gây downtime | Ưu tiên `SET SCHEMA`, đo trên bản sao, chạy ngoài giờ cao điểm |

---

## 14. Giới hạn của bản viết lại này

Bản 1 cung cấp đầy đủ đến mục 6.2 (dừng giữa bảng quy tắc định danh). Các phần đánh dấu *[Đề xuất mới]* (tiêu chí ưu tiên, mapping trạng thái, mục 7–13, hàng "chỉ có ở một bên/chuẩn hóa email/`sub`/trạng thái" ở 6.2, F9) là đề xuất của người soạn bản này, **không** dựa trên rà soát code mới; cần agent ở giai đoạn 0 xác minh trước khi coi là kết luận. Nếu bản 1 còn nội dung sau mục 6.2, cần đối chiếu và hợp nhất lại để tránh trùng hoặc mâu thuẫn.