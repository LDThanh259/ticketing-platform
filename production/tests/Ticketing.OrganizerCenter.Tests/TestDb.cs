using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Ticketing.OrganizerCenter.Tests;

/// <summary>
/// DbContext trên SQLite in-memory.
///
/// <para>Vì sao không dùng provider InMemory: các read service này gom số liệu bằng
/// <c>GroupBy</c>/<c>Sum</c>/<c>Min</c>/<c>Max</c> trong SQL — đúng những thứ provider
/// InMemory không dịch được. Test chạy trên InMemory sẽ "xanh" trong khi câu lệnh thật trên
/// Postgres còn chưa từng được biên dịch. SQLite là SQL thật, nên một truy vấn dịch được ở
/// đây gần như chắc chắn dịch được ở production.</para>
///
/// <para><c>Foreign Keys=False</c>: các module dùng chung một database Postgres nên
/// <c>tickets</c> giữ khóa ngoại thật sang <c>order_items</c> và <c>check_ins</c> sang
/// <c>tickets</c>. Ở đây mỗi context là một database SQLite riêng, bảng đích không tồn tại và
/// <c>EnsureCreated</c> bỏ qua toàn bộ nếu thấy bất kỳ bảng nào. Tắt kiểm FK ở test là chọn
/// đúng: các test này kiểm tra NGỮ NGHĨA truy vấn và scope, còn tính toàn vẹn khóa ngoại đã có
/// test của Admission/Ticketing lo.</para>
///
/// <para>SQLite in-memory sống trong một connection, nên connection phải được giữ mở suốt vòng
/// đời context — <see cref="Dispose"/> đóng cả hai.</para>
/// </summary>
internal sealed class TestDb<TContext> : IDisposable where TContext : DbContext
{
    private readonly SqliteConnection _connection;

    public TContext Context { get; }

    public TestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:;Foreign Keys=False");
        _connection.Open();
        var options = new DbContextOptionsBuilder<TContext>().UseSqlite(_connection).Options;
        Context = (TContext)Activator.CreateInstance(typeof(TContext), options)!;
        Context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        Context.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }
}