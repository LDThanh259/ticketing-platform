using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Ticketing.Admission.Domain;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>Kết quả thử giữ chỗ idempotency.</summary>
public enum IdempotencyOutcome
{
    /// <summary>Bản ghi mới do request này tạo — request được phép xử lý và ghi kết quả.</summary>
    Reserved = 0,

    /// <summary>Đã có bản ghi Completed cùng key — trả lại response gốc, không xử lý lại.</summary>
    Replay = 1,

    /// <summary>Bản ghi InProgress của request khác — 409 kèm Retry-After (D1).</summary>
    InProgress = 2
}

/// <summary>Kết quả giữ chỗ idempotency.</summary>
/// <param name="Outcome">Nhánh xử lý.</param>
/// <param name="RecordId">Id bản ghi (dùng khi Reserved để ghi kết quả).</param>
/// <param name="StatusCode">HTTP status của response gốc khi Replay.</param>
/// <param name="ResponseBody">Body response gốc khi Replay.</param>
/// <param name="FingerprintMatches">
/// <c>true</c> khi payload trùng bản ghi cũ (cùng key + cùng payload ⇒ replay được).
/// <c>false</c> khi cùng key nhưng payload khác ⇒ D1 yêu cầu 409
/// <c>IDEMPOTENCY_KEY_REUSED</c>, tuyệt đối không trả response cũ cho một yêu cầu khác.
/// </param>
public sealed record IdempotencyReservation(
    IdempotencyOutcome Outcome,
    Guid RecordId,
    int? StatusCode,
    string? ResponseBody,
    bool FingerprintMatches = true);

/// <summary>
/// Bản ghi idempotency RIÊNG của Admission (D1) — không dùng lại store của Booking.
///
/// <para><b>Vì sao dùng advisory lock thay vì chỉ dựa vào unique index.</b> Unique index cho
/// biết "đã có ai thắng" nhưng không cho biết người thắng đã xong chưa. Nếu không có
/// <c>pg_try_advisory_xact_lock</c>, hai request cùng key sẽ tranh nhau ở INSERT và một bên
/// nhận lỗi unique — lúc đó nó không biết bên kia sẽ trả kết quả gì, dễ thành 500 giả. Với
/// advisory lock, request vào sau thấy bản ghi InProgress và trả 409 + Retry-After đúng nghiệp
/// vụ, đúng như D1 mô tả.</para>
///
/// <para><b>Không lưu khóa thô hay token thô</b>: <c>Idempotency-Key</c> và <c>qrToken</c> chỉ
/// tồn tại dưới dạng SHA-256 trong bản ghi và trong fingerprint.</para>
/// </summary>
public sealed class CheckInIdempotencyStore(ICrossModuleUnitOfWork uow)
{
    /// <summary>Scope cố định (D1: scope = <c>(showId, staffActorId, key)</c>, show/actor nằm trong key).</summary>
    public const string Scope = "checkins:create";

    public async Task<IdempotencyReservation> TryBeginAsync(
        Guid staffUserId, Guid showId, string idempotencyKey, string fingerprint, DateTime createdAt,
        CancellationToken ct)
    {
        var keyHash = Hash(idempotencyKey);
        var lockKey = $"{Scope}:{staffUserId}:{showId}:{keyHash}";

        await using (var lockCommand = new NpgsqlCommand(
                         "SELECT pg_try_advisory_xact_lock(hashtext(@lockKey)::bigint)", uow.Connection, uow.Transaction))
        {
            lockCommand.Parameters.AddWithValue("lockKey", lockKey);
            var acquired = (bool)(await lockCommand.ExecuteScalarAsync(ct) ?? false);
            if (!acquired)
            {
                // Request khác đang giữ transaction trên cùng key: coi như InProgress.
                return new IdempotencyReservation(
                    IdempotencyOutcome.InProgress, Guid.Empty, null, null);
            }
        }

        await using (var read = new NpgsqlCommand(
                         """
                         SELECT "Id", "Status", "StatusCode", "ResponseBody", "Fingerprint"
                         FROM "check_in_idempotency_records"
                         WHERE "Scope" = @scope AND "StaffUserId" = @staff AND "ShowId" = @show
                           AND "KeyHash" = @keyHash
                         """, uow.Connection, uow.Transaction))
        {
            read.Parameters.AddWithValue("scope", Scope);
            read.Parameters.AddWithValue("staff", staffUserId);
            read.Parameters.AddWithValue("show", showId);
            read.Parameters.AddWithValue("keyHash", keyHash);

            await using var reader = await read.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                var existingId = reader.GetGuid(0);
                var status = Enum.Parse<IdempotencyStatus>(reader.GetString(1), true);
                var statusCode = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
                var body = reader.IsDBNull(3) ? null : reader.GetString(3);
                var samePayload = string.Equals(reader.GetString(4), fingerprint, StringComparison.Ordinal);

                if (status == IdempotencyStatus.Completed)
                {
                    // Cùng key + cùng payload: replay đúng response gốc.
                    // Cùng key + KHÁC payload: 409 IDEMPOTENCY_KEY_REUSED (không replay).
                    return new IdempotencyReservation(
                        IdempotencyOutcome.Replay, existingId, statusCode, body, samePayload);
                }

                // Bản ghi InProgress của request khác: 409 + Retry-After, không phải 500.
                return new IdempotencyReservation(
                    IdempotencyOutcome.InProgress, existingId, null, null, samePayload);
            }
        }

        var recordId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand(
                         """
                         INSERT INTO "check_in_idempotency_records"
                             ("Id", "Scope", "StaffUserId", "ShowId", "KeyHash", "Fingerprint",
                              "Status", "CreatedAt")
                         VALUES (@id, @scope, @staff, @show, @keyHash, @fingerprint, @status, @createdAt)
                         """, uow.Connection, uow.Transaction))
        {
            insert.Parameters.AddWithValue("id", recordId);
            insert.Parameters.AddWithValue("scope", Scope);
            insert.Parameters.AddWithValue("staff", staffUserId);
            insert.Parameters.AddWithValue("show", showId);
            insert.Parameters.AddWithValue("keyHash", keyHash);
            insert.Parameters.AddWithValue("fingerprint", fingerprint);
            insert.Parameters.AddWithValue("status", IdempotencyStatus.InProgress.ToString());
            insert.Parameters.AddWithValue("createdAt", createdAt);
            await insert.ExecuteNonQueryAsync(ct);
        }

        return new IdempotencyReservation(IdempotencyOutcome.Reserved, recordId, null, null);
    }

    /// <summary>Ghi kết quả để lần retry cùng key replay được y hệt.</summary>
    public async Task CompleteAsync(
        Guid recordId, int statusCode, string responseBody, DateTime completedAt, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            UPDATE "check_in_idempotency_records"
            SET "Status" = @status, "StatusCode" = @statusCode,
                "ResponseBody" = @body, "CompletedAt" = @completedAt
            WHERE "Id" = @id
            """, uow.Connection, uow.Transaction);
        command.Parameters.AddWithValue("status", IdempotencyStatus.Completed.ToString());
        command.Parameters.AddWithValue("statusCode", statusCode);
        command.Parameters.AddWithValue("body", responseBody);
        command.Parameters.AddWithValue("completedAt", completedAt);
        command.Parameters.AddWithValue("id", recordId);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Fingerprint của payload check-in. Token chỉ được hash, không lưu bản thô — và mỗi lần
    /// quét vé đổi token là một payload khác, nên cùng key + token khác sẽ ra
    /// <c>IDEMPOTENCY_KEY_REUSED</c> đúng như D1.
    /// </summary>
    public static string Fingerprint(Guid showId, Guid gateId, string qrToken) =>
        Hash($"{showId:N}|{gateId:N}|{Hash(qrToken)}");

    /// <summary>SHA-256 hex (64 ký tự) — khớp độ dài cột <c>KeyHash</c>/<c>Fingerprint</c>.</summary>
    public static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
