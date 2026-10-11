using Npgsql;
using NpgsqlTypes;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>
/// Điểm serialize vòng đời cổng, dùng CHUNG cho cả hai phía: lệnh quét vé và lệnh cấp phân công
/// khoá dòng <c>gates</c> bằng đúng câu SQL ở đây, còn lệnh vô hiệu hoá thì ghi (UPDATE) và
/// tự động lấy khoá độc quyền trên chính dòng đó.
///
/// <para><b>Vì sao phải khoá, không chỉ đọc lại.</b> Mặc định PostgreSQL là READ COMMITTED: đọc
/// lại trạng thái cổng trong transaction mà không khoá dòng vẫn thua — lệnh vô hiệu hoá có thể
/// commit ngay sau lần đọc đó và trước lúc transaction quét vé commit, tức vẫn nhận một lượt
/// quét sau khi cổng đã đóng. Chỉ khoá mới biến "đóng cổng" thành mốc thời gian xác định:
/// lệnh vô hiệu hoá chờ các lượt quét đang chạy rồi mới chiếm khoá, và từ thời điểm nó commit,
/// không lượt quét nào mới lọt qua được nữa.</para>
///
/// <para><b>Vì sao FOR SHARE chứ không phải FOR UPDATE.</b> Một cổng có thể có 100 máy quét
/// đồng thời (D13). Khoá chia sẻ tương thích với nhau nên các lượt quét cùng cổng không dồn vào
/// một hàng đợi, còn lệnh vô hiệu hoá (UPDATE = khoá độc quyền) thì phải chờ. Dùng
/// <c>FOR UPDATE</c> ở đây sẽ biến chính cao điểm cần chịu tải nhất thành điểm nghẽn tuần tự.</para>
///
/// <para><b>Vì sao một hằng số duy nhất.</b> Cùng lý do với <c>TicketRowLock</c>: nếu hai phía
/// khoá bằng hai câu khác nhau thì thứ tự khoá lệch nhau, và ABBA deadlock là chuyện chỉ còn
/// chờ tới cao điểm.</para>
///
/// <para>Không dùng EF query cho lệnh này: <c>FOR SHARE</c> không được phép nằm trong subquery,
/// nên phải chạy lệnh thẳng trên connection/transaction của unit of work — cùng cách
/// <c>TicketRowLock</c> làm với <c>FOR UPDATE</c>.</para>
/// </summary>
public static class GateRowLock
{
    /// <summary>SQLSTATE của deadlock detected và serialization failure — cần retry cả transaction.</summary>
    public const string DeadlockSqlState = "40P01";
    public const string SerializationFailureSqlState = "40001";

    /// <summary>
    /// Khoá và đọc một cổng. Trả <c>null</c> khi không có cổng nào mang id này thuộc đúng show.
    /// Phải chạy trong transaction đã mở (giữ khoá tới <c>COMMIT</c>/<c>ROLLBACK</c>).
    /// </summary>
    public static async Task<GateStateSnapshot?> LockAsync(
        ICrossModuleUnitOfWork uow, Guid showId, Guid gateId, CancellationToken ct)
    {
        if (uow.Connection is null || uow.Transaction is null)
            throw new InvalidOperationException(
                "GateRowLock.LockAsync requires an open unit of work (BeginAsync first).");

        return await LockAsync(uow.Connection, uow.Transaction, showId, gateId, ct);
    }

    /// <summary>
    /// Khoá và đọc một cổng trên connection/transaction có sẵn — dùng cho endpoint, vốn mở
    /// transaction bằng <c>DbContext</c> chứ không đi qua unit of work.
    ///
    /// <para><paramref name="transaction"/> là BẮT BUỘC, và không phải vì tiện tay — mà vì
    /// khoá chỉ tồn tại được nhờ nó. Với <c>null</c> lệnh chạy ở chế độ autocommit:
    /// PostgreSQL giữ <c>FOR SHARE</c> **đúng đến hết câu SELECT** rồi thả ngay. Hàm này
    /// trả về là khoá đã mất, và mọi việc caller làm sau đó — ghi phân công, ghi check-in —
    /// diễn ra với đúng cái khoảng trống mà khoá sinh ra để chặn. Lúc đó hàm vẫn trả kết quả
    /// đúng và không có gì báo lỗi, nên đây là dạng hỏng im lặng.
    ///
    /// <para>Đường không có transaction thật (provider in-memory ở test) phải BỎ QUA hàm này
    /// hoàn toàn, đúng như <c>GrantAssignmentAsync</c> đang làm với
    /// <c>DbContext.IsRelational()</c> — không phải truyền <c>null</c> vào đây.</para>
    /// </summary>
    public static async Task<GateStateSnapshot?> LockAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid showId, Guid gateId, CancellationToken ct)
    {
        if (transaction is null)
            throw new ArgumentNullException(nameof(transaction),
                "GateRowLock cần transaction để giữ khoá tới COMMIT/ROLLBACK. Gọi với null " +
                "chạy autocommit: khoá bị thả ngay khi SELECT kết thúc, nên phần việc phía sau " +
                "không còn được bảo vệ. Ở nơi không có transaction (provider in-memory), hãy bỏ " +
                "qua GateRowLock thay vì truyền null.");

        await using var command = new NpgsqlCommand(
            """
            SELECT "Id", "ShowId", "Status"
            FROM "gates"
            WHERE "Id" = @id AND "ShowId" = @showId
            FOR SHARE
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = gateId });
        command.Parameters.Add(new NpgsqlParameter("showId", NpgsqlDbType.Uuid) { Value = showId });

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        // Đọc theo TÊN cột, không theo thứ tự: thêm cột mới vào bảng gates không được làm hỏng
        // im lặng lệch dữ liệu ở đây.
        return new GateStateSnapshot(
            reader.GetGuid(reader.GetOrdinal("Id")),
            reader.GetGuid(reader.GetOrdinal("ShowId")),
            reader.GetString(reader.GetOrdinal("Status")));
    }
}

/// <summary>Trạng thái cổng đọc được dưới khoá, đủ để quyết định "quét/cấp được không".</summary>
public sealed record GateStateSnapshot(Guid Id, Guid ShowId, string Status);