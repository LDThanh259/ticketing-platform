using Ticketing.Core.Contracts;

namespace Ticketing.Infrastructure.Persistence;

/// <summary>
/// D11 (đề xuất agent — owner chưa chốt) — cơ chế serialization BẮT BUỘC giữa
/// <c>quét vé</c> (Admission) và <c>thu hồi vé</c> (Ticketing).
///
/// <para><b>Vì sao cần.</b> Cả hai đều đọc trạng thái vé rồi ghi trạng thái khác nhau. Nếu hai
/// transaction đọc cùng một vé ở trạng thái <c>Issued</c> rồi cùng commit, hệ thống sẽ có
/// một vé vừa bị quét cửa vừa bị thu hồi (hoặc ngược lại), và người đã vào cổng bị coi là
/// chưa vào. Chỉ một cách sửa tất cả: cùng một <b>điểm serialize</b> — khóa dòng <c>tickets</c>
/// theo <c>FOR UPDATE</c> trên cùng một transaction.</para>
///
/// <para><b>Vì sao đặt ở đây, không đặt ở Ticketing.Core.</b> Contract này mang
/// <see cref="ICrossModuleUnitOfWork"/>, mà Ticketing.Core cố ý không phụ thuộc gì (shared
/// kernel zero-dependency). Ticketing.Infrastructure là nơi duy nhất mà cả Ticketing lẫn
/// Admission đều tham chiếu và đã chứa <see cref="ICrossModuleUnitOfWork"/>.</para>
///
/// <para><b>Transaction boundary.</b> Admission: <c>BeginAsync</c> (connection + transaction
/// dùng chung) → <c>ITicketStateGuard.LockAsync</c> → validate → ghi <c>check_ins</c> +
/// idempotency → <c>CommitAsync</c>. <c>RollbackAsync</c> khi bất kỳ bước nào lỗi; không bao
/// giờ commit một trạng thái nửa vời.</para>
///
/// <para><b>Lock ordering.</b> Luôn <c>tickets</c> trước, rồi tới bảng của Admission. Lệnh thu
/// hồi của Ticketing dùng CHUNG hằng số SQL này nên thứ tự khóa là giống nhau ở hai phía —
/// tránh deadlock kiểu ABBA.</para>
///
/// <para><b>Deadlock / retry.</b> Nếu PostgreSQL trả deadlock hoặc serialization failure
/// (SQLSTATE 40P01 / 40001), lớp gọi phải retry CẢ transaction (không retry lẻ một câu lệnh).
/// Hàm này không tự retry: retry trong lúc giữ transaction chỉ làm hỏng thứ đang giữ.</para>
///
/// <para><b>Không phải eventual consistency.</b> Nếu kiến trúc hiện tại không cho phép
/// transaction dùng chung giữa hai module, đây là lúc phải DỪNG và đưa ra lựa chọn
/// eventual consistency có rủi ro cho owner — không được tự chọn.</para>
/// </summary>
public interface ITicketStateGuard
{
    /// <summary>
    /// Khóa dòng vé và trả trạng thái đọc được <b>dưới khóa</b>.
    /// Phải được gọi sau <see cref="ICrossModuleUnitOfWork.BeginAsync"/>.
    /// </summary>
    /// <returns>
    /// Snapshot hiện tại, hoặc <c>null</c> khi vé không tồn tại. Giá trị trả về đã nhất quán
    /// với những gì Ticketing sẽ ghi cho tới khi transaction kết thúc.
    /// </returns>
    Task<TicketStateSnapshot?> LockAsync(
        ICrossModuleUnitOfWork unitOfWork, Guid ticketId, CancellationToken cancellationToken = default);
}
