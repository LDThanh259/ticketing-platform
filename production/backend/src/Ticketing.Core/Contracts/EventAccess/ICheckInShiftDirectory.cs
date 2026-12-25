namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>
/// Admission cho Catalog biết số ca trực còn hiệu lực cấp theo một bản ghi nhân sự, để giao diện
/// báo trước khi thu hồi. Catalog không tham chiếu Admission nên đi qua contract này.
/// </summary>
public interface ICheckInShiftDirectory
{
    /// <summary>
    /// Ca gắn <paramref name="eventMemberId"/>, chưa thu hồi và chưa hết hạn tại <paramref name="at"/>
    /// (kể cả ca chưa bắt đầu): đúng các ca Admission sẽ thu hồi khi nhận tin thu hồi bản ghi này.
    /// Ca của bản ghi trước (đang chờ thu hồi) và ca cũ chưa gắn bản ghi không được tính.
    /// </summary>
    Task<int> CountActiveAsync(Guid eventMemberId, DateTime at, CancellationToken cancellationToken = default);
}
