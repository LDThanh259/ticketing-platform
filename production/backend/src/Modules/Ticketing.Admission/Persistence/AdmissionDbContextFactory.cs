using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ticketing.Admission.Persistence;

/// <summary>
/// Design-time factory cho <c>dotnet ef migrations</c> (giống các module khác).
///
/// <para><b>Cố ý KHÔNG có connection string mặc định.</b> Nhiều module trong repo fallback về
/// <c>ticketing_dev</c>; ở đây thì factory ném lỗi nếu <c>ADMISSION_DB</c> chưa được set. Lý do
/// riêng cho Admission: migration cổng gồm hai bước, bước 1 tạo bảng <c>gates</c> và luôn
/// chạy được, bước 2 mới dừng nếu lịch sử còn trỏ tới cổng chưa có. Nếu ai đó gõ
/// <c>dotnet ef database update</c> mà quên biến môi trường, lệnh sẽ âm thầm apply vào
/// database dùng chung rồi dừng giữa chừng — để lại schema nửa vời trên một database không ai
/// định migrate. Bắt buộc chỉ định làm lệnh đó hỏng ngay ở dòng đầu tiên, thay vì hỏng
/// sau khi đã đụng dữ liệu.</para>
///
/// <para><c>dotnet ef migrations add</c> không kết nối DB nên vẫn chạy bình thường khi chưa set
/// biến. Khi cần apply: đặt <c>ADMISSION_DB</c> trỏ vào database scratch, ví dụ
/// <c>Host=localhost;Port=5433;Database=ticketing_admission_migration_test;Username=postgres;Password=postgres</c>.
/// Không trỏ vào <c>ticketing_dev</c> hay bất kỳ database dùng chung nào.</para>
/// </summary>
public sealed class AdmissionDbContextFactory : IDesignTimeDbContextFactory<AdmissionDbContext>
{
    internal const string ConnectionVariable = "ADMISSION_DB";

    public AdmissionDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"{ConnectionVariable} chưa được set. Factory này cố ý không có connection " +
                "string mặc định: fallback về database dùng chung sẽ khiến 'dotnet ef database " +
                $"update' áp migration cổng vào database không ai định migrate. Đặt {ConnectionVariable} " +
                "trỏ vào database scratch, ví dụ Host=localhost;Port=5433;" +
                "Database=ticketing_admission_migration_test;Username=postgres;Password=postgres");
        }

        var options = new DbContextOptionsBuilder<AdmissionDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AdmissionDbContext(options);
    }
}
