namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>
/// Admission cho Catalog biết số ca trực còn hiệu lực của một người trên các show, để giao diện
/// báo trước khi thu hồi nhân sự. Catalog không tham chiếu Admission nên đi qua contract này.
/// </summary>
public interface ICheckInShiftDirectory
{
    /// <summary>Ca chưa thu hồi và chưa hết hạn tại <paramref name="at"/> (kể cả ca chưa bắt đầu).</summary>
    Task<int> CountActiveAsync(
        Guid staffUserId, IReadOnlyCollection<Guid> showIds, DateTime at, CancellationToken cancellationToken = default);
}
