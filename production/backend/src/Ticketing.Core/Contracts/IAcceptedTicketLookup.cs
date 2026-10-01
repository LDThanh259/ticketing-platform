namespace Ticketing.Core.Contracts;

/// <summary>
/// Ticketing → Admission (ngược chiều với <see cref="ITicketStateReader"/>): hỏi vé nào đã
/// được nhận ở cổng.
///
/// <para><b>Vì sao cần:</b> theo D11, trạng thái "đã quét" do Admission sở hữu và
/// <c>tickets</c> không có cột nào để ghi nó. Nhưng chính sách D15 (chốt 2026-10-02) yêu cầu:
/// khi hoàn tiền thu hồi một vé ĐÃ có check-in Accepted thì phải giữ nguyên lịch sử Accepted,
/// thu hồi token cho lần dùng sau, và ghi một tín hiệu manual-review. Để biết vé nào rơi vào
/// trường hợp đó, module thực hiện thu hồi phải hỏi Admission — hỏi bảng của module khác
/// không được, nên hỏi qua contract này.</para>
///
/// <para>Contract chỉ trả về <b>tập id vé</b>: không PII, không dữ liệu quét chi tiết, không
/// thông tin khách. Người gọi không cần biết ai quét, quét ở cổng nào.</para>
/// </summary>
public interface IAcceptedTicketLookup
{
    /// <summary>
    /// Các vé trong <paramref name="ticketIds"/> đã có kết quả check-in Accepted.
    ///
    /// <para>Chỉ trả về id có trong đầu vào và đã được nhận — không tiện ích "lấy tất cả".</para>
    /// </summary>
    Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        IReadOnlyCollection<Guid> ticketIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Hiện thực rỗng cho môi trường không bật Admission (chưa migrate, hoặc chỉ chạy Ticketing).
///
/// <para>Trả về tập rỗng là <b>đúng</b> trong trường hợp đó: không có module Admission thì không
/// có bảng <c>check_ins</c>, tức là không có vé nào "đã được nhận". Giá trị rỗng ở đây không phải
/// "chưa biết" mà là "không tồn tại".</para>
/// </summary>
public sealed class EmptyAcceptedTicketLookup : IAcceptedTicketLookup
{
    public Task<IReadOnlySet<Guid>> GetAcceptedTicketIdsAsync(
        IReadOnlyCollection<Guid> ticketIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
}