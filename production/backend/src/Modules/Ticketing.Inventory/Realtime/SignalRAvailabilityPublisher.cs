using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Ticketing.Inventory.Api.Hubs;

namespace Ticketing.Inventory.Realtime;

/// <summary>
/// Publisher availability qua SignalR (đề án refactor SSE → SignalR, bước A).
/// Dùng <see cref="IHubContext{THub,TClient}"/> để gửi event batch tới group
/// "availability:show:{showId}" trên AvailabilityHub của instance hiện tại.
///
/// Điểm thiết kế bắt buộc:
/// - Singleton an toàn: IHubContext thread-safe, publisher không giữ state theo connection;
///   chỉ giữ counter sequence per show (mỗi instance độc lập — không dùng static state
///   để đồng bộ nhiều instance, scale-out vẫn dựa vào Postgres NOTIFY fan-out).
/// - Best-effort: lỗi gửi được log, KHÔNG ném ra ngoài — client phục hồi bằng snapshot REST.
/// - Chỉ gửi event batch (<see cref="IAvailabilityHubClient.AvailabilityBatch"/>) để giảm overhead.
/// - Log showId + số change + instance id; không log payload chi tiết (không nhạy cảm nhưng tránh noise).
/// </summary>
public sealed class SignalRAvailabilityPublisher(
    IHubContext<AvailabilityHub, IAvailabilityHubClient> hubContext,
    ILogger<SignalRAvailabilityPublisher> logger) : IAvailabilityRealtimePublisher
{
    /// <summary>
    /// Tên group SignalR cho một show. CHỈ tạo từ server với GUID format "N"
    /// (không dấu gạch) — client không được tự chế group name (đề án §4).
    /// </summary>
    public static string GroupName(Guid showId) => $"availability:show:{showId:N}";

    /// <summary>
    /// Id instance API hiện tại — đi kèm log để trace delivery đa instance
    /// (mỗi process sinh một lần, sống suốt vòng đời).
    /// </summary>
    public static readonly string InstanceId = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Giới hạn số change trong MỘT message SignalR (đề án §6: giới hạn batch size).
    /// NOTIFY payload đã được chunk ≤ ~6000 bytes trước listener nên batch thực tế nhỏ;
    /// chặn này là phòng thủ cho trường hợp payload lớn bất thường.
    /// </summary>
    internal const int MaxChangesPerMessage = 500;

    // Sequence monotonic theo show, tính riêng trên instance này (logical publisher).
    private readonly ConcurrentDictionary<Guid, long> _sequences = new();

    public async Task PublishAsync(IReadOnlyList<AvailabilityChangedPayload> changes, CancellationToken ct = default)
    {
        foreach (var group in changes.GroupBy(c => c.ShowId))
        {
            var showId = group.Key;
            var payloads = group.ToList();
            if (payloads.Count == 0)
            {
                continue;
            }

            try
            {
                ct.ThrowIfCancellationRequested();

                long firstSequence = 0;
                var sentMessages = 0;
                foreach (var chunk in payloads.Chunk(MaxChangesPerMessage))
                {
                    // Mỗi message SignalR một sequence riêng (monotonic theo show trên instance này).
                    var sequence = _sequences.AddOrUpdate(showId, 1, (_, current) => current + 1);
                    firstSequence = firstSequence == 0 ? sequence : firstSequence;

                    var message = new AvailabilityChangedBatchMessage(
                        showId,
                        sequence,
                        chunk.Select(p => new AvailabilityChangedMessage(
                            p.TargetType,
                            p.TargetId,
                            p.NewStatus,
                            p.AvailableCount,
                            p.Version)).ToList());

                    await hubContext.Clients
                        .Group(GroupName(showId))
                        .AvailabilityBatch(message);
                    sentMessages++;
                }

                logger.LogInformation(
                    "Published availability for show {ShowId}: {ChangeCount} change(s) in {MessageCount} message(s), first sequence {FirstSequence}, instance {InstanceId}.",
                    showId, payloads.Count, sentMessages, firstSequence, InstanceId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Delivery realtime là best-effort: không ném ra (listener/publisher phải sống),
                // client phát hiện gap qua sequence/version rồi resync snapshot.
                logger.LogError(ex,
                    "Failed to publish availability for show {ShowId}: {ChangeCount} change(s), instance {InstanceId}.",
                    showId, payloads.Count, InstanceId);
            }
        }
    }
}
