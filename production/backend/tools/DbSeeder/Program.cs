// ============================================================================
// DbSeeder — seed dữ liệu demo cho ticketing_dev (Postgres thật):
//   3 venues + sơ đồ ghế đầy đủ (sections/rows/seats + ảnh nền) +
//   3 sự kiện Published kèm shows + ticket types (Reserved Seating & GA)
//   + banner SVG / ảnh nền SVG lưu vào storage Local của API.
//
// Dùng:
//   dotnet run --project production/backend/tools/DbSeeder                 # seed
//   dotnet run --project production/backend/tools/DbSeeder -- --check      # chỉ khảo sát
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
using Npgsql;

// ---------------------------------------------------------------- constants

const string OrganizerId = "99000000-0000-0000-0000-00000000d001";
const string OrganizationId = "00000000-0000-0000-0000-000000000001";

// Venues
const string Venue1 = "a1000000-0000-0000-0000-000000000001"; // Nhà Văn Hóa Thanh Niên (HCMC)
const string Venue2 = "a1000000-0000-0000-0000-000000000002"; // Cung Văn Hóa Hữu Nghị (HN)
const string Venue3 = "a1000000-0000-0000-0000-000000000003"; // Phú Mỹ Hưng (HCMC)

// Map sections (type Seated có rows/seats; Ga chỉ có GaCapacity)
const string SecKhanDaiA = "b1000000-0000-0000-0000-000000000001";
const string SecKhanDaiB = "b1000000-0000-0000-0000-000000000002";
const string SecFanpit = "b1000000-0000-0000-0000-000000000003";
const string SecTang1 = "b2000000-0000-0000-0000-000000000001";
const string SecSanKhauDung = "b2000000-0000-0000-0000-000000000002";
const string SecCanhDong = "b3000000-0000-0000-0000-000000000001";
const string SecVipStand = "b3000000-0000-0000-0000-000000000002";

// Events / Shows / TicketTypes
const string Event1 = "c1000000-0000-0000-0000-000000000001";
const string Event2 = "c1000000-0000-0000-0000-000000000002";
const string Event3 = "c1000000-0000-0000-0000-000000000003";
const string Show1 = "d1000000-0000-0000-0000-000000000001";
const string Show2 = "d1000000-0000-0000-0000-000000000002";
const string Show3 = "d1000000-0000-0000-0000-000000000003";
const string TtVip = "e1000000-0000-0000-0000-000000000001";
const string TtStandard = "e1000000-0000-0000-0000-000000000002";
const string TtFanpit = "e1000000-0000-0000-0000-000000000003";
const string TtEarlyBird = "e1000000-0000-0000-0000-000000000004";
const string TtRegular = "e1000000-0000-0000-0000-000000000005";
const string TtPhoThong = "e1000000-0000-0000-0000-000000000006";
const string TtVipLounge = "e1000000-0000-0000-0000-000000000007";

// Media assets (banner sự kiện + ảnh nền sơ đồ)
const string MediaBanner1 = "f1000000-0000-0000-0000-000000000001";
const string MediaBanner2 = "f1000000-0000-0000-0000-000000000002";
const string MediaBanner3 = "f1000000-0000-0000-0000-000000000003";
const string MediaMap1 = "f2000000-0000-0000-0000-000000000001";
const string MediaMap2 = "f2000000-0000-0000-0000-000000000002";
const string MediaMap3 = "f2000000-0000-0000-0000-000000000003";

// Row trong map_venue_images (mỗi venue 1 bản ghi ảnh nền hiện hành)
const string MapImg1 = "a2000000-0000-0000-0000-000000000001";
const string MapImg2 = "a2000000-0000-0000-0000-000000000002";
const string MapImg3 = "a2000000-0000-0000-0000-000000000003";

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
    ?? "Host=localhost;Port=5432;Database=ticketing_dev;Username=postgres;Password=postgres";

// Root storage Local của API: bin/Debug/net10.0/App_Data/media (khớp appsettings
// Media:Local:RootPath neo vào AppContext.BaseDirectory của Ticketing.Api).
var mediaRoot = FromArg("--media-root=") ?? Path.GetFullPath(
    Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
        "src", "Ticketing.Api", "bin", "Debug", "net10.0", "App_Data", "media"));

Console.WriteLine($"Connection : {MaskPassword(connString)}");
Console.WriteLine($"Media root : {mediaRoot}");
Console.WriteLine();

await using var conn = new NpgsqlConnection(connString);
await conn.OpenAsync();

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
Console.WriteLine("✓ Schema khớp (đã kiểm tra tên cột thực tế).");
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

string SaveSvg(string ownerModule, Guid id, string svg, out string key)
{
    key = $"{ownerModule}/{DateTime.UtcNow:yyyy}/{DateTime.UtcNow:MM}/{id:N}.svg";
    var path = Path.Combine(mediaRoot, key.Replace('/', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, svg, new UTF8Encoding(false));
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
    BannerSvg("Đêm Nhạc Acoustic", "Season Finale · Nhà Văn Hóa Thanh Niên", "#0f766e", "#134e4a"), out var bannerKey1);
SaveSvg("catalog", Guid.Parse(MediaBanner2),
    BannerSvg("Hội Nghị Lập Trình Viên 2026", "Dev Summit · Cung Văn Hóa Hữu Nghị", "#1d4ed8", "#312e81"), out var bannerKey2);
SaveSvg("catalog", Guid.Parse(MediaBanner3),
    BannerSvg("Lễ Hội Âm Nhạc Đường Phố", "Street Music Fest · Phú Mỹ Hưng", "#b45309", "#7c2d12"), out var bannerKey3);
SaveSvg("mapdefinition", Guid.Parse(MediaMap1), FloorplanSvg(), out var mapKey1);
SaveSvg("mapdefinition", Guid.Parse(MediaMap2), FloorplanSvg(), out var mapKey2);
SaveSvg("mapdefinition", Guid.Parse(MediaMap3), FloorplanSvg(), out var mapKey3);

long SvgSize(string key) => new FileInfo(Path.Combine(mediaRoot, key.Replace('/', Path.DirectorySeparatorChar))).Length;

// ---------------------------------------------------------------- seed SQL

const string AllVenues = $"'{Venue1}','{Venue2}','{Venue3}'";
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

Console.WriteLine("== Xóa phạm vi seed cũ (theo GUID cố định) ==");
await EnsureCanonicalCategories();
await Exec("ticket_types (seed)", $"""
    DELETE FROM ticket_types WHERE "ShowId" IN (SELECT "Id" FROM shows WHERE "EventId" IN ({AllEvents})) OR "Id" IN ('{TtPhoThong}','{TtVipLounge}');
    """);
await Exec("shows (seed)", $"DELETE FROM shows WHERE \"EventId\" IN ({AllEvents});");
await Exec("event category assignments (seed)", $"DELETE FROM event_category_assignments WHERE \"EventId\" IN ({AllEvents});");
await Exec("events (seed)", $"DELETE FROM events WHERE \"Id\" IN ({AllEvents});");
await Exec("map_seat_definitions (seed)", $"DELETE FROM map_seat_definitions WHERE \"RowId\" IN (SELECT \"Id\" FROM map_rows WHERE \"SectionId\" IN ({AllSections}));");
await Exec("map_rows (seed)", $"DELETE FROM map_rows WHERE \"SectionId\" IN ({AllSections});");
await Exec("map_sections (seed)", $"DELETE FROM map_sections WHERE \"CatalogVenueId\" IN ({AllVenues}) OR \"Id\" IN ({AllSections});");
await Exec("map_venue_images (seed)", $"DELETE FROM map_venue_images WHERE \"CatalogVenueId\" IN ({AllVenues});");
await Exec("media_assets (seed)", $"DELETE FROM media_assets WHERE \"Id\" IN ({AllMedia});");
await Exec("venues (seed)", $"DELETE FROM venues WHERE \"Id\" IN ({AllVenues});");

Console.WriteLine("\n== Media assets (SVG banner + ảnh nền sơ đồ) ==");
async Task InsertMedia(Guid id, string fileName, string contentType, string key, string ownerModule, Guid? ownerEntity)
{
    var size = SvgSize(key);
    var sql = $"""
        INSERT INTO media_assets ("Id","OwnerModule","OwnerEntityId","FileName","ContentType","SizeBytes","Kind","StorageProvider","StorageKey","Status","Visibility","CreatedBy","CreatedAt")
        VALUES ('{id}', '{ownerModule}', {(ownerEntity is null ? "NULL" : $"'{ownerEntity}'")}, '{fileName}', '{contentType}', {size}, 'Image', 'Local', '{key}', 'Ready', 'Public', NULL, now());
        """;
    await Exec($"{fileName} ({size} B)", sql);
}
await InsertMedia(Guid.Parse(MediaBanner1), "acoustic-finale-banner.svg", "image/svg+xml", bannerKey1, "catalog", Guid.Parse(Event1));
await InsertMedia(Guid.Parse(MediaBanner2), "devsummit-2026-banner.svg", "image/svg+xml", bannerKey2, "catalog", Guid.Parse(Event2));
await InsertMedia(Guid.Parse(MediaBanner3), "street-music-fest-banner.svg", "image/svg+xml", bannerKey3, "catalog", Guid.Parse(Event3));
await InsertMedia(Guid.Parse(MediaMap1), "thanh-nien-hall-floorplan.svg", "image/svg+xml", mapKey1, "mapdefinition", Guid.Parse(Venue1));
await InsertMedia(Guid.Parse(MediaMap2), "huu-nghi-hall-floorplan.svg", "image/svg+xml", mapKey2, "mapdefinition", Guid.Parse(Venue2));
await InsertMedia(Guid.Parse(MediaMap3), "phu-my-hung-floorplan.svg", "image/svg+xml", mapKey3, "mapdefinition", Guid.Parse(Venue3));

Console.WriteLine("\n== Venues ==");
await Exec("Nhà Văn Hóa Thanh Niên", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue1}', 'Nhà Văn Hóa Thanh Niên', 'TP. Hồ Chí Minh', 'Quận 1', 'Phường Bến Nghé', '05 Phạm Ngọc Thạch', '{OrganizerId}', '{OrganizationId}', now(), now());
    """);
await Exec("Cung Văn Hóa Hữu Nghị", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue2}', 'Cung Văn Hóa Hữu Nghị', 'Hà Nội', 'Quận Hoàn Kiếm', 'Phường Chương Dương', '91 Trần Hưng Đạo', '{OrganizerId}', '{OrganizationId}', now(), now());
    """);
await Exec("Khu Đô Thị Phú Mỹ Hưng", $"""
    INSERT INTO venues ("Id","Name","Province","District","Ward","AddressDetail","OrganizerId","OrganizationId","CreatedAt","UpdatedAt")
    VALUES ('{Venue3}', 'Khu Đô Thị Phú Mỹ Hưng', 'TP. Hồ Chí Minh', 'Quận 7', 'Phường Tân Phong', 'Đại lộ Nguyễn Văn Linh', '{OrganizerId}', '{OrganizationId}', now(), now());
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
        var rowId = Guid.NewGuid();
        rowsSql.Append($"\n('{rowId}', '{spec.SectionId}', '{RowLabel(r)}', {r + 1}),");
        for (var s = 1; s <= spec.SeatsPerRow; s++)
        {
            seatsSql.Append($"\n('{Guid.NewGuid()}', '{rowId}', '{s}', {spec.X0 + (s - 1) * spec.Dx}, {spec.Y0 + r * spec.Dy}, true),");
            totalSeats++;
        }
        totalRows++;
    }
}
await Exec($"rows ({totalRows})", $"INSERT INTO map_rows (\"Id\",\"SectionId\",\"RowLabel\",\"DisplayOrder\") VALUES {rowsSql.ToString()[..^1]};");
await Exec($"seats active ({totalSeats})", $"INSERT INTO map_seat_definitions (\"Id\",\"RowId\",\"SeatNumber\",\"PositionX\",\"PositionY\",\"IsActive\") VALUES {seatsSql.ToString()[..^1]};");

Console.WriteLine("\n== Events / Shows / Ticket types ==");

// Event 1 — Acoustic @ Venue1 (+14 ngày, 19:00–22:00)
await Exec("event 1 published", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","BannerMediaId","OrganizerId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","CreatedAt","UpdatedAt")
    VALUES ('{Event1}', 'Đêm Nhạc Acoustic: Season Finale',
        '<p>Chuyến concert kết mùa của series Acoustic với dàn nghệ sĩ dây và khách mời đặc biệt. Sơ đồ chỗ ngồi gồm Khán đài A/B (ghế cố định) và khu Fanpit đứng sát sân khấu.</p>',
        'live-music', 'Offline', '{Venue1}', '{MediaBanner1}', '{OrganizerId}', true,
        'Live Space Entertainment', 'Tổ chức chuỗi concert Acoustic từ 2019.', 
        date_trunc('day', now()) + interval '14 days' + interval '19 hours',
        date_trunc('day', now()) + interval '14 days' + interval '22 hours',
        'Published', now(), 'E-Ticket', 'No-Refund',
        'Hotline Live Space', '19006868', 'acoustic, concert, nhac acoustic', now(), now());
    """);
await Exec("show 1", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","CreatedAt","UpdatedAt")
    VALUES ('{Show1}', '{Event1}',
        date_trunc('day', now()) + interval '14 days' + interval '19 hours',
        date_trunc('day', now()) + interval '14 days' + interval '22 hours',
        'Scheduled', now(), now());
    """);
await Exec("tickets event 1 (VIP/Std/Fanpit)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","CreatedAt","UpdatedAt") VALUES
    ('{TtVip}',      '{Show1}', '{SecKhanDaiA}', 'VIP - Khán đài A',      1200000, 50,  1, 4, 'Ghế cố định hàng đầu, view trực diện sân khấu.', now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', now(), now()),
    ('{TtStandard}', '{Show1}', '{SecKhanDaiB}', 'Standard - Khán đài B',  700000, 32,  1, 6, 'Ghế cố định tầng dưới, tầm nhìn tốt.',           now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', now(), now()),
    ('{TtFanpit}',   '{Show1}', '{SecFanpit}',   'Fanpit (đứng)',          450000, 400, 1, 4, 'Khu vực đứng sát sân khấu, sức chứa giới hạn.',  now() - interval '1 day', date_trunc('day', now()) + interval '14 days' + interval '18 hours', 'OnSale', now(), now());
    """);

// Event 2 — Dev Summit @ Venue2 (+30 ngày, 08:30–17:00)
await Exec("event 2 published", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","BannerMediaId","OrganizerId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","CreatedAt","UpdatedAt")
    VALUES ('{Event2}', 'Hội Nghị Lập Trình Viên 2026',
        '<p>Ngày hội công nghệ với 12 buổi talk về backend, frontend, DevOps và AI. Ghế ngồi tại Tầng 1 được đánh số theo sơ đồ; khu tự do phía sau dành cho vé Regular.</p>',
        'workshop', 'Offline', '{Venue2}', '{MediaBanner2}', '{OrganizerId}', false,
        'Vietnam Dev Community', 'Cộng đồng lập trình viên phi lợi nhuận.',
        date_trunc('day', now()) + interval '30 days' + interval '8 hours' + interval '30 minutes',
        date_trunc('day', now()) + interval '30 days' + interval '17 hours',
        'Published', now(), 'E-Ticket', 'Refundable',
        'BTC Dev Summit', '0901234567', 'devsummit, cong nghe, lap trinh', now(), now());
    """);
await Exec("show 2", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","CreatedAt","UpdatedAt")
    VALUES ('{Show2}', '{Event2}',
        date_trunc('day', now()) + interval '30 days' + interval '8 hours' + interval '30 minutes',
        date_trunc('day', now()) + interval '30 days' + interval '17 hours',
        'Scheduled', now(), now());
    """);
await Exec("tickets event 2 (EarlyBird/Regular)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","CreatedAt","UpdatedAt") VALUES
    ('{TtEarlyBird}', '{Show2}', '{SecTang1}',        'Early Bird (ghế đánh số)', 900000, 72,  1, 5, 'Ghế cố định Tầng 1, chọn vị trí trên sơ đồ.', now() - interval '1 day', date_trunc('day', now()) + interval '29 days' + interval '23 hours', 'OnSale', now(), now()),
    ('{TtRegular}',   '{Show2}', '{SecSanKhauDung}',  'Regular (tự do)',          550000, 500, 1, 5, 'Khu vực tự do phía sau, phát hành có giới hạn.', now() - interval '1 day', date_trunc('day', now()) + interval '29 days' + interval '23 hours', 'OnSale', now(), now());
    """);

// Event 3 — Street Music Fest @ Venue3 (+45 ngày, 16:00–23:00)
await Exec("event 3 published", $"""
    INSERT INTO events ("Id","Title","Description","Category","Mode","VenueId","BannerMediaId","OrganizerId","IsFeatured",
        "OrganizerName","OrganizerInfo","StartAt","EndAt","Status","ApprovedAt","DeliveryMode","RefundPolicy",
        "SupportContactName","SupportContactPhone","SeoKeywords","CreatedAt","UpdatedAt")
    VALUES ('{Event3}', 'Lễ Hội Âm Nhạc Đường Phố',
        '<p>Lễ hội ngoài trời 7 tiếng liên tục với 3 stage phụ trợ, khu ẩm thực và stand-up corner. Vé phổ thông khu vực tự do; VIP Stand có ghế cao nhìn thẳng sân khấu chính.</p>',
        'live-music', 'Offline', '{Venue3}', '{MediaBanner3}', '{OrganizerId}', true,
        'Street Fest Organizers', 'Đơn vị tổ chức lễ hội âm nhạc ngoài trời.',
        date_trunc('day', now()) + interval '45 days' + interval '16 hours',
        date_trunc('day', now()) + interval '45 days' + interval '23 hours',
        'Published', now(), 'E-Ticket', 'No-Refund',
        'Street Fest Hotline', '0987654321', 'street fest, le hoi, nhac ngoai troi', now(), now());
    """);
await Exec("show 3", $"""
    INSERT INTO shows ("Id","EventId","StartAt","EndAt","Status","CreatedAt","UpdatedAt")
    VALUES ('{Show3}', '{Event3}',
        date_trunc('day', now()) + interval '45 days' + interval '16 hours',
        date_trunc('day', now()) + interval '45 days' + interval '23 hours',
        'Scheduled', now(), now());
    """);
await Exec("tickets event 3 (Phổ thông/VIP)", $"""
    INSERT INTO ticket_types ("Id","ShowId","SeatMapSectionId","Name","Price","Capacity","MinPerOrder","MaxPerOrder","Description","SaleStartAt","SaleEndAt","Status","CreatedAt","UpdatedAt") VALUES
    ('{TtPhoThong}',  '{Show3}', NULL,             'Phổ Thông',      300000, 1000, 1, 6, 'Khu vực tự do toàn festival.',                    now() - interval '1 day', date_trunc('day', now()) + interval '44 days' + interval '22 hours', 'OnSale', now(), now()),
    ('{TtVipLounge}', '{Show3}', '{SecVipStand}',  'VIP Stand',     1500000, 50,   1, 4, 'Ghế cao VIP nhìn trực diện sân khấu chính.',      now() - interval '1 day', date_trunc('day', now()) + interval '44 days' + interval '22 hours', 'OnSale', now(), now());
    """);

await Exec("event category assignments (seed)", $"""
    INSERT INTO event_category_assignments ("EventId","CategoryId")
    SELECT v."EventId", c."Id"
    FROM (VALUES
        ('{Event1}'::uuid, 'live-music'),
        ('{Event2}'::uuid, 'workshop'),
        ('{Event3}'::uuid, 'live-music'),
        ('{Event3}'::uuid, 'festival-market')
    ) AS v("EventId", "Slug")
    JOIN event_categories c ON c."Slug" = v."Slug" AND c."IsActive" = true;
    """);

await tx.CommitAsync();
Console.WriteLine("\n✓ Seed hoàn tất (transaction committed).");

await PrintSummaryAsync(conn, "(sau khi seed)");
return 0;

// ---------------------------------------------------------------- summary

static async Task PrintSummaryAsync(NpgsqlConnection conn, string phase)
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

    await Table("Venues", "SELECT \"Id\", \"Name\", \"Province\" FROM venues ORDER BY \"Id\"");
    await Table("Events", "SELECT \"Id\", \"Title\", \"Status\", \"StartAt\"::date AS start FROM events ORDER BY \"StartAt\"");
    await Table("Ticket types (kèm section)", """
        SELECT tt."Name" AS ticket, tt."Price", tt."Capacity", COALESCE(s."Name", '(GA thuần — không gắn section)') AS section, s."Type"
        FROM ticket_types tt LEFT JOIN map_sections s ON s."Id" = tt."SeatMapSectionId"
        ORDER BY tt."Name"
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
        GROUP BY v."Name", s."Name", s."Type", s."GaCapacity"
        ORDER BY v."Name", s."Name"
        """);
    await Table("Media assets (seed)", "SELECT \"Id\", \"FileName\", \"ContentType\", \"SizeBytes\", \"Status\" FROM media_assets WHERE \"FileName\" LIKE '%.svg' ORDER BY \"FileName\"");

    Console.WriteLine("\nXem thử trên SPA:");
    Console.WriteLine("  Trang chủ  → http://localhost:5173/");
    Console.WriteLine("  Chi tiết   → http://localhost:5173/event/<eventId>");
    Console.WriteLine("  Map editor → http://localhost:5173/my-events/<eventId>/map");
}

static string MaskPassword(string cs) =>
    System.Text.RegularExpressions.Regex.Replace(cs, @"Password=[^;]*", "Password=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
