using System.Data;
using Npgsql;
using NpgsqlTypes;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;
using Ticketing.Ticketing.Domain;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// Điểm serialize D11 dùng CHUNG cho cả hai phía: lệnh thu hồi của Ticketing và lệnh quét vé
/// của Admission đều khóa dòng <c>tickets</c> bằng đúng câu SQL ở đây.
///
/// <para>Vì sao một hằng số duy nhất: nếu hai phía dùng hai câu khác nhau (ví dụ một bên khóa
/// theo id, bên kia khóa cả bảng), thứ tự khóa lệch nhau và ABBA deadlock là chuyện chỉ còn
/// chờ đến lúc cao điểm. Một nguồn SQL duy nhất là cách rẻ nhất để giữ hai phía đồng bộ.</para>
///
/// <para>Không dùng EF query cho lệnh này: <c>UseTransaction</c> + <c>FOR UPDATE</c> không
/// serialize đúng khi chạy qua LINQ, nên dùng Npgsql command thẳng trên connection/transaction
/// của unit of work — cùng cách <c>TicketIssuer</c> khóa order.</para>
/// </summary>
internal static class TicketRowLock
{
    /// <summary>SQLSTATE của deadlock detected và serialization failure — cần retry cả transaction.</summary>
    internal const string DeadlockSqlState = "40P01";
    internal const string SerializationFailureSqlState = "40001";

    /// <summary>
    /// Khóa và đọc một vé. Trả <c>null</c> khi vé không tồn tại.
    /// Phải chạy trong transaction đã mở (giữ khóa tới <c>COMMIT</c>/<c>ROLLBACK</c>).
    /// </summary>
    internal static async Task<TicketStateSnapshot?> LockAsync(
        ICrossModuleUnitOfWork uow, Guid ticketId, CancellationToken ct)
    {
        if (uow.Connection is null || uow.Transaction is null)
            throw new InvalidOperationException(
                "LockAsync requires an open unit of work (BeginAsync first).");

        await using var command = new NpgsqlCommand(
            """
            SELECT "Id", "ShowId", "Status", "TokenVersion", "SeatLabel", "SectionId", "RevokedAt",
                   "EventName", "ShowStartAt", "VenueName"
            FROM "tickets"
            WHERE "Id" = @id
            FOR UPDATE
            """, uow.Connection, uow.Transaction);
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = ticketId });

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        // Đọc theo TÊN cột, không theo thứ tự: thêm cột mới vào bảng tickets không được làm
        // hỏng im lặng lệch dữ liệu ở đây.
        var status = Enum.Parse<TicketStatus>(reader.GetString(reader.GetOrdinal("Status")), true);
        return TicketStateReader.ToSnapshot(
            reader.GetGuid(reader.GetOrdinal("Id")),
            reader.GetGuid(reader.GetOrdinal("ShowId")),
            status,
            reader.GetInt32(reader.GetOrdinal("TokenVersion")),
            reader.IsDBNull(reader.GetOrdinal("SeatLabel")) ? null : reader.GetString(reader.GetOrdinal("SeatLabel")),
            reader.IsDBNull(reader.GetOrdinal("SectionId")) ? null : reader.GetGuid(reader.GetOrdinal("SectionId")),
            reader.IsDBNull(reader.GetOrdinal("EventName")) ? null : reader.GetString(reader.GetOrdinal("EventName")),
            reader.IsDBNull(reader.GetOrdinal("ShowStartAt")) ? null : reader.GetDateTime(reader.GetOrdinal("ShowStartAt")),
            reader.IsDBNull(reader.GetOrdinal("VenueName")) ? null : reader.GetString(reader.GetOrdinal("VenueName")),
            reader.IsDBNull(reader.GetOrdinal("RevokedAt")) ? null : reader.GetDateTime(reader.GetOrdinal("RevokedAt")));
    }
}

/// <summary>
/// Implementation của <see cref="ITicketStateGuard"/> cho phía Ticketing — Admission gọi nó
/// qua contract để khóa vé trước khi ghi check-in.
///
/// <para>Không thêm logic nghiệp vụ ở đây: guard chỉ khoá và trả trạng thái, quyết định
/// "có quét được không" thuộc Admission (nó mới biết assignment, gate, idempotency).</para>
/// </summary>
public sealed class TicketStateGuard : ITicketStateGuard
{
    public Task<TicketStateSnapshot?> LockAsync(
        ICrossModuleUnitOfWork unitOfWork, Guid ticketId, CancellationToken cancellationToken = default) =>
        TicketRowLock.LockAsync(unitOfWork, ticketId, cancellationToken);
}
