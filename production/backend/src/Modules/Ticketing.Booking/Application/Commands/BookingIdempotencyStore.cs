using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Ticketing.Booking.Domain;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Booking.Application.Commands;

/// <summary>Kết quả acquire idempotency key.</summary>
public enum IdempotencyDecision
{
    /// <summary>Key mới (hoặc bản ghi cũ không còn dùng được) — caller được tạo resource.</summary>
    Proceed,

    /// <summary>Key đã Completed cho cùng fingerprint — trả lại resource cũ, KHÔNG tạo mới.</summary>
    Replay,

    /// <summary>Cùng key nhưng fingerprint khác — key bị tái sử dụng sai, 409.</summary>
    Conflict,

    /// <summary>Một request cùng key khác đang xử lý — retryable, 409 CONCURRENT_MODIFICATION.</summary>
    InProgress
}

public sealed record IdempotencyCheck(
    IdempotencyDecision Decision,
    IdempotencyRecord? Record = null);

/// <summary>
/// Idempotency dùng chung cho mọi public write của Booking (ADR-008).
///
/// Scope = operation + actor + SHA-256(key). Fingerprint do SERVER canonicalize từ
/// payload chuẩn — không tin chuỗi client gửi lên (hop-dong-chung.md:22).
///
/// Ghi chạy trực tiếp trên connection/transaction của <see cref="ICrossModuleUnitOfWork"/>
/// (không qua EF) — giống lý do TryHoldSeatsAsync: SetDbConnection/UseTransaction phá
/// row-lock serialization dưới tải concurrent.
///
/// Concurrency: advisory lock KHÔNG blocking theo scope:actor:keyHash. Request thứ hai
/// với cùng key nhận false NGAY LẬP TỨC (không chờ) → trả retryable error; sau khi
/// request đầu commit, retry sẽ thấy Completed và replay. Bản ghi KHÔNG bao giờ commit
/// ở trạng thái Processing vì nó nằm cùng transaction với resource.
/// </summary>
public sealed class BookingIdempotencyStore(ICrossModuleUnitOfWork uow)
{
    /// <summary>Scope tạo hold (giữ nguyên từ CreateHoldHandler để không phá dữ liệu idempotency đã có).</summary>
    public const string CreateHoldScope = "holds:create";

    /// <summary>Scope tạo order (tách riêng: cùng key của hold không được tạo order).</summary>
    public const string CreateOrderScope = "orders:create";

    /// <summary>Thời gian giữ bản ghi idempotency (ADR-008).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    public async Task<IdempotencyCheck> AcquireAsync(
        string scope,
        Guid actorId,
        string idempotencyKey,
        string requestFingerprint,
        DateTime dbNow,
        CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;
        var keyHash = ComputeHash(idempotencyKey);

        await using var lockCmd = new NpgsqlCommand(
            """
            SELECT pg_try_advisory_xact_lock(hashtext(@lockKey)::bigint)
            """,
            conn, tx);
        lockCmd.Parameters.AddWithValue("lockKey", $"{scope}:{actorId}:{keyHash}");
        var lockAcquired = (bool)(await lockCmd.ExecuteScalarAsync(ct))!;

        if (!lockAcquired)
        {
            return new IdempotencyCheck(IdempotencyDecision.InProgress);
        }

        var existing = await ReadAsync(scope, actorId, keyHash, ct);

        // Bản ghi đã quá retention thì vô dụng: xoá NGAY trong transaction này rồi coi
        // như key chưa từng dùng. Nếu không, unique (Scope,ActorId,KeyHash) giữ key vĩnh
        // viễn và client không bao giờ tái dùng được key của chính mình.
        if (existing is not null && existing.ExpiresAt <= dbNow)
        {
            await DeleteAsync(scope, actorId, keyHash, ct);
            existing = null;
        }

        if (existing is not null)
        {
            if (existing.RequestFingerprint.Length > 0
                && !string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return new IdempotencyCheck(IdempotencyDecision.Conflict, existing);
            }

            if (existing.Status == IdempotencyStatus.Completed && existing.ResourceId.HasValue)
            {
                return new IdempotencyCheck(IdempotencyDecision.Replay, existing);
            }

            if (existing.Status == IdempotencyStatus.Processing)
            {
                return new IdempotencyCheck(IdempotencyDecision.InProgress, existing);
            }
        }

        if (existing is null)
        {
            // Không thể đụng unique index: mọi request cùng key đã bị chặn ở advisory lock.
            await using var insertCmd = new NpgsqlCommand(
                """
                INSERT INTO "booking_idempotency_records"
                    ("Id", "Scope", "ActorId", "KeyHash", "RequestFingerprint", "Status", "CreatedAt", "ExpiresAt")
                VALUES (@id, @scope, @actorId, @keyHash, @fingerprint, 'Processing', @createdAt, @expiresAt)
                """,
                conn, tx);
            insertCmd.Parameters.AddWithValue("id", Guid.NewGuid());
            insertCmd.Parameters.AddWithValue("scope", scope);
            insertCmd.Parameters.AddWithValue("actorId", actorId);
            insertCmd.Parameters.AddWithValue("keyHash", keyHash);
            insertCmd.Parameters.AddWithValue("fingerprint", requestFingerprint);
            insertCmd.Parameters.AddWithValue("createdAt", dbNow);
            insertCmd.Parameters.AddWithValue("expiresAt", dbNow.Add(Retention));
            await insertCmd.ExecuteNonQueryAsync(ct);
        }

        return new IdempotencyCheck(IdempotencyDecision.Proceed);
    }

    public async Task CompleteAsync(
        string scope,
        Guid actorId,
        string idempotencyKey,
        Guid resourceId,
        int responseStatus,
        CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;
        var keyHash = ComputeHash(idempotencyKey);

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE "booking_idempotency_records"
            SET "Status" = 'Completed', "ResourceId" = @resourceId, "ResponseStatus" = @responseStatus
            WHERE "Scope" = @scope AND "ActorId" = @actorId AND "KeyHash" = @keyHash
            """,
            conn, tx);
        cmd.Parameters.AddWithValue("scope", scope);
        cmd.Parameters.AddWithValue("actorId", actorId);
        cmd.Parameters.AddWithValue("keyHash", keyHash);
        cmd.Parameters.AddWithValue("resourceId", resourceId);
        cmd.Parameters.AddWithValue("responseStatus", responseStatus);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Xoá bản ghi đã hết hạn để giải phóng unique key. Chỉ chạy khi đã giữ advisory lock
    /// của scope/actor/key nên không có race với request cùng key.
    /// </summary>
    private async Task DeleteAsync(string scope, Guid actorId, string keyHash, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;

        await using var cmd = new NpgsqlCommand(
            """
            DELETE FROM "booking_idempotency_records"
            WHERE "Scope" = @scope AND "ActorId" = @actorId AND "KeyHash" = @keyHash
            """,
            conn, tx);
        cmd.Parameters.AddWithValue("scope", scope);
        cmd.Parameters.AddWithValue("actorId", actorId);
        cmd.Parameters.AddWithValue("keyHash", keyHash);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<IdempotencyRecord?> ReadAsync(
        string scope, Guid actorId, string keyHash, CancellationToken ct)
    {
        var conn = uow.Connection ?? throw new InvalidOperationException("UoW connection not started.");
        var tx = uow.Transaction;

        await using var cmd = new NpgsqlCommand(
            """
            SELECT "Id", "Scope", "ActorId", "KeyHash", "RequestFingerprint", "Status", "ResourceId", "ResponseStatus", "CreatedAt", "ExpiresAt"
            FROM "booking_idempotency_records"
            WHERE "Scope" = @scope AND "ActorId" = @actorId AND "KeyHash" = @keyHash
            """,
            conn, tx);
        cmd.Parameters.AddWithValue("scope", scope);
        cmd.Parameters.AddWithValue("actorId", actorId);
        cmd.Parameters.AddWithValue("keyHash", keyHash);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new IdempotencyRecord
        {
            Id = reader.GetGuid(0),
            Scope = reader.GetString(1),
            ActorId = reader.GetGuid(2),
            KeyHash = reader.GetString(3),
            // DB là NOT NULL; đọc phòng vệ để không ném khi dữ liệu cũ để NULL.
            RequestFingerprint = reader.IsDBNull(4) ? string.Empty : reader.GetString(4),
            Status = Enum.Parse<IdempotencyStatus>(reader.GetString(5)),
            ResourceId = reader.IsDBNull(6) ? null : reader.GetGuid(6),
            ResponseStatus = reader.IsDBNull(7) ? null : reader.GetInt32(7),
            CreatedAt = reader.GetDateTime(8),
            ExpiresAt = reader.GetDateTime(9)
        };
    }

    /// <summary>
    /// Fingerprint canonical của một selection. Thứ tự ghế/bucket KHÔNG ảnh hưởng:
    /// cùng một lựa chọn gửi lại với thứ tự khác vẫn phải replay đúng hold cũ.
    /// Kết quả là SHA-256 hex 64 ký tự — vừa khớp cột varchar(128).
    /// </summary>
    public static string ComputeFingerprint(
        string scope,
        Guid showId,
        IEnumerable<Guid> seatIds,
        IEnumerable<KeyValuePair<Guid, int>> gaItems)
    {
        var builder = new StringBuilder(scope).Append('|').Append(showId.ToString("N"));
        foreach (var seatId in seatIds.Distinct().OrderBy(id => id))
        {
            builder.Append("|s:").Append(seatId.ToString("N"));
        }

        foreach (var ga in gaItems.OrderBy(g => g.Key))
        {
            builder.Append("|g:").Append(ga.Key.ToString("N")).Append('x').Append(ga.Value);
        }

        return ComputeHash(builder.ToString());
    }

    /// <summary>Fingerprint checkout includes accepted money, currency, and fee policy version.</summary>
    public static string ComputeOrderFingerprint(
        Guid holdId, BuyerSnapshot buyer, long acceptedTotal, int acceptedFeePolicyVersion, string? acceptedCurrency = null)
    {
        var builder = new StringBuilder("order:v2|")
            .Append(holdId.ToString("N"))
            .Append("|").Append(buyer.FullName)
            .Append('|').Append(buyer.Email)
            .Append('|').Append(buyer.Phone)
            .Append('|').Append(buyer.TermsVersion)
            .Append('|').Append(acceptedTotal.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append('|').Append(acceptedFeePolicyVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append('|').Append(acceptedCurrency?.Trim().ToUpperInvariant());
        return ComputeHash(builder.ToString());
    }

    public static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

/// <summary>Buyer đã chuẩn hóa (trim) — dùng cho validate lẫn fingerprint.</summary>
public sealed record BuyerSnapshot(string FullName, string Email, string Phone, string TermsVersion);
