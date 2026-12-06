# Dùng PostgreSQL trên Azure hoặc server riêng

Áp dụng khi database nằm ngoài máy chạy ứng dụng. Dùng đủ ba file theo thứ tự:
`docker-compose.yml`, `docker-compose.vps.yml`, `docker-compose.vps.external-db.yml`.
Override cuối bỏ dependency PostgreSQL local và chuyển cả API lẫn worker phát hành
vé sang cùng database bên ngoài. Không cần đổi code backend hay frontend.

Năm service thường trực trên máy ứng dụng là RabbitMQ, Redis, API, worker và Nginx.
Tổng trần RAM còn 2176 MiB; đây vẫn không phải cấu hình dành cho máy chỉ có 1 GiB RAM.
Các cấu hình media, bảo mật và giới hạn tài nguyên khác của VPS được giữ nguyên.

## Chuẩn bị database và kết nối

- Dùng PostgreSQL 16 để đồng nhất với môi trường local.
- Tạo database riêng, ví dụ `ticketing`, và user có quyền phù hợp. User chạy migration
  cần sở hữu database hoặc có quyền tương đương: bootstrap có `ALTER DATABASE ...
  SET search_path`, ngoài việc tạo schema, bảng và function. Trên Azure có thể dùng
  tài khoản quản trị server khi triển khai ban đầu; không đặt username là `postgres`
  vì production guard của ứng dụng chặn tài khoản phát triển này.
- Dùng hostname đầy đủ, ví dụ `your-server.postgres.database.azure.com`, và cổng trực
  tiếp 5432. Không dùng PgBouncer ở chế độ transaction pooling (Azure thường là cổng
  6432), vì realtime inventory dùng `LISTEN` và migration dùng session advisory lock.
- Với Azure public access, firewall chỉ cho IP outbound của máy chạy ứng dụng; thêm
  IP quản trị tạm thời nếu cần. Với private access, máy ứng dụng phải có route và DNS
  tới private endpoint/VNet. Không mở PostgreSQL cho mọi IP.
- Kết nối dùng `SSL Mode=VerifyFull`: server phải bật TLS và chứng thư phải hợp lệ với
  hostname, được container tin cậy. Với CA nội bộ, cần mount CA và cấu hình Npgsql
  `Root Certificate` trước khi deploy; không tắt xác minh để bỏ qua lỗi chứng thư.

Nếu DB cũ có dữ liệu cần giữ, backup và restore sang server mới trước khi chuyển
ứng dụng. Migration cập nhật schema và seed client/scope OpenIddict theo cấu hình;
không tự chuyển dữ liệu từ volume local.
Giữ cùng release khi backup/restore và kiểm tra số liệu trước khi mở ghi trên DB mới.

## Biến môi trường

Copy `production/.env.vps.example` thành `production/.env.vps` nếu chưa có. Giữ các
thiết lập domain, image release, QR, chứng thư, email và payment theo README VPS;
điền phần DB bằng thông tin thực của server:

```dotenv
POSTGRES_HOST=your-server.postgres.database.azure.com
POSTGRES_PORT=5432
POSTGRES_DB=ticketing
POSTGRES_USER=ticketing_admin
POSTGRES_PASSWORD='your-real-database-password'
```

`POSTGRES_HOST` bắt buộc khi dùng override này. Mật khẩu được ghép vào connection
string, nên không chứa dấu `;`, dấu nháy kép hoặc xuống dòng. Dùng single quote trong
file env để ký tự `$` không bị Compose nội suy. Không commit hoặc gửi file env có secret.
Nếu mật khẩu hiện có chứa các ký tự không hỗ trợ, cần đổi cách truyền connection
string trước khi dùng cấu hình mẫu; không thay mật khẩu server đang dùng tùy tiện.

## Chạy trên máy ứng dụng

Các lệnh Bash sau chạy từ repo root trên Linux, sau khi đã chuẩn bị image và chứng
thư như README VPS. Dùng cùng project name đang deploy; ví dụ dưới là `ticketing-vps`.
Định nghĩa helper để mọi lệnh luôn dùng đủ ba file:

```bash
dc() {
  docker compose --env-file production/.env.vps -p ticketing-vps \
    -f production/docker-compose.yml \
    -f production/docker-compose.vps.yml \
    -f production/docker-compose.vps.external-db.yml "$@"
}

dc config -q
dc up -d --no-build --wait --wait-timeout 180 redis rabbitmq
```

Chạy migration bằng connection string mới. Với stack đang hoạt động, dừng API,
worker và mọi job ghi ngoài ứng dụng trước bản backup cuối cùng; sau đó backup DB
cũ, restore sang DB mới rồi mới migrate và khởi động lại. Có thể dừng hai tiến trình
Compose bằng `dc stop backend ticket-issuance-worker`. Chỉ chạy một migration runner:

```bash
dc -f production/docker-compose.vps.maintenance.yml run --rm backend --migrate
dc up -d --no-build
dc ps
curl -fsS https://tickets.example.com/health/ready
```

Migration runner chờ các init tạo khóa/quyền volume hoàn thành. Không thêm `--no-deps`.
Override maintenance chỉ thêm cho lệnh backend tạm để tránh trùng IP tĩnh của API;
giữ `dc up` trên ba file runtime ban đầu.
API readiness kiểm tra kết nối DB thật; kiểm tra worker healthy, đăng nhập, cập nhật
ghế, thanh toán và nhận vé trước khi cho người dùng truy cập. TLS/firewall hoặc quyền
DB sai sẽ làm migration/readiness thất bại; sửa nguyên nhân rồi chạy lại.

`--migrate` phải chạy bằng image backend của release mới để tạo/cập nhật
`ticketing-bff` với callback suy ra từ `PUBLIC_URL`. API giữ startup migration tắt.
Sau deploy, chạy thêm [kiểm tra client đăng nhập](README.md#kiểm-tra-lỗi-client-đăng-nhập);
health/readiness thành công chưa xác nhận client OpenIddict đã được đăng ký.

Nếu cùng project đã có container `postgres` local từ lần deploy trước, profile không
tự dừng container đang chạy. Sau khi xác nhận dữ liệu đã chuyển và API/worker dùng
DB mới thành công, có thể dừng nó bằng `dc stop postgres`. Giữ volume `pgdata` để
phục hồi khi cần; không chạy `down -v`. Không bật `--profile local-db` hoặc `extras`
trong quy trình này, và không chỉ dùng hai file Compose cũ ở các lần cập nhật sau.

Tham khảo: [TLS Npgsql](https://www.npgsql.org/doc/security.html) và
[Docker Compose profiles](https://docs.docker.com/compose/how-tos/profiles/).

## Backup và deploy tự động

Job production trong CI dùng sẵn đủ ba file trên và script `vps/deploy.sh`; xem
[các biến GitHub và điều kiện trên VPS](README.md#deploy-ci-với-postgresql-external).
Service `db-backup` chỉ là PostgreSQL client trong profile `maintenance`, không có
volume database hay cổng publish. Script gọi nó tường minh để backup DB ngoài trước
migration, không khởi chạy service `postgres` local.

`pg_dump` dùng cùng host/port/database/user/password từ `.env.vps`, với
`PGSSLMODE=verify-full` và `PGSSLROOTCERT=/etc/ssl/certs/ca-certificates.crt`. Nếu dùng
CA riêng, cần cấu hình CA cho cả Npgsql lẫn client backup trước khi deploy. Client
16 yêu cầu server tương thích (theo hướng dẫn này là PostgreSQL 16).
