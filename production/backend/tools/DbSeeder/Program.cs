// ============================================================================
// DbSeeder — seed dữ liệu demo cho ticketing_dev (Postgres thật):
//   3 venues + sơ đồ ghế đầy đủ (sections/rows/seats + ảnh nền) +
//   3 sự kiện Published kèm shows + ticket types (Reserved Seating & GA)
//   + banner SVG / ảnh nền SVG: đẩy lên MinIO (khớp Media:StorageProvider của Compose)
//     và vẫn ghi bản Local để đổi provider về Local là chạy được ngay.
//
// Dùng:
//   dotnet run --project production/backend/tools/DbSeeder                 # seed
//   dotnet run --project production/backend/tools/DbSeeder -- --check      # chỉ khảo sát
//   dotnet run --project production/backend/tools/DbSeeder -- --demo-fee-policy
//     Chỉ tạo policy VND phí 0 cho demo local; không seed lại sự kiện/tồn kho.
//   TICKETING_SEED_CONN="Host=...;Database=..." dotnet run ...             # override conn
//
// Idempotent: toàn bộ dùng GUID cố định; trước khi nạp, tool xóa đúng phạm vi
// seed cũ (theo venue/event ID cố định) — KHÔNG đụng dữ liệu khác trong DB.
//
// LƯU Ý QUAN TRỌNG: các module Catalog/MapDefinition/Media dùng TÊN CỘT
// PascalCase ("Title", "GaCapacity"...) — phải quote trong SQL. Chỉ Identity
// dùng snake_case (tool này không ghi vào Identity).
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Minio;
using Minio.DataModel.Args;
using Npgsql;

// ---------------------------------------------------------------- constants

string OrganizerId = "99000000-0000-0000-0000-00000000d101"; // resolve theo email owner-a@example.test
string OrganizationId = "3a7f2b06-51df-447d-8332-69b3cce7ef78"; // resolve theo slug san-khau-moc

// Venues
const string Venue1 = "a1100000-0000-0000-0000-000000000001"; // Nhà Gỗ Âm Nhạc (fictional, HCMC)
const string Venue2 = "a1100000-0000-0000-0000-000000000002"; // Không Gian Mở (fictional, Hanoi)
const string Venue3 = "a1100000-0000-0000-0000-000000000003"; // Vườn Sự Kiện (fictional, HCMC)

// Map sections (type Seated có rows/seats; Ga chỉ có GaCapacity)
const string SecKhanDaiA = "b1100000-0000-0000-0000-000000000001";
const string SecKhanDaiB = "b1100000-0000-0000-0000-000000000002";
const string SecFanpit = "b1100000-0000-0000-0000-000000000003";
const string SecTang1 = "b1200000-0000-0000-0000-000000000001";
const string SecSanKhauDung = "b1200000-0000-0000-0000-000000000002";
const string SecCanhDong = "b1300000-0000-0000-0000-000000000001";
const string SecVipStand = "b1300000-0000-0000-0000-000000000002";

// Events / Shows / TicketTypes
const string Event1 = "c1100000-0000-0000-0000-000000000001";
const string Event2 = "c1100000-0000-0000-0000-000000000002";
const string Event3 = "c1100000-0000-0000-0000-000000000003";
const string Show1 = "d1100000-0000-0000-0000-000000000001";
const string Show2 = "d1100000-0000-0000-0000-000000000002";
const string Show3 = "d1100000-0000-0000-0000-000000000003";
const string TtVip = "e1100000-0000-0000-0000-000000000001";
const string TtStandard = "e1100000-0000-0000-0000-000000000002";
const string TtFanpit = "e1100000-0000-0000-0000-000000000003";
const string TtEarlyBird = "e1100000-0000-0000-0000-000000000004";
const string TtRegular = "e1100000-0000-0000-0000-000000000005";
const string TtFestival = "e1100000-0000-0000-0000-000000000006";

// Media assets (banner sự kiện + ảnh nền sơ đồ)
const string MediaBanner1 = "f1100000-0000-0000-0000-000000000001";
const string MediaBanner2 = "f1100000-0000-0000-0000-000000000002";
const string MediaBanner3 = "f1100000-0000-0000-0000-000000000003";
const string MediaMap1 = "f1200000-0000-0000-0000-000000000001";
const string MediaMap2 = "f1200000-0000-0000-0000-000000000002";
const string MediaMap3 = "f1200000-0000-0000-0000-000000000003";

// Snapshot bất biến cho mỗi venue; mỗi show gắn snapshot tương ứng.
const string MapImg1 = "a2100000-0000-0000-0000-000000000001";
const string MapImg2 = "a2100000-0000-0000-0000-000000000002";
const string MapImg3 = "a2100000-0000-0000-0000-000000000003";
const string MapVersion1 = "a3100000-0000-0000-0000-000000000021";
const string MapVersion2 = "a3100000-0000-0000-0000-000000000022";
const string MapVersion3 = "a3100000-0000-0000-0000-000000000023";

var checkOnly = args.Contains("--check", StringComparer.OrdinalIgnoreCase);

// --exec "<sql>" : chạy một câu SQL tuỳ ý (UPDATE/DELETE/INSERT...) và in số row affected.
// Dùng cho thao tác vận hành nhanh trên DB dev, ví dụ đổi status sự kiện.
// LƯU Ý: khi SQL chứa dấu nháy kép (identifier PascalCase), nên truyền qua env
// TICKETING_SEED_EXEC để tránh các lớp quoting của shell làm hỏng câu lệnh.
var execSql = FromArg("--exec=");
if (execSql is null)
{
    var envSql = Environment.GetEnvironmentVariable("TICKETING_SEED_EXEC");
    if (!string.IsNullOrWhiteSpace(envSql)) execSql = envSql;
}

string? FromArg(string prefix) => args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } v ? v[prefix.Length..] : null;

var connString = FromArg("--conn=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_CONN")
    ?? "Host=127.0.0.1;Port=5433;Database=ticketing_dev;Username=postgres;Password=postgres";

// Root storage Local của API: bin/Debug/net10.0/App_Data/media (khớp appsettings
// Media:Local:RootPath neo vào AppContext.BaseDirectory của Ticketing.Api).
var mediaRoot = FromArg("--media-root=") ?? Environment.GetEnvironmentVariable("TICKETING_SEED_MEDIA_ROOT") ?? Path.GetFullPath(
    Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
        "src", "Ticketing.Api", "bin", "Debug", "net10.0", "App_Data", "media"));

// Provider phải khớp Media:StorageProvider của API đang chạy, nếu không API sẽ đọc
// StorageKey bằng provider khác (Compose đang chạy MinIO ⇒ media_assets phải ghi 'MinIO').
var storageProvider = FromArg("--storage=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_STORAGE")
    ?? "MinIO";
if (!storageProvider.Equals("MinIO", StringComparison.OrdinalIgnoreCase)
    && !storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"✗ --storage chỉ nhận Local hoặc MinIO (đã nhận '{storageProvider}').");
    return 2;
}
storageProvider = storageProvider.Equals("MinIO", StringComparison.OrdinalIgnoreCase) ? "MinIO" : "Local";

// Mặc định lấy theo production/.env của Compose (MINIO_ROOT_*, MEDIA_MINIO_BUCKET).
var minioEndpoint = FromArg("--minio-endpoint=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_MINIO_ENDPOINT")
    ?? "minio:9000";
var minioAccessKey = FromArg("--minio-access-key=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_MINIO_ACCESS_KEY")
    ?? "minioadmin";
var minioSecretKey = FromArg("--minio-secret-key=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_MINIO_SECRET_KEY")
    ?? "minioadmin";
var minioBucket = FromArg("--minio-bucket=")
    ?? Environment.GetEnvironmentVariable("TICKETING_SEED_MINIO_BUCKET")
    ?? "ticketing-media";

var parsedConnection = new NpgsqlConnectionStringBuilder(connString);
var localHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost", "127.0.0.1", "::1" };
var allowedLocalComposeHost = string.Equals(parsedConnection.Host, "ticketing-postgres", StringComparison.OrdinalIgnoreCase);
if (!string.Equals(parsedConnection.Database, "ticketing_dev", StringComparison.Ordinal)
    || !(parsedConnection.Host is not null && localHosts.Contains(parsedConnection.Host) && parsedConnection.Port == 5433
         || allowedLocalComposeHost && parsedConnection.Port == 5432))
{
    Console.Error.WriteLine("✗ DbSeeder chỉ cho phép ticketing_dev qua loopback:5433 hoặc service ticketing-postgres:5432 trong Docker Compose local.");
    return 2;
}
Console.WriteLine($"Connection : {MaskPassword(connString)}");
Console.WriteLine($"Media root : {mediaRoot}");
Console.WriteLine($"Storage    : {storageProvider}"
    + (storageProvider == "MinIO" ? $" (MinIO {minioEndpoint}, bucket {minioBucket})" : ""));
Console.WriteLine();

await using var conn = new NpgsqlConnection(connString);
await conn.OpenAsync();

// Explicit, local-only demo configuration; never a runtime pricing fallback.
if (args.Contains("--demo-fee-policy", StringComparer.OrdinalIgnoreCase))
{
    if (execSql is not null)
    {
        Console.Error.WriteLine("✗ Không kết hợp --demo-fee-policy với --exec.");
        return 2;
    }
    await using var transaction = await conn.BeginTransactionAsync();
    await using (var tableLock = new NpgsqlCommand("LOCK TABLE public.fee_policies IN SHARE ROW EXCLUSIVE MODE", conn, transaction))
        await tableLock.ExecuteNonQueryAsync();
    await using var existing = new NpgsqlCommand("""
        SELECT "Version", "CurrencyCodesJson"::text, "EffectiveFrom" <= now()
            AND ("EffectiveTo" IS NULL OR "EffectiveTo" > now())
        FROM public.fee_policies WHERE "Status" = 'Active'
        """, conn, transaction);
    await using (var reader = await existing.ExecuteReaderAsync())
    {
        if (await reader.ReadAsync())
        {
            var supportsVnd = (JsonSerializer.Deserialize<string[]>(reader.GetString(1)) ?? [])
                .Contains("VND", StringComparer.OrdinalIgnoreCase);
            if (!supportsVnd || !reader.GetBoolean(2))
            {
                Console.Error.WriteLine("✗ Policy Active không hiệu lực cho VND. Giữ nguyên policy; hãy kiểm tra và publish qua trang quản trị phí.");
                return 3;
            }
            Console.WriteLine($"✓ Policy v{reader.GetInt32(0)} đã hiệu lực cho VND; giữ nguyên toàn bộ cấu hình.");
            return 0;
        }
    }
    if (args.Contains("--check", StringComparer.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("✗ Chưa có policy Active. Dùng --demo-fee-policy (không --check) để tạo policy phí 0 cho demo local.");
        return 3;
    }
    await using var insert = new NpgsqlCommand("""
        INSERT INTO public.fee_policies
            ("Id", "Version", "Status", "EffectiveFrom", "FeeType", "FixedPerOrderMinor",
             "VatEnabled", "RoundingMode", "CurrencyCodesJson", "FeeBearer", "RefundFeeRulesJson",
             "CreatedAt", "PublishedAt", "ChangeNote")
        SELECT gen_random_uuid(), COALESCE(MAX("Version"), 0) + 1, 'Active', now(), 'FixedPerOrder', 0,
            false, 'HalfUp', '["VND"]'::jsonb, 'Organizer',
            '{"OrganizerCancelled":true,"SystemError":true,"BuyerRequested":false}'::jsonb,
            now(), now(), 'LOCAL DEMO ONLY: explicit zero fee; not production pricing'
        FROM public.fee_policies
        RETURNING "Version"
        """, conn, transaction);
    var version = await insert.ExecuteScalarAsync();
    await transaction.CommitAsync();
    Console.WriteLine($"✓ Tạo policy demo v{version}: VND, phí 0, không VAT. Không thay đổi sự kiện, tồn kho hoặc đơn hàng.");
    return 0;
}

// ------------------------------------------------------------ preflight: schema
var expectedColumns = new Dictionary<string, string[]>
{
    ["events"] = ["Id", "Title", "Status"],
    ["venues"] = ["Id", "Name"],
    ["shows"] = ["Id", "EventId"],
    ["ticket_types"] = ["Id", "ShowId", "SeatMapSectionId"],
    ["map_sections"] = ["Id", "CatalogVenueId", "Type", "GaCapacity"],
    ["map_rows"] = ["Id", "SectionId", "RowLabel"],
    ["map_seat_definitions"] = ["Id", "RowId", "SeatNumber", "IsActive"],
    ["map_venue_images"] = ["Id", "CatalogVenueId", "MapImageUrl", "Rotation"],
    ["media_assets"] = ["Id", "StorageKey", "ContentType"],
    ["map_versions"] = ["Id", "CatalogVenueId", "VersionNumber", "SchemaVersion", "SnapshotJson"],
    ["inventory_units"] = ["Id", "ShowId", "TicketTypeId", "SeatDefinitionId", "Status", "Version"],
    ["inventory_buckets"] = ["Id", "ShowId", "TicketTypeId", "SellableCapacity", "SoldQuantity", "HeldQuantity", "Version"],
    ["ticket_type_seat_allocations"] = ["ShowId", "SeatDefinitionId", "TicketTypeId"],
};

foreach (var (table, wanted) in expectedColumns)
{
    var cols = new HashSet<string>(StringComparer.Ordinal);
    await using (var cmd = new NpgsqlCommand(
        "SELECT column_name FROM information_schema.columns WHERE table_schema='public' AND table_name=@t", conn))
    {
        cmd.Parameters.AddWithValue("t", table);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) cols.Add(reader.GetString(0));
    }

    if (cols.Count == 0)
    {
        Console.Error.WriteLine($"✗ Bảng '{table}' không tồn tại. Hãy chạy API một lần để apply migrations (Migrations:ApplyOnStartup) hoặc 'dotnet ef database update'.");
        return 1;
    }

    var missing = wanted.Where(c => !cols.Contains(c)).ToList();
    if (missing.Count > 0)
    {
        Console.Error.WriteLine($"✗ Bảng '{table}' thiếu cột mong đợi: {string.Join(", ", missing)}.");
        Console.Error.WriteLine($"  Cột thực tế: {string.Join(", ", cols.OrderBy(c => c, StringComparer.Ordinal))}");
        return 1;
    }
}
var currentDatabase = Convert.ToString(await new NpgsqlCommand("SELECT current_database()", conn).ExecuteScalarAsync());
if (!string.Equals(currentDatabase, "ticketing_dev", StringComparison.Ordinal))
{
    Console.Error.WriteLine("✗ Server xác nhận tên database không phải ticketing_dev; dừng seeder.");
    return 2;
}
Console.WriteLine("✓ Schema khớp (đã kiểm tra tên cột thực tế).");
Console.WriteLine();

// Tổ chức và organizer được tạo qua API Identity (scripts/demo-identity-provision.ps1),
// nên id KHÔNG cố định: tra theo slug/email, fallback tổ chức active bất kỳ.
// Nếu không tìm thấy thì dừng, vì venues.events có FK tới identity.organizations/users.
async Task<string?> ScalarTextAsync(string sql)
{
    await using var cmd = new NpgsqlCommand(sql, conn);
    return await cmd.ExecuteScalarAsync() is string s ? s : null;
}

var resolvedOrgId =
    await ScalarTextAsync("SELECT id::text FROM identity.organizations WHERE slug = 'san-khau-moc' AND status = 'active' ORDER BY created_at LIMIT 1")
    ?? await ScalarTextAsync("SELECT id::text FROM identity.organizations WHERE status = 'active' ORDER BY created_at LIMIT 1");
if (resolvedOrgId is null)
{
    Console.Error.WriteLine("✗ Chưa có tổ chức active trong identity.organizations. Chạy scripts/demo-identity-provision.ps1 trước.");
    return 4;
}
OrganizationId = resolvedOrgId;

var resolvedOrganizerId =
    await ScalarTextAsync("SELECT id::text FROM identity.users WHERE email = 'owner-a@example.test' ORDER BY created_at LIMIT 1")
    ?? await ScalarTextAsync("SELECT id::text FROM identity.users ORDER BY created_at LIMIT 1");
if (resolvedOrganizerId is null)
{
    Console.Error.WriteLine("✗ identity.users chưa có tài khoản nào. Chạy scripts/demo-identity-provision.ps1 trước.");
    return 4;
}
OrganizerId = resolvedOrganizerId;
Console.WriteLine($"✓ Tổ chức: {OrganizationId} · organizer: {OrganizerId}");
Console.WriteLine();

// ------------------------------------------------------------- --exec mode
if (execSql is not null)
{
    await using var execCmd = new NpgsqlCommand(execSql, conn);
    var affected = await execCmd.ExecuteNonQueryAsync();
    Console.WriteLine($"✓ Đã thực thi. Rows affected: {affected}");
    await PrintSummaryAsync(conn, "(sau --exec)");
    return 0;
}

if (checkOnly)
{
    await PrintSummaryAsync(conn, "(chế độ --check)");
    return 0;
}

// ---------------------------------------------------------------- media files
Directory.CreateDirectory(mediaRoot);

// Mỗi SVG vừa ghi bản Local (fallback khi provider=Local) vừa thu vào danh sách
// chờ upload MinIO — upload chạy TRƯỚC transaction để không bao giờ có row DB
// trỏ tới object chưa tồn tại.
var pendingUploads = new List<(string Key, string Content)>();

string SaveSvg(string ownerModule, Guid id, string svg, out string key)
{
    key = $"demo/{ownerModule}/{id:N}.svg";
    var path = Path.Combine(mediaRoot, key.Replace('/', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, svg, new UTF8Encoding(false));
    pendingUploads.Add((key, svg));
    return path;
}

static string EscapeXml(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

static string BannerSvg(string title, string subtitle, string c1, string c2) => $"""
<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="630" viewBox="0 0 1200 630">
  <defs>
    <linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="{c1}"/><stop offset="1" stop-color="{c2}"/>
    </linearGradient>
  </defs>
  <rect width="1200" height="630" fill="url(#g)"/>
  <circle cx="1040" cy="120" r="190" fill="#ffffff" opacity="0.08"/>
  <circle cx="150" cy="540" r="230" fill="#000000" opacity="0.14"/>
  <text x="60" y="290" font-family="Segoe UI, Arial, sans-serif" font-size="54" font-weight="800" fill="#ffffff">{EscapeXml(title)}</text>
  <text x="62" y="352" font-family="Segoe UI, Arial, sans-serif" font-size="26" fill="#e5e7eb">{EscapeXml(subtitle)}</text>
  <rect x="62" y="396" width="140" height="10" rx="5" fill="#22c55e"/>
</svg>
""";

// Ảnh nền sơ đồ chung bố cục: sân khấu trên, khu vực ở giữa/dưới, lưới mờ.
static string FloorplanSvg() => """
<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="800" viewBox="0 0 1200 800">
  <rect width="1200" height="800" fill="#10141b"/>
  <g stroke="#1b2230" stroke-width="1">
    <path d="M 0 100 H1200 M 0 200 H1200 M 0 300 H1200 M 0 400 H1200 M 0 500 H1200 M 0 600 H1200 M 0 700 H1200"/>
    <path d="M 100 0 V800 M 200 0 V800 M 300 0 V800 M 400 0 V800 M 500 0 V800 M 600 0 V800 M 700 0 V800 M 800 0 V800 M 900 0 V800 M 1000 0 V800 M 1100 0 V800"/>
  </g>
  <rect x="350" y="36" width="500" height="132" rx="16" fill="#182130" stroke="#22c55e" stroke-width="2"/>
  <text x="600" y="112" text-anchor="middle" font-family="Segoe UI, Arial" font-size="30" font-weight="700" fill="#4ade80">SÂN KHẤU</text>
  <text x="600" y="146" text-anchor="middle" font-family="Segoe UI, Arial" font-size="15" fill="#9ca3af">STAGE · BACKLINE</text>
  <rect x="60" y="758" width="240" height="26" rx="13" fill="#182130" stroke="#374151"/>
  <text x="180" y="776" text-anchor="middle" font-family="Segoe UI, Arial" font-size="14" fill="#9ca3af">LỐI VÀO / ENTRANCE</text>
  <rect x="900" y="758" width="240" height="26" rx="13" fill="#182130" stroke="#374151"/>
  <text x="1020" y="776" text-anchor="middle" font-family="Segoe UI, Arial" font-size="14" fill="#9ca3af">LỐI RA / EXIT</text>
</svg>
""";

SaveSvg("catalog", Guid.Parse(MediaBanner1),
    BannerSvg("Đêm Mộc · Giai Điệu Thành Phố", "Nhạc acoustic trực tiếp · Thành phố Hồ Chí Minh", "#0f766e", "#134e4a"), out var bannerKey1);
SaveSvg("catalog", Guid.Parse(MediaBanner2),
    BannerSvg("Ngày Hội Công Nghệ Mở", "Open Tech Days · Hà Nội", "#1d4ed8", "#312e81"), out var bannerKey2);
SaveSvg("catalog", Guid.Parse(MediaBanner3),
    BannerSvg("Sắc Màu Cuối Tuần", "Âm nhạc, ẩm thực và nghệ thuật ngoài trời", "#b45309", "#7c2d12"), out var bannerKey3);
SaveSvg("mapdefinition", Guid.Parse(MediaMap1), FloorplanSvg(), out var mapKey1);
SaveSvg("mapdefinition", Guid.Parse(MediaMap2), FloorplanSvg(), out var mapKey2);
SaveSvg("mapdefinition", Guid.Parse(MediaMap3), FloorplanSvg(), out var mapKey3);

long SvgSize(string key) => new FileInfo(Path.Combine(mediaRoot, key.Replace('/', Path.DirectorySeparatorChar))).Length;

// ---------------------------------------------------------------- bulk demo data
// 30 sự kiện mẫu phủ 9 danh mục chuẩn: ~70% thuộc Sân Khấu Mộc, còn lại chia cho Sự
// Kiện Số và Văn Hoá Cửa Nam (mỗi BTC một user tổ chức khác nhau). Vé GA nên không
// cần sơ đồ/ghế — vẫn đủ cho danh sách, trang chi tiết và luồng đặt vé.
var bulkOnly = args.Contains("--bulk-only", StringComparer.OrdinalIgnoreCase);
if (bulkOnly || args.Contains("--bulk", StringComparer.OrdinalIgnoreCase))
{
    await BulkSeedAsync();
}

async Task BulkSeedAsync()
{
    const string OrgA = "447f3e8a-80ed-4760-b458-ad5e36904495"; // Sân Khấu Mộc
    const string OrgB = "5db31a13-8c53-48f6-bb3f-1a41cbaff45e"; // Sự Kiện Số
    const string OrgC = "0e3dcb73-ce6b-4664-a061-886961b9e272"; // Văn Hoá Cửa Nam
    const string OwnerA = "3bfc6b5e-c0bd-4d02-9f7e-c3118a37eebc"; // owner-a@example.test
    const string OwnerB = "88b7cf09-401b-4af6-99ad-a2af0ac207ce"; // owner-b@example.test
    const string OwnerC = "10b52238-a8ff-47b1-901f-ba850db97ea8"; // owner-c@example.test

    const string VNhaGo = "a1100000-0000-0000-0000-000000000001";
    const string VKhongGianMo = "a1100000-0000-0000-0000-000000000002";
    const string VVuon = "a1100000-0000-0000-0000-000000000003";
    const string VBaiBien = "b4000000-0000-0000-0000-000000000001";
    const string VQuangTruong = "b4000000-0000-0000-0000-000000000002";
    const string VSanVanDong = "b4000000-0000-0000-0000-000000000003";

    // (tiêu đề, danh mục, venue, BTC, user tổ chức, ngày so với hôm nay, trạng thái, giá, số suất)
    var rows = new (string Title, string Slug, string Venue, string Org, string Owner, int Day, string Status, decimal Price, int Shows)[]
    {
        // Sân Khấu Mộc — 21 sự kiện (70%)
        ("Đêm Mộc Mùa Đông", "live-music", VNhaGo, OrgA, OwnerA, 9, "Published", 450000, 2),
        ("Live Stage: Phiên Đặc Biệt", "live-music", VVuon, OrgA, OwnerA, 21, "Published", 650000, 3),
        ("Acoustic Rooftop Sài Gòn", "live-music", VKhongGianMo, OrgA, OwnerA, 34, "Published", 380000, 2),
        ("Đêm Jazz Sông Sài Gòn", "live-music", VNhaGo, OrgA, OwnerA, 48, "Published", 520000, 2),
        ("Rối Nước Truyền Thống", "stage-art", VNhaGo, OrgA, OwnerA, 12, "Published", 300000, 2),
        ("Kịch Nói: Mùa Hè Cuối", "stage-art", VNhaGo, OrgA, OwnerA, 26, "Published", 350000, 2),
        ("Cải Lương Đêm Sông", "stage-art", VNhaGo, OrgA, OwnerA, 55, "Published", 280000, 1),
        ("Xiếc Mới 2026", "stage-art", VKhongGianMo, OrgA, OwnerA, 63, "Draft", 400000, 2),
        ("Giải Chạy Bộ Mùa Thu", "sport", VSanVanDong, OrgA, OwnerA, 15, "Published", 250000, 2),
        ("Bóng Rổ Sinh Viên", "sport", VSanVanDong, OrgA, OwnerA, 30, "Published", 120000, 2),
        ("Võ Thuật Đường Phố", "sport", VSanVanDong, OrgA, OwnerA, 44, "Published", 180000, 2),
        ("Hội Chợ Trung Thu", "festival-market", VQuangTruong, OrgA, OwnerA, 18, "Published", 50000, 2),
        ("Chợ Đêm Sông Hàn", "festival-market", VBaiBien, OrgA, OwnerA, 38, "Published", 50000, 2),
        ("Lễ Hội Beer Garden", "festival-market", VVuon, OrgA, OwnerA, 52, "Published", 150000, 2),
        ("Triển Lãm Nhiếp Ảnh Đường Phố", "exhibition", VKhongGianMo, OrgA, OwnerA, 22, "Published", 90000, 2),
        ("Triển Lãm Xe Cổ", "exhibition", VQuangTruong, OrgA, OwnerA, -3, "Completed", 200000, 1),
        ("Không Gian Nghệ Thuật Số", "exhibition", VKhongGianMo, OrgA, OwnerA, 60, "Published", 220000, 2),
        ("Lễ Hội Bia Thủ Công", "food", VVuon, OrgA, OwnerA, 28, "Published", 300000, 1),
        ("Chợ Nông Sản Sạch", "food", VQuangTruong, OrgA, OwnerA, -6, "Completed", 50000, 1),
        ("Ngày Hội Thiếu Nhi", "family-kids", VVuon, OrgA, OwnerA, 33, "Published", 150000, 2),
        ("Tour Đêm Bảo Tàng", "travel-experience", VQuangTruong, OrgA, OwnerA, -12, "Completed", 250000, 1),
        // Sự Kiện Số — 5 sự kiện
        ("Hội Thảo Công Nghệ Mở", "workshop", VKhongGianMo, OrgB, OwnerB, 10, "Published", 100000, 2),
        ("Workshop Trí Tuệ Nhân Tạo", "workshop", VKhongGianMo, OrgB, OwnerB, 24, "Published", 450000, 2),
        ("Triển Lãm Thiết Bị Số", "exhibition", VQuangTruong, OrgB, OwnerB, 45, "Published", 120000, 1),
        ("Ngày Hội Game Indie", "festival-market", VVuon, OrgB, OwnerB, 57, "Draft", 200000, 2),
        ("Workshop Lập Trình Cho Trẻ", "family-kids", VKhongGianMo, OrgB, OwnerB, 70, "Published", 350000, 2),
        // Văn Hoá Cửa Nam — 4 sự kiện
        ("Lễ Hội Ẩm Thực Đường Phố", "food", VVuon, OrgC, OwnerC, 16, "Published", 80000, 2),
        ("Workshop Làm Bánh Truyền Thống", "food", VNhaGo, OrgC, OwnerC, 29, "Published", 250000, 2),
        ("Hành Trình Về Nguồn", "travel-experience", VBaiBien, OrgC, OwnerC, 40, "Published", 400000, 2),
        ("Trải Nghiệm Chèo Kayak", "travel-experience", VBaiBien, OrgC, OwnerC, 50, "Draft", 350000, 2),
    };

    // Màu banner theo danh mục (giữ tông tối/chuyên nghiệp của bộ nhận diện).
    var palette = new Dictionary<string, (string C1, string C2)>
    {
        ["live-music"] = ("#0f766e", "#134e4a"),
        ["stage-art"] = ("#7c3aed", "#4c1d95"),
        ["sport"] = ("#15803d", "#14532d"),
        ["festival-market"] = ("#b45309", "#7c2d12"),
        ["exhibition"] = ("#0369a1", "#0c4a6e"),
        ["food"] = ("#be123c", "#881337"),
        ["family-kids"] = ("#c2410c", "#7c2d12"),
        ["workshop"] = ("#1d4ed8", "#312e81"),
        ["travel-experience"] = ("#0e7490", "#164e63"),
    };

    var orgNames = new Dictionary<string, string>
    {
        [OrgA] = "Sân Khấu Mộc",
        [OrgB] = "Sự Kiện Số",
        [OrgC] = "Văn Hoá Cửa Nam",
    };

    // Múi giờ bán vé: +07:00 (Asia/Ho_Chi_Minh) — lưu thảo UTC nhưng giờ trên vé
    // phải là giờ Việt Nam, không phải giờ server.
    var vnOffset = TimeSpan.FromHours(7);

    static string Sql(string? value) => value is null ? "NULL" : $"'{value.Replace("'", "''")}'";
    static string Ts(DateTimeOffset value) => $"'{value:yyyy-MM-dd HH:mm:sszzz}'";

    Console.WriteLine("\n== Bulk demo data (30 sự kiện mẫu) ==");
    await using var tx = await conn.BeginTransactionAsync();

    async Task BulkExec(string label, string sql)
    {
        try
        {
            await using var cmd = new NpgsqlCommand(sql, conn, tx);
            var affected = await cmd.ExecuteNonQueryAsync();
            Console.WriteLine($"  {label,-46} {affected} row(s)");
        }
        catch (Exception ex)
        {
            // In kèm SQL: lỗi cú pháp trong block bulk rất khó lần nếu chỉ có vị trí "near (".
            // Dùng stdout (không phải stderr) để log redirect 2>&1 của PowerShell không cắt dòng.
            Console.WriteLine($"✗ {label}\n{sql}\n{ex.Message}");
            throw;
        }
    }

    // 9 danh mục chuẩn — seed cũ chỉ tạo 3, bulk cần đủ để menu header hiện hết.
    await BulkExec("event_categories (9 danh mục)", """
        INSERT INTO event_categories ("Id","Slug","Name","IsActive","SortOrder","CreatedAt","UpdatedAt") VALUES
            ('10000000-0000-0000-0000-000000000001','live-music','Nhạc sống',true,0,now(),now()),
            ('10000000-0000-0000-0000-000000000002','stage-art','Sân khấu & Nghệ thuật',true,1,now(),now()),
            ('10000000-0000-0000-0000-000000000003','sport','Thể thao',true,2,now(),now()),
            ('10000000-0000-0000-0000-000000000004','festival-market','Lễ hội & Hội chợ',true,3,now(),now()),
            ('10000000-0000-0000-0000-000000000005','exhibition','Triển lãm',true,4,now(),now()),
            ('10000000-0000-0000-0000-000000000006','food','Ẩm thực',true,5,now(),now()),
            ('10000000-0000-0000-0000-000000000007','family-kids','Gia đình & Thiếu nhi',true,6,now(),now()),
            ('10000000-0000-0000-0000-000000000008','workshop','Hội thảo & Workshop',true,7,now(),now()),
            ('10000000-0000-0000-0000-000000000009','travel-experience','Tham quan & Trải nghiệm',true,8,now(),now())
        ON CONFLICT ("Slug") DO UPDATE
        SET "Name" = EXCLUDED."Name", "IsActive" = true,
            "SortOrder" = EXCLUDED."SortOrder", "UpdatedAt" = now();
        """);

    var categoryNames = new Dictionary<string, string>();
    await using (var cmd = new NpgsqlCommand("""SELECT "Slug", "Id"::text, "Name" FROM event_categories""", conn, tx))
    await using (var reader = await cmd.ExecuteReaderAsync())
    {
        while (await reader.ReadAsync()) categoryNames[reader.GetString(0)] = reader.GetString(2);
    }

    // Snapshot địa điểm đọc thẳng từ bảng venues để không lệch với dữ liệu thật.
    var venueInfo = new Dictionary<string, (string Name, string Province, string District, string Ward, string Address)>();
    await using (var cmd = new NpgsqlCommand("""SELECT "Id"::text, "Name", "Province", "District", "Ward", "AddressDetail" FROM venues""", conn, tx))
    await using (var reader = await cmd.ExecuteReaderAsync())
    {
        while (await reader.ReadAsync())
        {
            venueInfo[reader.GetString(0)] = (
                reader.GetString(1),
                reader.IsDBNull(2) ? "" : reader.GetString(2),
                reader.IsDBNull(3) ? "" : reader.GetString(3),
                reader.IsDBNull(4) ? "" : reader.GetString(4),
                reader.IsDBNull(5) ? "" : reader.GetString(5));
        }
    }

    // Khu vực theo venue: venue có khu ngồi thì bán vé Mapped (chọn được ghế),
    // venue chỉ có khu đứng thì bán vé GA theo số lượng.
    var sectionsByVenue = new Dictionary<string, List<(string Id, string Name, string Type, int GaCapacity, int Seats)>>();
    await using (var cmd = new NpgsqlCommand("""
        SELECT s."CatalogVenueId"::text, s."Id"::text, s."Name", s."Type", COALESCE(s."GaCapacity", 0),
               (SELECT count(*) FROM map_seat_definitions sd JOIN map_rows r ON r."Id" = sd."RowId"
                 WHERE r."SectionId" = s."Id" AND sd."IsActive")
        FROM map_sections s
        ORDER BY s."CatalogVenueId", s."Type" DESC, s."Name"
        """, conn, tx))
    await using (var reader = await cmd.ExecuteReaderAsync())
    {
        var byVenue = new Dictionary<string, List<(string Id, string Name, string Type, int GaCapacity, int Seats)>>();
        while (await reader.ReadAsync())
        {
            var venueId = reader.GetString(0);
            if (!byVenue.TryGetValue(venueId, out var list))
            {
                list = [];
                byVenue[venueId] = list;
            }
            list.Add((reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4), Convert.ToInt32(reader.GetInt64(5))));
        }
        foreach (var (venueId, list) in byVenue) sectionsByVenue[venueId] = list;
    }

    // Mỗi suất diễn phải trỏ tới một map version bất biến của địa điểm; không có thì
    // front rơi về "sơ đồ legacy" (bản trực tiếp của venue, không phải snapshot).
    var mapVersions = new Dictionary<string, string>();
    await using (var cmd = new NpgsqlCommand("""
        SELECT DISTINCT ON ("CatalogVenueId") "CatalogVenueId"::text, "Id"::text
        FROM map_versions
        ORDER BY "CatalogVenueId", "VersionNumber" DESC
        """, conn, tx))
    await using (var reader = await cmd.ExecuteReaderAsync())
    {
        while (await reader.ReadAsync()) mapVersions[reader.GetString(0)] = reader.GetString(1);
    }

    // Idempotent: xoá đúng phạm vi bulk (GUID tiền tố db/dc/dd/de/df) rồi nạp lại.
    await BulkExec("xoá bulk cũ", """
        DELETE FROM media_assets WHERE "OwnerEntityId"::text LIKE 'db000000-%';
        DELETE FROM event_category_assignments WHERE "EventId"::text LIKE 'db000000-%';
        DELETE FROM tickets WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM orders WHERE "HoldId" IN (SELECT "Id" FROM holds WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%'));
        DELETE FROM holds WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM inventory_units WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM ticket_type_seat_allocations WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM inventory_buckets WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM ticket_types WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%');
        DELETE FROM shows WHERE "Id"::text LIKE 'dc000000-%';
        DELETE FROM events WHERE "Id"::text LIKE 'db000000-%';
        DELETE FROM media_assets WHERE "StorageKey" LIKE 'demo/catalog/df%';
        """);

    var today = DateTimeOffset.UtcNow;
    var ticketSql = new StringBuilder();
    var categorySql = new StringBuilder();
    var showCount = 0;
    var ticketCount = 0;

    for (var index = 0; index < rows.Length; index++)
    {
        var row = rows[index];
        var i = index + 1;
        var eventId = $"db000000-0000-0000-0000-{i:D12}";
        var mediaId = $"df000000-0000-0000-0000-{i:D12}";
        var venue = venueInfo[row.Venue];
        var categoryName = categoryNames[row.Slug];
        var (c1, c2) = palette[row.Slug];
        // Cứ 3 sự kiện thì 1 cái bán USD (~tỷ giá 20.000): chỉ đơn USD mới settle được
        // qua webhook mô phỏng của PayPal, nên đây là cách duy nhất để có vé thật.
        var currency = i % 3 == 2 ? "USD" : "VND";
        var priceScale = currency == "USD" ? 20000m : 1m;

        // Suất diễn: suất đầu 19h, suất sau 10h hôm kế; sự kiện quá khứ = Completed.
        var showTimes = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        for (var s = 0; s < row.Shows; s++)
        {
            var localStart = today.AddDays(row.Day + s).Date.AddHours(s == 0 ? 19 : 10);
            var start = new DateTimeOffset(localStart, vnOffset);
            showTimes.Add((start, start.AddHours(row.Slug == "sport" ? 3 : 4)));
        }

        var bannerKey = $"demo/catalog/{Guid.Parse(mediaId):N}.svg";
        SaveSvg("catalog", Guid.Parse(mediaId),
            BannerSvg(row.Title, $"{categoryName} · {venue.Province}", c1, c2), out bannerKey);

        await BulkExec($"event {i:D2} · {row.Title}", $"""
            INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","BannerMediaId","OrganizerId","OrganizationId","Status","StartAt","EndAt","ApprovedAt","CreatedAt","UpdatedAt","Currency","IsFeatured","OrganizerName","VenueName","VenueProvince","VenueDistrict","VenueWard","VenueAddressDetail","DeliveryMode","RefundPolicy","SeoKeywords")
            VALUES ({Sql(eventId)}, {Sql(row.Title)}, {Sql($"{row.Title} — {categoryName} tại {venue.Name}. Vào cổng bằng vé điện tử, không cần in.")}, {Sql(row.Slug)}, 'Offline', {Sql(row.Venue)}, {Sql(mediaId)}, {Sql(row.Owner)}, {Sql(row.Org)}, {Sql(row.Status)}, {Ts(showTimes[0].Start)}, {Ts(showTimes[^1].End)}, {(row.Status == "Draft" ? "NULL" : "now()")}, now(), now(), {Sql(currency)}, {(i % 6 == 1 ? "true" : "false")}, {Sql(orgNames.GetValueOrDefault(row.Org))}, {Sql(venue.Name)}, {Sql(venue.Province)}, {Sql(venue.District)}, {Sql(venue.Ward)}, {Sql(venue.Address)}, 'Standard', 'Hoàn tiền trước 48 giờ', {Sql(row.Title)})
            ON CONFLICT ("Id") DO UPDATE SET "Title" = EXCLUDED."Title", "Status" = EXCLUDED."Status", "UpdatedAt" = now();
            """);

        await BulkExec($"media banner {i:D2}", $"""
            INSERT INTO media_assets ("Id","OwnerModule","OwnerEntityId","FileName","ContentType","SizeBytes","Kind","StorageProvider","StorageKey","Status","Visibility","CreatedBy","CreatedAt")
            VALUES ({Sql(mediaId)}, 'catalog', {Sql(eventId)}, {Sql($"bulk-{i:D2}-banner.svg")}, 'image/svg+xml', {SvgSize(bannerKey)}, 'Image', {Sql(storageProvider)}, {Sql(bannerKey)}, 'Ready', 'Public', NULL, now());
            """);

        categorySql.AppendLine($"({Sql(eventId)}, (SELECT \"Id\" FROM event_categories WHERE \"Slug\" = {Sql(row.Slug)})),");

        for (var s = 0; s < showTimes.Count; s++)
        {
            var showId = $"dc000000-0000-0000-0000-{(i * 10 + s):D12}";
            var showStatus = showTimes[s].Start < today ? "Completed" : "Scheduled";
            var mapVersionSql = mapVersions.TryGetValue(row.Venue, out var mapVersionId) ? $"'{mapVersionId}'" : "NULL";
            await BulkExec($"show {i:D2}.{s + 1}", $"""
                INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","CreatedAt","UpdatedAt","ConfigRevision","MapVersionId")
                VALUES ({Sql(showId)}, {Sql(eventId)}, {Ts(showTimes[s].Start)}, {Ts(showTimes[s].End)}, {Sql(showStatus)}, now(), now(), 1, {mapVersionSql})
                ON CONFLICT ("Id") DO UPDATE SET "StartAt" = EXCLUDED."StartAt", "MapVersionId" = EXCLUDED."MapVersionId", "UpdatedAt" = now();
                """);
            showCount++;

            // Vé theo địa điểm: venue có khu ngồi → hạng vé Mapped cho từng khu (chọn được
            // ghế trên sơ đồ) + 1 hạng GA cho khu đứng nếu có; venue chỉ có khu đứng → GA.
            // Mỗi suất của cùng sự kiện bán khác nhau: khác hạng vé, khác giá, khác số lượng.
            // Map giữ nguyên một bản của địa điểm (tương đương map giữa các suất).
            var venueSections = sectionsByVenue.GetValueOrDefault(row.Venue) ?? [];
            var seatedSections = venueSections.Where(sec => sec.Type == "Seated").ToList();
            var gaSections = venueSections.Where(sec => sec.Type == "Ga").ToList();
            var slot = s % 3;
            var priceFactor = slot == 0 ? 1m : slot == 1 ? 1.1m : 0.95m;
            var capFactor = slot == 0 ? 1m : slot == 1 ? 0.6m : 0.8m;
            var tiers = new List<(string Name, decimal Factor, int Capacity, string? SectionId, string Mode)>();
            if (seatedSections.Count > 0)
            {
                // Suất chính mở cả 2 khu; suất phụ chỉ mở khu đầu → cơ cấu vé khác nhau.
                var openSections = slot == 0 ? seatedSections : seatedSections.Take(1).ToList();
                for (var k = 0; k < openSections.Count; k++)
                {
                    var sec = openSections[k];
                    tiers.Add(($"Vé {sec.Name}", (k == 0 ? 1m : 1.6m) * priceFactor, sec.Seats, sec.Id, "Mapped"));
                }
                if (gaSections.Count > 0)
                {
                    var gaName = slot == 0 ? $"Vé {gaSections[0].Name}" : "Vé Đứng";
                    tiers.Add((gaName, 0.8m * priceFactor, Math.Max(1, (int)Math.Round(gaSections[0].GaCapacity * capFactor)), null, "GeneralAdmission"));
                }
            }
            else
            {
                // 3 bộ hạng vé khác nhau, xoay theo suất để các suất không giống nhau.
                var pools = row.Slug is "workshop" or "family-kids"
                    ? new[]
                    {
                        new[] { ("Vé Người Lớn", 1m, 150), ("Vé Trẻ Em", 0.6m, 100), ("Vé Gia Đình", 1.5m, 40) },
                        new[] { ("Vé Phổ Thông", 1m, 180), ("Vé Gia Đình", 1.4m, 45), ("Vé Nhóm", 1.8m, 30) },
                        new[] { ("Vé Học Sinh", 0.5m, 120), ("Vé Người Lớn", 1m, 160), ("Vé Gia Đình", 1.5m, 36) },
                    }
                    : new[]
                    {
                        new[] { ("Vé Phổ Thông", 1m, 300), ("Vé VIP", 2m, 60), ("Vé Sinh Viên", 0.7m, 100) },
                        new[] { ("Vé Tiêu Chuẩn", 1m, 220), ("Vé Cao Cấp", 1.8m, 80), ("Vé Nhóm 5 Người", 2.5m, 25) },
                        new[] { ("Vé Người Lớn", 1m, 180), ("Vé Trẻ Em", 0.6m, 90), ("Vé Học Sinh", 0.5m, 70) },
                    };
                foreach (var (name, factor, cap) in pools[slot])
                {
                    tiers.Add((name, factor * priceFactor, Math.Max(1, (int)Math.Round(cap * capFactor)), null, "GeneralAdmission"));
                }
            }

            for (var t = 0; t < tiers.Count; t++)
            {
                var tier = tiers[t];
                var tierNo = i * 100 + s * 10 + t;
                var ticketTypeId = $"dd000000-0000-0000-0000-{tierNo:D12}";
                var price = Math.Round(row.Price * tier.Factor / priceScale, 2);
                var sectionSql = tier.SectionId is null ? "NULL" : Sql(tier.SectionId);
                var description = tier.Mode == "Mapped" ? "Ghế đánh số, chọn chỗ trên sơ đồ." : "Vào cửa tự do (GA), không có ghế đánh số.";

                ticketSql.AppendLine($"({Sql(ticketTypeId)}, {Sql(showId)}, {sectionSql}, {Sql(tier.Name)}, {price:0.00}, {tier.Capacity}, 1, 6, {Ts(today.AddDays(-7))}, {Ts(showTimes[s].Start)}, 'OnSale', now(), now(), {Sql(description)}, 1, {tier.Capacity}, {Sql(tier.Mode)}),");
                ticketCount++;
            }
        }
    }

    await BulkExec("ticket_types", $"""
        INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","SaleStartAt","SaleEndAt","Status","CreatedAt","UpdatedAt","Description","Revision","PlannedCapacity","SalesMode")
        VALUES {ticketSql.ToString().TrimEnd().TrimEnd(',')}
        ON CONFLICT ("Id") DO UPDATE SET "Name" = EXCLUDED."Name", "Price" = EXCLUDED."Price", "UpdatedAt" = now();
        """);

    // Hạng vé Mapped: phân bổ ghế của khu → sinh inventory_units; hạng GA dùng bucket.
    await BulkExec("ticket_type_seat_allocations", """
        INSERT INTO ticket_type_seat_allocations ("ShowId","SeatDefinitionId","TicketTypeId")
        SELECT tt."ShowId", sd."Id", tt."Id" FROM ticket_types tt
        JOIN map_rows r ON r."SectionId" = tt."SeatMapSectionId"
        JOIN map_seat_definitions sd ON sd."RowId" = r."Id" AND sd."IsActive"
        WHERE tt."ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%')
        ON CONFLICT ("ShowId","SeatDefinitionId") DO NOTHING;
        """);

    await BulkExec("inventory_units", """
        INSERT INTO inventory_units ("Id","ShowId","TicketTypeId","SeatDefinitionId","RowLabel","SeatNumber","Status","Version")
        SELECT gen_random_uuid(), a."ShowId", a."TicketTypeId", sd."Id", r."RowLabel", sd."SeatNumber", 'Available', 0
        FROM ticket_type_seat_allocations a JOIN ticket_types tt ON tt."Id" = a."TicketTypeId" AND tt."ShowId" = a."ShowId"
        JOIN map_seat_definitions sd ON sd."Id" = a."SeatDefinitionId" JOIN map_rows r ON r."Id" = sd."RowId"
        WHERE a."ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%')
        ON CONFLICT ("ShowId", "SeatDefinitionId") DO NOTHING;
        """);

    await BulkExec("inventory_buckets", """
        INSERT INTO inventory_buckets ("Id","ShowId","TicketTypeId","SellableCapacity","SoldQuantity","HeldQuantity","Version")
        SELECT gen_random_uuid(), tt."ShowId", tt."Id", tt."Capacity", 0, 0, 0 FROM ticket_types tt
        WHERE tt."ShowId" IN (SELECT "Id" FROM shows WHERE "Id"::text LIKE 'dc000000-%')
          AND NOT EXISTS (SELECT 1 FROM ticket_type_seat_allocations a WHERE a."TicketTypeId" = tt."Id")
        ON CONFLICT ("TicketTypeId") DO NOTHING;
        """);

    await BulkExec("event_category_assignments", $"""
        INSERT INTO event_category_assignments ("EventId","CategoryId") VALUES {categorySql.ToString().TrimEnd().TrimEnd(',')}
        ON CONFLICT DO NOTHING;
        """);

    Console.WriteLine($"  → {rows.Length} sự kiện · {showCount} suất diễn · {ticketCount} hạng vé (GA + Mapped)");

    await tx.CommitAsync();
}

if (storageProvider == "MinIO")
{
    Console.WriteLine("\n== Upload SVG lên MinIO ==");
    var minio = new MinioClient()
        .WithEndpoint(minioEndpoint)
        .WithCredentials(minioAccessKey, minioSecretKey)
        .WithSSL(false)
        .Build();

    if (!await minio.BucketExistsAsync(new BucketExistsArgs().WithBucket(minioBucket)))
    {
        await minio.MakeBucketAsync(new MakeBucketArgs().WithBucket(minioBucket));
        Console.WriteLine($"  + bucket '{minioBucket}'");
    }

    foreach (var (key, content) in pendingUploads)
    {
        using var payload = new MemoryStream(Encoding.UTF8.GetBytes(content));
        await minio.PutObjectAsync(new PutObjectArgs()
            .WithBucket(minioBucket)
            .WithObject(key)
            .WithStreamData(payload)
            .WithObjectSize(payload.Length)
            .WithContentType("image/svg+xml"));
        Console.WriteLine($"  {key,-44} {payload.Length} B");
    }
}
else
{
    Console.WriteLine($"\n== Bỏ qua upload MinIO (provider=Local) — {pendingUploads.Count} file trong {mediaRoot} ==");
}

// --bulk-only: xong phần dữ liệu mẫu là dừng, không đụng seed 3 sự kiện gốc
// (seed gốc có thể đang có đơn/vé thật trong DB dev — guard phía dưới sẽ chặn).
if (bulkOnly)
{
    return 0;
}

// ---------------------------------------------------------------- seed SQL

const string AllEvents = $"'{Event1}','{Event2}','{Event3}'";
const string AllSections = $"'{SecKhanDaiA}','{SecKhanDaiB}','{SecFanpit}','{SecTang1}','{SecSanKhauDung}','{SecCanhDong}','{SecVipStand}'";
const string AllMedia = $"'{MediaBanner1}','{MediaBanner2}','{MediaBanner3}','{MediaMap1}','{MediaMap2}','{MediaMap3}'";

await using var tx = await conn.BeginTransactionAsync();

async Task Exec(string label, string sql)
{
    await using var cmd = new NpgsqlCommand(sql, conn, tx);
    var affected = await cmd.ExecuteNonQueryAsync();
    Console.WriteLine($"  {label,-46} {affected} row(s)");
}

async Task EnsureCanonicalCategories()
{
    await using (var seedCategories = new NpgsqlCommand("""
        INSERT INTO event_categories ("Id","Slug","Name","IsActive","SortOrder","CreatedAt","UpdatedAt")
        VALUES
            ('10000000-0000-0000-0000-000000000001', 'live-music', 'Nhạc sống', true, 0, now(), now()),
            ('10000000-0000-0000-0000-000000000004', 'festival-market', 'Lễ hội & Hội chợ', true, 3, now(), now()),
            ('10000000-0000-0000-0000-000000000008', 'workshop', 'Hội thảo & Workshop', true, 7, now(), now())
        ON CONFLICT ("Slug") DO UPDATE
        SET "IsActive" = true, "Name" = EXCLUDED."Name", "SortOrder" = EXCLUDED."SortOrder",
            "UpdatedAt" = now();
        """, conn, tx))
    {
        await seedCategories.ExecuteNonQueryAsync();
    }

    await using var cmd = new NpgsqlCommand("""
        SELECT COUNT(*)
        FROM event_categories
        WHERE "Slug" IN ('live-music', 'workshop', 'festival-market')
          AND "IsActive" = true;
        """, conn, tx);
    var count = Convert.ToInt32(await cmd.ExecuteScalarAsync());
    if (count != 3)
    {
        throw new InvalidOperationException(
            "DbSeeder requires active canonical categories: live-music, workshop, festival-market. " +
            "Run the Catalog migrations before seeding.");
    }
}

await EnsureCanonicalCategories();
const string ProtectedSeedDataSql = """
    SELECT
    (SELECT COUNT(*) FROM holds WHERE "ShowId" IN ('{Show1}','{Show2}','{Show3}')) +
      (SELECT COUNT(*) FROM orders o JOIN holds h ON h."Id" = o."HoldId" WHERE h."ShowId" IN ('{Show1}','{Show2}','{Show3}')) +
      (SELECT COUNT(*) FROM tickets WHERE "ShowId" IN ('{Show1}','{Show2}','{Show3}')) +
      (SELECT COUNT(*) FROM inventory_units WHERE "ShowId" IN ('{Show1}','{Show2}','{Show3}') AND ("Status" <> 'Available' OR "ActiveHoldId" IS NOT NULL OR "SoldAt" IS NOT NULL)) +
      (SELECT COUNT(*) FROM inventory_buckets WHERE "ShowId" IN ('{Show1}','{Show2}','{Show3}') AND ("SoldQuantity" <> 0 OR "HeldQuantity" <> 0))
    """;
await using (var guard = new NpgsqlCommand(ProtectedSeedDataSql.Replace("{Show1}", Show1).Replace("{Show2}", Show2).Replace("{Show3}", Show3), conn))
{
    var protectedRows = Convert.ToInt64(await guard.ExecuteScalarAsync());
    if (protectedRows > 0)
    {
        Console.Error.WriteLine($"✗ Không thể thay seed: đã phát sinh {protectedRows} hold/order/ticket hoặc inventory đang giữ/đã bán. Dùng database local mới nếu cần reset.");
        return 3;
    }
}
Console.WriteLine("== Xóa phạm vi seed cũ (theo GUID cố định) ==");
await Exec("inventory_buckets (seed)", $"DELETE FROM inventory_buckets WHERE \"ShowId\" IN ('{Show1}','{Show2}','{Show3}');");
await Exec("inventory_units (seed)", $"DELETE FROM inventory_units WHERE \"ShowId\" IN ('{Show1}','{Show2}','{Show3}');");
await Exec("ticket allocations (seed)", $"DELETE FROM ticket_type_seat_allocations WHERE \"ShowId\" IN ('{Show1}','{Show2}','{Show3}');");
await Exec("ticket_types (seed)", $"""
    DELETE FROM ticket_types WHERE "Id" IN ('{TtVip}','{TtStandard}','{TtFanpit}','{TtEarlyBird}','{TtRegular}','{TtFestival}');
    """);
await Exec("events (seed)", $"DELETE FROM events WHERE \"Id\" IN ({AllEvents});");
// map_versions are immutable snapshots; keep stable rows and insert with conflict protection below.
await Exec("map_seat_definitions (seed)", $"DELETE FROM map_seat_definitions WHERE \"RowId\" IN (SELECT \"Id\" FROM map_rows WHERE \"SectionId\" IN ({AllSections}));");
await Exec("map_rows (seed)", $"DELETE FROM map_rows WHERE \"SectionId\" IN ({AllSections});");
await Exec("map_sections (seed)", $"DELETE FROM map_sections WHERE \"Id\" IN ({AllSections});");
await Exec("map_venue_images (seed)", $"DELETE FROM map_venue_images WHERE \"Id\" IN ('{MapImg1}','{MapImg2}','{MapImg3}');");
await Exec("media_assets (seed)", $"DELETE FROM media_assets WHERE \"Id\" IN ({AllMedia});");
await Exec("venues (seed)", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt") VALUES
    ('{Venue1}', 'Nhà Gỗ Âm Nhạc', 'TP. Hồ Chí Minh', 'Quận 3', 'Phường Võ Thị Sáu', '12 Đường Giai Điệu', '{OrganizerId}', '{OrganizationId}', now(), now()),
    ('{Venue2}', 'Không Gian Mở', 'Hà Nội', 'Quận Cầu Giấy', 'Phường Dịch Vọng', '28 Ngõ Sáng Tạo', '{OrganizerId}', '{OrganizationId}', now(), now()),
    ('{Venue3}', 'Vườn Sự Kiện', 'TP. Hồ Chí Minh', 'Thành phố Thủ Đức', 'Phường An Khánh', '5 Đường Cuối Tuần', '{OrganizerId}', '{OrganizationId}', now(), now())
    ON CONFLICT ("Id") DO UPDATE SET "Name"=EXCLUDED."Name", "Province"=EXCLUDED."Province", "District"=EXCLUDED."District",
      "Ward"=EXCLUDED."Ward", "AddressDetail"=EXCLUDED."AddressDetail", "UpdatedAt"=now();
    """);

Console.WriteLine("\n== Media assets (SVG banner + ảnh nền sơ đồ) ==");
// provider ghi vào DB phải trùng Media:StorageProvider của API; ảnh nền sơ đồ phải mang
// Visibility='PublicMapVersion' + PublicMapVersionId để MediaService cho phép đọc ẩn danh
// (IsPublicCatalogImageAsync kiểm tra cả hai, cộng với show đã gán version đó).
async Task InsertMedia(Guid id, string fileName, string contentType, string key, string ownerModule, Guid? ownerEntity, Guid? publicMapVersionId = null)
{
    var size = SvgSize(key);
    var visibility = publicMapVersionId is null ? "Public" : "PublicMapVersion";
    var mapVersion = publicMapVersionId is null ? "NULL" : $"'{publicMapVersionId}'";
    var sql = $"""
        INSERT INTO media_assets ("Id","OwnerModule","OwnerEntityId","FileName","ContentType","SizeBytes","Kind","StorageProvider","StorageKey","Status","Visibility","PublicMapVersionId","CreatedBy","CreatedAt")
        VALUES ('{id}', '{ownerModule}', {(ownerEntity is null ? "NULL" : $"'{ownerEntity}'")}, '{fileName}', '{contentType}', {size}, 'Image', '{storageProvider}', '{key}', 'Ready', '{visibility}', {mapVersion}, NULL, now());
        """;
    await Exec($"{fileName} ({size} B)", sql);
}
await InsertMedia(Guid.Parse(MediaBanner1), "dem-moc-banner.svg", "image/svg+xml", bannerKey1, "catalog", Guid.Parse(Event1));
await InsertMedia(Guid.Parse(MediaBanner2), "open-tech-days-banner.svg", "image/svg+xml", bannerKey2, "catalog", Guid.Parse(Event2));
await InsertMedia(Guid.Parse(MediaBanner3), "sac-mau-cuoi-tuan-banner.svg", "image/svg+xml", bannerKey3, "catalog", Guid.Parse(Event3));
await InsertMedia(Guid.Parse(MediaMap1), "nha-go-am-nhac-map.svg", "image/svg+xml", mapKey1, "mapdefinition", Guid.Parse(Venue1), Guid.Parse(MapVersion1));
await InsertMedia(Guid.Parse(MediaMap2), "khong-gian-mo-map.svg", "image/svg+xml", mapKey2, "mapdefinition", Guid.Parse(Venue2), Guid.Parse(MapVersion2));
await InsertMedia(Guid.Parse(MediaMap3), "vuon-su-kien-map.svg", "image/svg+xml", mapKey3, "mapdefinition", Guid.Parse(Venue3), Guid.Parse(MapVersion3));

Console.WriteLine("\n== Venues ==");
await Exec("Nhà Gỗ Âm Nhạc (hư cấu)", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue1}', 'Nhà Gỗ Âm Nhạc', 'TP. Hồ Chí Minh', 'Quận 3', 'Phường Võ Thị Sáu', '12 Đường Giai Điệu', '{OrganizerId}', '{OrganizationId}', now(), now())
    ON CONFLICT ("Id") DO UPDATE SET "Name"=EXCLUDED."Name", "Province"=EXCLUDED."Province", "District"=EXCLUDED."District", "Ward"=EXCLUDED."Ward", "AddressDetail"=EXCLUDED."AddressDetail", "UpdatedAt"=now();
    """);
await Exec("Không Gian Mở (hư cấu)", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue2}', 'Không Gian Mở', 'Hà Nội', 'Quận Cầu Giấy', 'Phường Dịch Vọng', '28 Ngõ Sáng Tạo', '{OrganizerId}', '{OrganizationId}', now(), now())
    ON CONFLICT ("Id") DO UPDATE SET "Name"=EXCLUDED."Name", "Province"=EXCLUDED."Province", "District"=EXCLUDED."District", "Ward"=EXCLUDED."Ward", "AddressDetail"=EXCLUDED."AddressDetail", "UpdatedAt"=now();
    """);
await Exec("Vườn Sự Kiện (hư cấu)", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue3}', 'Vườn Sự Kiện', 'TP. Hồ Chí Minh', 'Thành phố Thủ Đức', 'Phường An Khánh', '5 Đường Cuối Tuần', '{OrganizerId}', '{OrganizationId}', now(), now())
    ON CONFLICT ("Id") DO UPDATE SET "Name"=EXCLUDED."Name", "Province"=EXCLUDED."Province", "District"=EXCLUDED."District", "Ward"=EXCLUDED."Ward", "AddressDetail"=EXCLUDED."AddressDetail", "UpdatedAt"=now();
    """);

Console.WriteLine("\n== MapDefinition (ảnh nền + sections + rows + seats) ==");
await Exec("map bg v1/v2/v3", $"""
    INSERT INTO map_venue_images ("Id","CatalogVenueId","MapImageUrl","Rotation","CreatedAt") VALUES
    ('{MapImg1}', '{Venue1}', '/api/media/{MediaMap1}/download', 0, now()),
    ('{MapImg2}', '{Venue2}', '/api/media/{MediaMap2}/download', 0, now()),
    ('{MapImg3}', '{Venue3}', '/api/media/{MediaMap3}/download', 0, now());
    """);

// Sections: polygon khớp bố cục ảnh nền 1200x800 (sân khấu trên cùng).
await Exec("sections (2 seated + 5 GA)", $"""
    INSERT INTO map_sections ("Id","CatalogVenueId","Name","Type","PolygonPointsJson","Color","GaCapacity") VALUES
    ('{SecKhanDaiA}',      '{Venue1}', 'Khán đài A',       'Seated', '[80,220,520,220,520,520,80,560]',   '#3b82f6', NULL),
    ('{SecKhanDaiB}',      '{Venue1}', 'Khán đài B',       'Seated', '[680,220,1120,220,1120,560,680,520]', '#f59e0b', NULL),
    ('{SecFanpit}',        '{Venue1}', 'Fanpit',           'Ga',     '[80,600,1120,600,1080,760,120,760]', '#10b981', 500),
    ('{SecTang1}',         '{Venue2}', 'Tầng 1',           'Seated', '[150,240,1050,240,1050,480,150,480]', '#3b82f6', NULL),
    ('{SecSanKhauDung}',   '{Venue2}', 'Sân Khấu Đứng',    'Ga',     '[150,540,1050,540,1000,720,200,720]', '#10b981', 800),
    ('{SecCanhDong}',      '{Venue3}', 'Cánh Đồng Âm Nhạc','Ga',     '[100,320,1100,320,1060,700,140,700]', '#10b981', 2000),
    ('{SecVipStand}',      '{Venue3}', 'VIP Stand',        'Ga',     '[420,180,780,180,780,264,420,264]',   '#ef4444', 60);
    """);

// Rows + seats sinh bằng C# (toạ độ lưới bên trong polygon).
var seatedSpecs = new (Guid SectionId, int Rows, int SeatsPerRow, double X0, double Y0, double Dx, double Dy)[]
{
    (Guid.Parse(SecKhanDaiA), 5, 10, 110, 262, 38, 56),
    (Guid.Parse(SecKhanDaiB), 4, 8, 710, 262, 38, 56),
    (Guid.Parse(SecTang1), 6, 12, 200, 285, 60, 32),
};

string DeterministicGuid(string value) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(value))[..16]).ToString();

static string RowLabel(int i)
{
    const string abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    return abc[i].ToString();
}

var rowsSql = new StringBuilder();
var seatsSql = new StringBuilder();
int totalRows = 0, totalSeats = 0;
foreach (var spec in seatedSpecs)
{
    for (var r = 0; r < spec.Rows; r++)
    {
        var rowId = Guid.Parse(DeterministicGuid($"row:{spec.SectionId:N}:{r}"));
        rowsSql.Append($"\n('{rowId}', '{spec.SectionId}', '{RowLabel(r)}', {r + 1}),");
        for (var s = 1; s <= spec.SeatsPerRow; s++)
        {
            seatsSql.Append($"\n('{DeterministicGuid($"seat:{spec.SectionId:N}:{r}:{s}")}', '{rowId}', '{s}', {spec.X0 + (s - 1) * spec.Dx}, {spec.Y0 + r * spec.Dy}, true),");
            totalSeats++;
        }
        totalRows++;
    }
}
await Exec($"rows ({totalRows})", $"INSERT INTO map_rows (\"Id\",\"SectionId\",\"RowLabel\",\"DisplayOrder\") VALUES {rowsSql.ToString()[..^1]};");
await Exec($"seats active ({totalSeats})", $"INSERT INTO map_seat_definitions (\"Id\",\"RowId\",\"SeatNumber\",\"PositionX\",\"PositionY\",\"IsActive\") VALUES {seatsSql.ToString()[..^1]};");

await Exec("map_versions snapshots (3)", $"""
    INSERT INTO map_versions ("Id","CatalogVenueId","VersionNumber","SchemaVersion","SnapshotJson","CreatedAt") VALUES
    ('{MapVersion1}','{Venue1}',3,1,'{Snapshot(Venue1, MediaMap1, [SecKhanDaiA, SecKhanDaiB, SecFanpit]).Replace("'", "''")}'::jsonb,now()),
    ('{MapVersion2}','{Venue2}',3,1,'{Snapshot(Venue2, MediaMap2, [SecTang1, SecSanKhauDung]).Replace("'", "''")}'::jsonb,now()),
    ('{MapVersion3}','{Venue3}',3,1,'{Snapshot(Venue3, MediaMap3, [SecCanhDong, SecVipStand]).Replace("'", "''")}'::jsonb,now())
    ON CONFLICT ("Id") DO NOTHING;
    """);

Console.WriteLine("\n== Events / Shows / Ticket types ==");

// Event 1 — Đêm Mộc @ Venue1 (+14 ngày)
string Snapshot(string venueId, string imageId, string[] sectionIds)
{
    var sections = sectionIds.Select(sectionId =>
    {
        var id = Guid.Parse(sectionId);
        var seated = seatedSpecs.SingleOrDefault(x => x.SectionId == id);
        var isGa = id == Guid.Parse(SecFanpit) || id == Guid.Parse(SecSanKhauDung)
            || id == Guid.Parse(SecCanhDong) || id == Guid.Parse(SecVipStand);
        var name = id == Guid.Parse(SecKhanDaiA) ? "Khán đài A" : id == Guid.Parse(SecKhanDaiB) ? "Khán đài B"
            : id == Guid.Parse(SecFanpit) ? "Fanpit" : id == Guid.Parse(SecTang1) ? "Tầng 1"
            : id == Guid.Parse(SecSanKhauDung) ? "Sân khấu đứng" : id == Guid.Parse(SecCanhDong) ? "Cánh đồng âm nhạc" : "VIP Stand";
        var rows = isGa ? Array.Empty<object>() : Enumerable.Range(0, seated.Rows).Select(row => (object)new
        {
            id = DeterministicGuid($"row:{id:N}:{row}"), rowLabel = RowLabel(row), displayOrder = row, seatCount = seated.SeatsPerRow,
            seats = Enumerable.Range(1, seated.SeatsPerRow).Select(number => new
            {
                id = DeterministicGuid($"seat:{id:N}:{row}:{number}"), seatNumber = number.ToString(),
                positionX = (decimal?)(seated.X0 + (number - 1) * seated.Dx), positionY = (decimal?)(seated.Y0 + row * seated.Dy), isActive = true
            }).ToArray(), isGenerated = false
        }).ToArray();
        var gaCapacity = id == Guid.Parse(SecFanpit) ? 500 : id == Guid.Parse(SecSanKhauDung) ? 800
            : id == Guid.Parse(SecVipStand) ? 60 : 2000;
        var points = id == Guid.Parse(SecKhanDaiA) ? new double[] { 80, 220, 520, 220, 520, 520, 80, 560 }
            : id == Guid.Parse(SecKhanDaiB) ? new double[] { 680, 220, 1120, 220, 1120, 560, 680, 520 }
            : id == Guid.Parse(SecFanpit) ? new double[] { 80, 600, 1120, 600, 1080, 760, 120, 760 }
            : id == Guid.Parse(SecTang1) ? new double[] { 150, 240, 1050, 240, 1050, 480, 150, 480 }
            : id == Guid.Parse(SecSanKhauDung) ? new double[] { 150, 540, 1050, 540, 1000, 720, 200, 720 }
            : id == Guid.Parse(SecVipStand) ? new double[] { 420, 180, 780, 180, 780, 264, 420, 264 }
            : new double[] { 100, 320, 1100, 320, 1060, 700, 140, 700 };
        var color = id == Guid.Parse(SecVipStand) ? "#ef4444" : isGa ? "#10b981" : "#3b82f6";
        return new { id = sectionId, name, type = isGa ? 0 : 1, points, color, gaCapacity = isGa ? (int?)gaCapacity : null, seatCount = isGa ? 0 : seated.Rows * seated.SeatsPerRow, rows };
    }).ToArray();
    return JsonSerializer.Serialize(new { venueId, mapImageUrl = $"/api/media/{imageId}/download", mapImageRotation = 0, updatedAt = (DateTime?)null, version = 3, sections }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
await Exec("event 1 published", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","VenueName","VenueProvince","VenueDistrict","VenueWard","VenueAddressDetail","BannerMediaId","OrganizerId","OrganizationId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","Currency","CreatedAt","UpdatedAt")
    VALUES ('{Event1}', 'Đêm Mộc: Giai Điệu Thành Phố',
        '<p>Đêm nhạc acoustic ấm cúng với nghệ sĩ độc lập và khách mời. Khán đài A/B có ghế đánh số; Fanpit dành cho khán giả đứng gần sân khấu.</p>',
        'live-music', 'Offline', '{Venue1}', 'Nhà Gỗ Âm Nhạc', 'TP. Hồ Chí Minh', 'Quận 3', 'Phường Võ Thị Sáu', '12 Đường Giai Điệu', '{MediaBanner1}', '{OrganizerId}', '{OrganizationId}', true,
        'Mộc Live Collective', 'Nhóm tổ chức chương trình âm nhạc độc lập tại TP. Hồ Chí Minh.',
        date_trunc('day', now()) + interval '14 days' + interval '19 hours',
        date_trunc('day', now()) + interval '14 days' + interval '22 hours',
        'Published', now(), 'E-Ticket', 'No-Refund',
        'Hỗ trợ Mộc Live', '0900000101', 'nhac acoustic, nhac truc tiep, dem moc', 'VND', now(), now());
    """);
await Exec("category event 1", $"INSERT INTO event_category_assignments (\"EventId\",\"CategoryId\") VALUES ('{Event1}','10000000-0000-0000-0000-000000000001');");
await Exec("show 1", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","MapVersionId","CreatedAt","UpdatedAt")
    VALUES ('{Show1}', '{Event1}',
        date_trunc('day', now()) + interval '14 days' + interval '19 hours',
        date_trunc('day', now()) + interval '14 days' + interval '22 hours',
        'Scheduled', '{MapVersion1}', now(), now());
    """);
await Exec("tickets event 1 (VIP/Std/Fanpit)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","SalesMode","PlannedCapacity","CreatedAt","UpdatedAt") VALUES
    ('{TtVip}',      '{Show1}', '{SecKhanDaiA}', 'VIP - Khán đài A',       1200000, 50,  1, 4, 'Ghế đánh số, vị trí gần sân khấu.', now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', 'Mapped', 50, now(), now()),
    ('{TtStandard}', '{Show1}', '{SecKhanDaiB}', 'Phổ thông - Khán đài B', 700000, 32,  1, 6, 'Ghế đánh số, tầm nhìn rộng.', now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', 'Mapped', 32, now(), now()),
    ('{TtFanpit}',   '{Show1}', '{SecFanpit}',   'Fanpit đứng',             450000, 400, 1, 4, 'Khu vực đứng cạnh sân khấu, sức chứa giới hạn.', now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', 'Mapped', 400, now(), now());
    """);

// Event 2 — Open Tech Days USD, dùng riêng cho PayPal sandbox (+30 ngày)
await Exec("event 2 published (USD)", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","VenueName","VenueProvince","VenueDistrict","VenueWard","VenueAddressDetail","BannerMediaId","OrganizerId","OrganizationId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","Currency","CreatedAt","UpdatedAt")
    VALUES ('{Event2}', 'Ngày Hội Công Nghệ Mở',
        '<p>Gặp gỡ cộng đồng công nghệ qua các phiên chia sẻ về phần mềm mở, thiết kế sản phẩm và dữ liệu. Ghế ngồi có đánh số; vé khu giao lưu đứng được bán theo sức chứa.</p>',
        'workshop', 'Offline', '{Venue2}', 'Không Gian Mở', 'Hà Nội', 'Quận Cầu Giấy', 'Phường Dịch Vọng', '28 Ngõ Sáng Tạo', '{MediaBanner2}', '{OrganizerId}', '{OrganizationId}', true,
        'Open Tech Community', 'Cộng đồng chia sẻ kiến thức công nghệ tại Hà Nội.',
        date_trunc('day', now()) + interval '30 days' + interval '8 hours' + interval '30 minutes',
        date_trunc('day', now()) + interval '30 days' + interval '17 hours',
        'Published', now(), 'E-Ticket', 'Refundable',
        'Hỗ trợ Open Tech', '0900000102', 'open tech, cong nghe mo, workshop', 'USD', now(), now());
    """);
await Exec("category event 2", $"INSERT INTO event_category_assignments (\"EventId\",\"CategoryId\") VALUES ('{Event2}','10000000-0000-0000-0000-000000000008');");
await Exec("show 2", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","MapVersionId","CreatedAt","UpdatedAt")
    VALUES ('{Show2}', '{Event2}',
        date_trunc('day', now()) + interval '30 days' + interval '8 hours' + interval '30 minutes',
        date_trunc('day', now()) + interval '30 days' + interval '17 hours',
        'Scheduled', '{MapVersion2}', now(), now());
    """);
await Exec("tickets event 2 (EarlyBird/Regular)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","SalesMode","PlannedCapacity","CreatedAt","UpdatedAt") VALUES
    ('{TtEarlyBird}', '{Show2}', '{SecTang1}',        'Vé sớm - ghế đánh số', 9, 72, 1, 5, 'Ghế đánh số tại khu Tầng 1.', now() - interval '1 day', date_trunc('day', now()) + interval '29 days' + interval '23 hours', 'OnSale', 'Mapped', 72, now(), now()),
    ('{TtRegular}',   '{Show2}', '{SecSanKhauDung}',  'Vé tiêu chuẩn - khu giao lưu', 5, 500, 1, 5, 'Khu giao lưu đứng, sức chứa giới hạn.', now() - interval '1 day', date_trunc('day', now()) + interval '29 days' + interval '23 hours', 'OnSale', 'Mapped', 500, now(), now());
    """);

await Exec("event 3 published", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","VenueName","VenueProvince","VenueDistrict","VenueWard","VenueAddressDetail","BannerMediaId","OrganizerId","OrganizationId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","Currency","CreatedAt","UpdatedAt")
    VALUES ('{Event3}', 'Sắc Màu Cuối Tuần',
        '<p>Lễ hội ngoài trời kết hợp âm nhạc, ẩm thực địa phương và gian hàng thủ công. Vé phổ thông vào khu vực Cánh Đồng Âm Nhạc.</p>',
        'festival-market', 'Offline', '{Venue3}', 'Vườn Sự Kiện', 'TP. Hồ Chí Minh', 'Thành phố Thủ Đức', 'Phường An Khánh', '5 Đường Cuối Tuần', '{MediaBanner3}', '{OrganizerId}', '{OrganizationId}', false,
        'Vườn Cuối Tuần', 'Nhóm tổ chức sự kiện cộng đồng tại TP. Hồ Chí Minh.',
        date_trunc('day', now()) + interval '45 days' + interval '15 hours',
        date_trunc('day', now()) + interval '45 days' + interval '21 hours',
        'Published', now(), 'E-Ticket', 'No-Refund',
        'Hỗ trợ Vườn Cuối Tuần', '0900000103', 'le hoi ngoai troi, am nhac, am thuc', 'VND', now(), now());
    """);
await Exec("category event 3", $"INSERT INTO event_category_assignments (\"EventId\",\"CategoryId\") VALUES ('{Event3}','10000000-0000-0000-0000-000000000004');");
await Exec("show 3", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","MapVersionId","CreatedAt","UpdatedAt")
    VALUES ('{Show3}', '{Event3}', date_trunc('day', now()) + interval '45 days' + interval '15 hours',
        date_trunc('day', now()) + interval '45 days' + interval '21 hours', 'Scheduled', '{MapVersion3}', now(), now());
    """);
await Exec("ticket event 3 (GA)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","SalesMode","PlannedCapacity","CreatedAt","UpdatedAt")
    VALUES ('{TtFestival}', '{Show3}', '{SecCanhDong}', 'Vé vào cổng', 350000, 1500, 1, 8,
        'Vé khu vực đứng Cánh Đồng Âm Nhạc; không chọn ghế.', now() - interval '1 day', date_trunc('day', now()) + interval '45 days' + interval '14 hours',
        'OnSale', 'Mapped', 1500, now(), now());
    """);

// ================================================================ Mở rộng demo
// 12 sự kiện mới trên 3 tổ chức. Bộ 3 sự kiện gốc (c110…) giữ nguyên để
// docs/datn/12-demo-flow.md và các ảnh cũ vẫn đúng.
//
// Tổ chức KHÔNG hardcode id: chúng được tạo qua API Identity bởi
// scripts/demo-identity-provision.ps1, seeder chỉ tra theo slug.
// Seeder chỉ sở hữu nội dung catalog; không ghi trạng thái tài chính/vé/check-in.
Console.WriteLine("\n== Mở rộng: 3 tổ chức · 12 sự kiện · 6 địa điểm ==");

Guid ExpandedGuid(string prefix, int index) => Guid.Parse($"{prefix}-0000-0000-0000-{index:D12}");

ExpandedSpec[] ExpandedSpecs =
{
    new(ExpandedGuid("c1200000", 1), "a", "1", "Đêm Nhạc Thính Phòng Mùa Đông", "live-music", "Published", 10, 19, "VND", "Mộc Live Collective", true),
    new(ExpandedGuid("c1200000", 2), "a", "6", "Lễ Hội Indie Sân Sau", "live-music", "Published", 18, 17, "VND", "Mộc Live Collective", false),
    new(ExpandedGuid("c1200000", 3), "a", "2", "Workshop Sáng Tác Cùng Nghệ Sĩ", "workshop", "Draft", 25, 9, "VND", "Mộc Live Collective", false),
    new(ExpandedGuid("c1200000", 4), "a", "1", "Live Mộc & Bạn Mùa 2", "live-music", "Completed", -45, 19, "VND", "Mộc Live Collective", false),
    new(ExpandedGuid("c1200000", 5), "b", "5", "Ngày Hội AI Ứng Dụng", "workshop", "Published", 12, 8, "USD", "Open Tech Community", true),
    new(ExpandedGuid("c1200000", 6), "b", "5", "Hội Thảo Bảo Mật 2026", "workshop", "Draft", 22, 8, "VND", "Open Tech Community", false),
    new(ExpandedGuid("c1200000", 7), "b", "4", "Triển Lãm Giải Pháp Số", "festival-market", "Published", 30, 9, "USD", "Open Tech Community", false),
    new(ExpandedGuid("c1200000", 8), "b", "5", "Demo Day Khởi Nghiệp", "workshop", "Cancelled", 35, 13, "VND", "Open Tech Community", false),
    new(ExpandedGuid("c1200000", 9), "c", "6", "Lễ Hội Ẩm Thực Cửa Nam", "festival-market", "Published", 16, 10, "USD", "Vườn Cuối Tuần", true),
    new(ExpandedGuid("c1200000", 10), "c", "4", "Đêm Văn Nghệ Quê Hương", "live-music", "Completed", -30, 19, "VND", "Vườn Cuối Tuần", false),
    new(ExpandedGuid("c1200000", 11), "c", "2", "Triển Lãm Tranh Dân Gian", "festival-market", "Draft", 40, 9, "VND", "Vườn Cuối Tuần", false),
    new(ExpandedGuid("c1200000", 12), "c", "3", "Hội Chợ Sách Mùa Hè", "festival-market", "Published", 50, 8, "USD", "Vườn Cuối Tuần", false)
};
string[] ExpandedTitles = ExpandedSpecs.Select(x => x.Title).ToArray();
string[] ExpandedSubtitles =
{
    "Nhạc thính phòng · TP. Hồ Chí Minh", "Sân khấu ngoài trời · Đà Nẵng", "Workshop nghệ sĩ · Hà Nội",
    "Đêm nhạc tri ân · TP. Hồ Chí Minh", "Công nghệ · Hà Nội", "An toàn thông tin · Hà Nội",
    "Triển lãm · TP. Hồ Chí Minh", "Khởi nghiệp · Hà Nội", "Ẩm thực · Đà Nẵng",
    "Văn nghệ dân gian · TP. Hồ Chí Minh", "Mỹ thuật · Hà Nội", "Sách · TP. Hồ Chí Minh"
};

var orgIds = new Dictionary<string, Guid>();
foreach (var (key, slug) in new[] { ("a", "san-khau-moc"), ("b", "su-kien-so"), ("c", "van-hoa-cua-nam") })
{
    await using var orgCmd = new NpgsqlCommand(
        "SELECT id::text FROM identity.organizations WHERE slug = @slug AND status = 'active' ORDER BY created_at LIMIT 1",
        conn, tx);
    orgCmd.Parameters.AddWithValue("slug", slug);
    if (await orgCmd.ExecuteScalarAsync() is not string orgId)
        throw new InvalidOperationException($"Organization '{slug}' chưa tồn tại — chạy scripts/demo-identity-provision.ps1 trước.");
    orgIds[key] = Guid.Parse(orgId);
    Console.WriteLine($"  + tổ chức {key} = {slug} ({orgId})");
}

// 3 địa điểm mới (chỉ GA) — 3 địa điểm cũ đã tạo ở trên.
// Mỗi venue GA có 2 section: ticket_types bị unique (ShowId, SeatMapSectionId)
// nên 2 hạng vé của cùng show phải gắn 2 section khác nhau.
var newVenues = new (Guid Id, string Name, string Province, string District, string Ward, string Address, Guid Section, int GaCap, Guid VipSection, int VipCap)[]
{
    (ExpandedGuid("b4000000", 1), "Bãi Biển Mỹ Khê", "Đà Nẵng", "Quận Ngũ Hành Sơn", "Phường Mỹ Khê", "1 Đường Võ Nguyên Giáp", ExpandedGuid("b4100000", 1), 1500, ExpandedGuid("b4150000", 1), 120),
    (ExpandedGuid("b4000000", 2), "Quảng Trường Trung Tâm", "Hà Nội", "Quận Hoàn Kiếm", "Phường Tràng Tiền", "2 Quảng trường Đông Kinh Nghĩa Thục", ExpandedGuid("b4100000", 2), 1200, ExpandedGuid("b4150000", 2), 150),
    (ExpandedGuid("b4000000", 3), "Sân Vận Động Mini", "TP. Hồ Chí Minh", "Quận 7", "Phường Tân Phú", "9 Đường Thể Thao", ExpandedGuid("b4100000", 3), 800, ExpandedGuid("b4150000", 3), 100)
};

await Exec("expanded venues (seed)", $"""
    DELETE FROM map_versions WHERE "Id" IN ('{ExpandedGuid("b4400000", 1)}','{ExpandedGuid("b4400000", 2)}','{ExpandedGuid("b4400000", 3)}');
    DELETE FROM map_venue_images WHERE "CatalogVenueId" IN ('{newVenues[0].Id}','{newVenues[1].Id}','{newVenues[2].Id}');
    DELETE FROM map_sections WHERE "CatalogVenueId" IN ('{newVenues[0].Id}','{newVenues[1].Id}','{newVenues[2].Id}');
    DELETE FROM media_assets WHERE "Id" IN ('{ExpandedGuid("b4300000", 1)}','{ExpandedGuid("b4300000", 2)}','{ExpandedGuid("b4300000", 3)}');
    DELETE FROM venues WHERE "Id" IN ('{newVenues[0].Id}','{newVenues[1].Id}','{newVenues[2].Id}');
    """);

foreach (var v in newVenues)
{
    await Exec($"venue {v.Name} (hư cấu)", $"""
        INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
        VALUES ('{v.Id}', '{v.Name}', '{v.Province}', '{v.District}', '{v.Ward}', '{v.Address}', '{OrganizerId}', '{orgIds["a"]}', now(), now())
        ON CONFLICT ("Id") DO UPDATE SET "Name" = EXCLUDED."Name", "UpdatedAt" = now();
        """);
    await Exec($"section GA {v.Name}", $"""
        INSERT INTO map_sections ("Id","CatalogVenueId","Name","Type","PolygonPointsJson","Color","GaCapacity") VALUES
        ('{v.Section}', '{v.Id}', 'Khu vực đứng', 'Ga', '[120,300,1080,300,1020,720,180,720]', '#10b981', {v.GaCap}),
        ('{v.VipSection}', '{v.Id}', 'Khu VIP', 'Ga', '[120,190,1080,190,1080,264,120,264]', '#ef4444', {v.VipCap})
        ON CONFLICT ("Id") DO UPDATE SET "GaCapacity" = EXCLUDED."GaCapacity";
        """);
}

// Banner mỗi sự kiện + ảnh nền sơ đồ mỗi địa điểm mới (upload MinIO trước transaction).
var expandedBanners = new List<(Guid EventId, Guid MediaId, string Key)>();
for (var i = 0; i < ExpandedSpecs.Length; i++)
{
    var mediaId = ExpandedGuid("b4500000", i + 1);
    SaveSvg("catalog", mediaId, BannerSvg(ExpandedTitles[i], ExpandedSubtitles[i], i % 2 == 0 ? "#0f766e" : "#1d4ed8", i % 2 == 0 ? "#134e4a" : "#312e81"), out var key);
    expandedBanners.Add((ExpandedSpecs[i].EventId, mediaId, key));
}
for (var i = 0; i < 3; i++)
{
    var mediaId = ExpandedGuid("b4300000", i + 1);
    SaveSvg("mapdefinition", mediaId, FloorplanSvg(), out _);
    await Exec($"map bg {newVenues[i].Name}", $"""
        INSERT INTO map_venue_images ("Id","CatalogVenueId","MapImageUrl","Rotation","CreatedAt")
        VALUES ('{ExpandedGuid("b4200000", i + 1)}', '{newVenues[i].Id}', '/api/media/{mediaId}/download', 0, now());
        """);
    await Exec($"map version {newVenues[i].Name}", $"""
        INSERT INTO map_versions ("Id","CatalogVenueId","VersionNumber","SchemaVersion","SnapshotJson","CreatedAt")
        VALUES ('{ExpandedGuid("b4400000", i + 1)}', '{newVenues[i].Id}', 1, 1,
          '{ExpandedSnapshot(newVenues[i].Id, mediaId, newVenues[i].Section, "Khu vực đứng", newVenues[i].GaCap, newVenues[i].VipSection, newVenues[i].VipCap)}'::jsonb, now());
        """);
}

string ExpandedSnapshot(Guid venueId, Guid imageId, Guid sectionId, string sectionName, int gaCap, Guid vipSectionId, int vipCap)
{
    var main = new
    {
        id = sectionId.ToString(), name = sectionName, type = 0, points = new double[] { 120, 300, 1080, 300, 1020, 720, 180, 720 },
        color = "#10b981", gaCapacity = (int?)gaCap, seatCount = 0, rows = Array.Empty<object>()
    };
    var vip = new
    {
        id = vipSectionId.ToString(), name = "Khu VIP", type = 0, points = new double[] { 120, 190, 1080, 190, 1080, 264, 120, 264 },
        color = "#ef4444", gaCapacity = (int?)vipCap, seatCount = 0, rows = Array.Empty<object>()
    };
    return JsonSerializer.Serialize(new
    {
        venueId = venueId.ToString(), mapImageUrl = $"/api/media/{imageId}/download", mapImageRotation = 0,
        updatedAt = (DateTime?)null, version = 1, sections = new[] { main, vip }
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

// SVG mới phải được upload TRƯỚC transaction (cùng lý do như lô banner gốc):
// upload nằm ở phần media phía trên nên phải chạy lại cho các key mới ở đây.
if (storageProvider == "MinIO")
{
    var newUploads = pendingUploads.Where(u => u.Key.Contains("/b4", StringComparison.Ordinal)
        || u.Key.Contains("/b45", StringComparison.Ordinal)).ToList();
    var minioExpanded = new MinioClient()
        .WithEndpoint(minioEndpoint)
        .WithCredentials(minioAccessKey, minioSecretKey)
        .WithSSL(false)
        .Build();
    foreach (var (key, content) in newUploads)
    {
        using var payload = new MemoryStream(Encoding.UTF8.GetBytes(content));
        await minioExpanded.PutObjectAsync(new PutObjectArgs()
            .WithBucket(minioBucket)
            .WithObject(key)
            .WithStreamData(payload)
            .WithObjectSize(payload.Length)
            .WithContentType("image/svg+xml"));
        Console.WriteLine($"  + {key,-44} {payload.Length} B");
    }
    Console.WriteLine($"  → đã upload {newUploads.Count} file SVG mới");
}

// Xoá theo đúng GUID demo: chạy lại không nhân bản và không chạm dữ liệu khác.
var expandedEventIds = string.Join(",", ExpandedSpecs.Select(x => $"'{x.EventId}'"));
await Exec("expanded (seed) delete", $"""
    DELETE FROM inventory_units WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "EventId" IN ({expandedEventIds}));
    DELETE FROM inventory_buckets WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "EventId" IN ({expandedEventIds}));
    DELETE FROM ticket_type_seat_allocations WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "EventId" IN ({expandedEventIds}));
    DELETE FROM ticket_types WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "EventId" IN ({expandedEventIds}));
    DELETE FROM shows WHERE "EventId" IN ({expandedEventIds});
    DELETE FROM event_category_assignments WHERE "EventId" IN ({expandedEventIds});
    DELETE FROM events WHERE "Id" IN ({expandedEventIds});
    DELETE FROM media_assets WHERE "Id" IN ({string.Join(",", ExpandedSpecs.Select((_, i) => $"'{ExpandedGuid("b4500000", i + 1)}'"))});
    """);

int expandedShowSeq = 1, expandedTypeSeq = 1;
string[] typeNames = { "Vé Phổ Thông", "Vé Ghế" };
var gaOnlyNames = new[] { "Vé Phổ Thông", "Vé VIP" };

for (var i = 0; i < ExpandedSpecs.Length; i++)
{
    var spec = ExpandedSpecs[i];
    var evId = spec.EventId;
    var orgId = orgIds[spec.OrgKey];
    var venue = spec.VenueKey switch
    {
        "1" => new ExpandedVenue(Venue1, "Nhà Gỗ Âm Nhạc", "TP. Hồ Chí Minh", "Quận 3", "Phường Võ Thị Sáu", "12 Đường Giai Điệu", SecFanpit, 500, Guid.Parse(SecKhanDaiA), 50, MapVersion1),
        "2" => new ExpandedVenue(Venue2, "Không Gian Mở", "Hà Nội", "Quận Cầu Giấy", "Phường Dịch Vọng", "28 Ngõ Sáng Tạo", SecSanKhauDung, 800, Guid.Parse(SecTang1), 72, MapVersion2),
        "3" => new ExpandedVenue(Venue3, "Vườn Sự Kiện", "TP. Hồ Chí Minh", "Thành phố Thủ Đức", "Phường An Khánh", "5 Đường Cuối Tuần", SecCanhDong, 2000, null, 0, MapVersion3, SecVipStand, 60),
        "4" => new ExpandedVenue(newVenues[0].Id.ToString(), newVenues[0].Name, newVenues[0].Province, newVenues[0].District, newVenues[0].Ward, newVenues[0].Address, newVenues[0].Section.ToString(), newVenues[0].GaCap, null, 0, ExpandedGuid("b4400000", 1).ToString(), newVenues[0].VipSection.ToString(), newVenues[0].VipCap),
        "5" => new ExpandedVenue(newVenues[1].Id.ToString(), newVenues[1].Name, newVenues[1].Province, newVenues[1].District, newVenues[1].Ward, newVenues[1].Address, newVenues[1].Section.ToString(), newVenues[1].GaCap, null, 0, ExpandedGuid("b4400000", 2).ToString(), newVenues[1].VipSection.ToString(), newVenues[1].VipCap),
        _ => new ExpandedVenue(newVenues[2].Id.ToString(), newVenues[2].Name, newVenues[2].Province, newVenues[2].District, newVenues[2].Ward, newVenues[2].Address, newVenues[2].Section.ToString(), newVenues[2].GaCap, null, 0, ExpandedGuid("b4400000", 3).ToString(), newVenues[2].VipSection.ToString(), newVenues[2].VipCap)
    };

    var banner = expandedBanners[i];
    var approved = spec.Status is "Published" or "Completed" ? "now()" : "NULL";
    var showStatus = spec.Status switch { "Completed" => "Completed", "Cancelled" => "Cancelled", _ => "Scheduled" };
    var ticketStatus = spec.Status switch { "Published" => "OnSale", "Completed" or "Cancelled" => "Closed", _ => "Scheduled" };
    var saleStart = spec.Status == "Draft" ? "now() + interval '1 day'" : "now() - interval '2 days'";

    await Exec($"event {spec.Title} [{spec.Status}]", $"""
        INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","VenueName","VenueProvince","VenueDistrict","VenueWard","VenueAddressDetail","BannerMediaId","OrganizerId","OrganizationId","IsFeatured",
            "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
            "SupportContactName","SupportContactPhone","SeoKeywords","Currency","CreatedAt","UpdatedAt")
        VALUES ('{evId}', '{spec.Title}', '<p>Sự kiện demo hư cấu dùng cho dữ liệu trình diễn local. Không gắn với ban tổ chức thật.</p>',
            '{spec.Category}', 'Offline', '{venue.Id}', '{venue.Name}', '{venue.Province}', '{venue.District}', '{venue.Ward}', '{venue.Address}', '{banner.MediaId}', '{OrganizerId}', '{orgId}', false,
            '{spec.OrganizerName}', 'Nhà tổ chức hư cấu trong bộ dữ liệu demo local.',
            date_trunc('day', now()) + interval '{spec.DayOffset} days' + interval '{spec.Hour} hours',
            date_trunc('day', now()) + interval '{spec.DayOffset} days' + interval '{spec.Hour + 4} hours',
            '{spec.Status}', {approved}, 'E-Ticket', 'Refundable',
            'Hỗ trợ ban tổ chức', '0900000900', 'demo, su kien hinh thuc te, {spec.Category}', '{spec.Currency}', now(), now());
        """);
    await Exec($"category {spec.Title}",
        $"INSERT INTO event_category_assignments (\"EventId\",\"CategoryId\") SELECT '{evId}', \"Id\" FROM event_categories WHERE \"Slug\" = '{spec.Category}';");
    await InsertMedia(banner.MediaId, $"expanded-{banner.MediaId:N}.svg", "image/svg+xml", banner.Key, "catalog", evId);

    var showCount = spec.ThirdShow ? 3 : 2;
    for (var s = 0; s < showCount; s++)
    {
        var showId = ExpandedGuid("a4000000", expandedShowSeq++);
        var showStart = spec.DayOffset + s * 7;
        await Exec($"show {s + 1} · {spec.Title}", $"""
            INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","MapVersionId","CreatedAt","UpdatedAt")
            VALUES ('{showId}', '{evId}',
                date_trunc('day', now()) + interval '{showStart} days' + interval '{spec.Hour} hours',
                date_trunc('day', now()) + interval '{showStart} days' + interval '{spec.Hour + 4} hours',
                '{showStatus}', '{venue.Map}', now(), now());
            """);

        // 2 hạng vé mỗi suất: 1 GA + 1 ghế (nếu địa điểm có ghế) hoặc 1 VIP GA.
        (Guid Section, string Name, int Cap, int Price)[] typeDefs = venue.Seated is { } seatedSection
            ? new[] { (Section: Guid.Parse(venue.Ga), Name: typeNames[0], Cap: venue.GaCap, Price: 250000), (Section: seatedSection, Name: typeNames[1], Cap: venue.SeatedCap, Price: 500000) }
            : new[] { (Section: Guid.Parse(venue.Ga), Name: gaOnlyNames[0], Cap: venue.GaCap, Price: 250000), (Section: Guid.Parse(venue.Vip!), Name: gaOnlyNames[1], Cap: venue.VipCap, Price: 750000) };

        foreach (var def in typeDefs)
        {
            var typeId = ExpandedGuid("a4100000", expandedTypeSeq++);
            var price = spec.Currency == "USD" ? (def.Price >= 500000 ? 45 : 15) : def.Price;
            await Exec($"ticket {def.Name} · {spec.Title} show {s + 1}", $"""
                INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","SalesMode","PlannedCapacity","CreatedAt","UpdatedAt")
                VALUES ('{typeId}', '{showId}', '{def.Section}', '{def.Name}', {price}, {def.Cap}, 1, 6,
                    'Hạng vé demo cho {spec.Title}.', {saleStart},
                    date_trunc('day', now()) + interval '{showStart} days' + interval '{spec.Hour - 1} hours',
                    '{ticketStatus}', 'Mapped', {def.Cap}, now(), now());
                """);
        }
    }
}

Console.WriteLine($"  → {expandedShowSeq - 1} suất diễn mới, {expandedTypeSeq - 1} hạng vé mới");
if (expandedShowSeq - 1 != 27) throw new InvalidOperationException($"Số suất diễn mở rộng phải là 27, đang là {expandedShowSeq - 1}.");
if (expandedTypeSeq - 1 != 54) throw new InvalidOperationException($"Số hạng vé mở rộng phải là 54, đang là {expandedTypeSeq - 1}.");

await Exec("ticket allocations", $"""
    INSERT INTO ticket_type_seat_allocations ("ShowId","SeatDefinitionId","TicketTypeId")
    SELECT tt."ShowId", sd."Id", tt."Id" FROM ticket_types tt
    JOIN map_rows r ON r."SectionId" = tt."SeatMapSectionId"
    JOIN map_seat_definitions sd ON sd."RowId" = r."Id" AND sd."IsActive"
    ON CONFLICT ("ShowId","SeatDefinitionId") DO NOTHING;
    """);
await Exec("inventory_units", $"""
    INSERT INTO inventory_units ("Id","ShowId","TicketTypeId","SeatDefinitionId","RowLabel","SeatNumber","Status","Version")
    SELECT gen_random_uuid(), a."ShowId", a."TicketTypeId", sd."Id", r."RowLabel", sd."SeatNumber", 'Available', 0
    FROM ticket_type_seat_allocations a JOIN ticket_types tt ON tt."Id" = a."TicketTypeId" AND tt."ShowId" = a."ShowId"
    JOIN map_seat_definitions sd ON sd."Id" = a."SeatDefinitionId" JOIN map_rows r ON r."Id" = sd."RowId"
    ON CONFLICT ("ShowId", "SeatDefinitionId") DO NOTHING;
    """);
await using (var inventoryMismatch = new NpgsqlCommand($"""
    SELECT COUNT(*) FROM inventory_units u
    JOIN ticket_type_seat_allocations a ON a."ShowId" = u."ShowId" AND a."SeatDefinitionId" = u."SeatDefinitionId"
    WHERE u."TicketTypeId" <> a."TicketTypeId";
    """, conn, tx))
{
    if (Convert.ToInt32(await inventoryMismatch.ExecuteScalarAsync()) > 0)
        throw new InvalidOperationException("Existing inventory does not match the seeded ticket allocation; refusing to continue.");
}
// Hạng vé GA (không có ghế cụ thể) dùng bucket theo sức chứa.
await Exec("inventory_buckets", $"""
    INSERT INTO inventory_buckets ("Id","ShowId","TicketTypeId","SellableCapacity","SoldQuantity","HeldQuantity","Version")
    SELECT gen_random_uuid(), tt."ShowId", tt."Id", tt."Capacity", 0, 0, 0 FROM ticket_types tt
    WHERE NOT EXISTS (SELECT 1 FROM ticket_type_seat_allocations a WHERE a."TicketTypeId" = tt."Id")
    ON CONFLICT ("TicketTypeId") DO NOTHING;
    """);await tx.CommitAsync();
Console.WriteLine("\n✓ Seed hoàn tất (transaction committed).");

await PrintSummaryAsync(conn, "(sau khi seed)");
return 0;


// ---------------------------------------------------------------- summary

async Task PrintSummaryAsync(NpgsqlConnection conn, string phase)
{
    Console.WriteLine($"\n===== TÓM TẮT DỮ LIỆU {phase} =====");

    async Task Table(string title, string sql)
    {
        Console.WriteLine($"\n-- {title}");
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        do
        {
            while (await reader.ReadAsync())
            {
                var cells = new string[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++) cells[i] = reader.IsDBNull(i) ? "NULL" : reader.GetValue(i)?.ToString() ?? "";
                Console.WriteLine("  " + string.Join(" | ", cells));
            }
        } while (await reader.NextResultAsync());
    }

    await Table("Demo venues", $"SELECT \"Id\", \"Name\", \"Province\" FROM venues WHERE \"Id\" IN ('{Venue1}','{Venue2}','{Venue3}') ORDER BY \"Id\"");
    await Table("Demo events / shows", $"""
        SELECT e."Id",e."Title",e."Currency",e."Status",s."Id" AS "ShowId",s."StartAt"::date AS "ShowDate"
        FROM events e JOIN shows s ON s."EventId"=e."Id" WHERE e."Id" IN ({AllEvents}) ORDER BY e."StartAt"
        """);
    await Table("Ticket types (kèm section)", $"""
        SELECT tt."Name" AS ticket, tt."Price", tt."Capacity", COALESCE(s."Name", '(GA thuần — không gắn section)') AS section, s."Type"
        FROM ticket_types tt LEFT JOIN map_sections s ON s."Id" = tt."SeatMapSectionId"
        WHERE tt."Id" IN ('{TtVip}','{TtStandard}','{TtFanpit}','{TtEarlyBird}','{TtRegular}','{TtFestival}') ORDER BY tt."Name"
        """);
    await Table("Sơ đồ theo venue", $"""
        SELECT v."Name" AS venue, s."Name" AS section, s."Type",
               COUNT(DISTINCT r."Id") AS rows,
               COUNT(sd."Id") FILTER (WHERE sd."IsActive") AS seats_active,
               s."GaCapacity"
        FROM map_sections s
        JOIN venues v ON v."Id" = s."CatalogVenueId"
        LEFT JOIN map_rows r ON r."SectionId" = s."Id"
        LEFT JOIN map_seat_definitions sd ON sd."RowId" = r."Id"
        WHERE s."Id" IN ({AllSections})
        GROUP BY v."Name", s."Name", s."Type", s."GaCapacity"
        ORDER BY v."Name", s."Name"
        """);
    await Table("Inventory totals", $"""
        SELECT s."Id" AS "ShowId", count(DISTINCT u."Id") AS "SeatUnits", count(DISTINCT b."Id") AS "GaBuckets",
               COALESCE(max(b."SellableCapacity"),0) AS "GaCapacity"
        FROM shows s LEFT JOIN inventory_units u ON u."ShowId"=s."Id" LEFT JOIN inventory_buckets b ON b."ShowId"=s."Id"
        WHERE s."Id" IN ('{Show1}','{Show2}','{Show3}') GROUP BY s."Id" ORDER BY s."Id"
        """);
    await Table("Demo media assets", $"SELECT \"FileName\", \"StorageProvider\", \"Visibility\", COALESCE(\"PublicMapVersionId\"::text,'-') AS map_version, \"SizeBytes\" FROM media_assets WHERE \"Id\" IN ({AllMedia}) ORDER BY \"FileName\"");

    Console.WriteLine("\nXem thử trên SPA:");
    Console.WriteLine("  Trang chủ  → http://localhost:3000/");
    Console.WriteLine("  Chi tiết   → http://localhost:3000/event/<eventId>");
    Console.WriteLine("  Map editor → http://localhost:3000/my-events/<eventId>/map");
}

static string MaskPassword(string cs) =>
    System.Text.RegularExpressions.Regex.Replace(cs, @"Password=[^;]*", "Password=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

// Kiểu dữ liệu cho phần mở rộng demo. Đặt cuối file vì đây là file top-level
// statements (mọi khai báo type phải nằm sau toàn bộ statement).
record ExpandedSpec(Guid EventId, string OrgKey, string VenueKey, string Title, string Category, string Status,
    int DayOffset, int Hour, string Currency, string OrganizerName, bool ThirdShow);

record ExpandedVenue(string Id, string Name, string Province, string District, string Ward, string Address,
    string Ga, int GaCap, Guid? Seated, int SeatedCap, string Map, string? Vip = null, int VipCap = 0);
