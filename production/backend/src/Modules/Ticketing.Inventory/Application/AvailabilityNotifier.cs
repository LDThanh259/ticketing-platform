using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Inventory.Realtime;

namespace Ticketing.Inventory.Application;

/// <summary>
/// Notifier thật (Phase 5) — phát NOTIFY tới kênh "inventory_availability" trên
/// CHÍNH connection/transaction đã enlist (ADR-006) của InventoryDbContext.
/// Postgres chỉ deliver NOTIFY sau khi transaction commit thành công → tự động đúng
/// ngữ nghĩa "chỉ thông báo khi thay đổi thực sự được lưu".
/// Dùng pg_notify(text, text) thay vì NOTIFY literal để payload được tham số hóa
/// (tránh escape-string injection — điểm spec §3 đã cảnh báo).
/// </summary>
public sealed class AvailabilityNotifier(InventoryDbContext db) : IAvailabilityNotifier
{
    public const string ChannelName = "inventory_availability";

    /// <summary>Giới hạn payload NOTIFY của Postgres (bytes).</summary>
    public const int NotifyPayloadLimit = 8000;

    /// <summary>Dự phòng an toàn — giữ dưới giới hạn 8000B kể cả escape/overhead JSON.</summary>
    private const int SafeBatchTarget = 6000;

    public async Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct)
    {
        if (changes.Count == 0)
            return;

        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var tx = db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;
        if (tx?.Connection is null)
            tx = null; // CrossModuleUnitOfWork commits the underlying transaction before post-commit notify.

        foreach (var batch in ChunkBySafeSize(changes))
        {
            var json = JsonSerializer.Serialize(batch);
            await using var cmd = new NpgsqlCommand(
                "SELECT pg_notify(@channel, @payload)", connection, tx);
            cmd.Parameters.AddWithValue("channel", ChannelName);
            cmd.Parameters.AddWithValue("payload", json);
            await cmd.ExecuteScalarAsync(ct);
        }
    }

    /// <summary>
    /// Chia batch theo giới hạn byte an toàn (spec §2): gộp nhiều payload vào 1 NOTIFY,
    /// tự chia nhỏ khi vượt ngưỡng.
    /// </summary>
    private static IEnumerable<IReadOnlyList<AvailabilityChangedPayload>> ChunkBySafeSize(
        IReadOnlyList<AvailabilityChangedPayload> changes)
    {
        var current = new List<AvailabilityChangedPayload>();
        var currentBytes = 0;

        foreach (var change in changes)
        {
            var size = EstimateSize(change);
            if (current.Count > 0 && currentBytes + size > SafeBatchTarget)
            {
                yield return current;
                current = new List<AvailabilityChangedPayload>();
                currentBytes = 0;
            }

            current.Add(change);
            currentBytes += size;
        }

        if (current.Count > 0)
            yield return current;
    }

    private static int EstimateSize(AvailabilityChangedPayload change)
    {
        // Ước tính an toàn cho JSON: Guid 36 ký tự × 2 + enum + int + long overhead
        return change.ShowId.ToString().Length
            + change.TargetId.ToString().Length
            + (change.NewStatus?.Length ?? 8)
            + 64; // overhead JSON keys/braces/quotes
    }
}
