using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission.Application;

/// <summary>Kết quả tra cổng cho một (showId, gateId).</summary>
public enum GateLookup
{
    /// <summary>Cổng tồn tại, đang hoạt động và thuộc đúng show trong request.</summary>
    Usable = 0,

    /// <summary>Không có cổng nào mang id này.</summary>
    NotFound = 1,

    /// <summary>Cổng tồn tại nhưng thuộc show KHÁC — cùng kết luận với NotFound ở tầng API.</summary>
    OtherShow = 2,

    /// <summary>Cổng thuộc đúng show nhưng đã bị vô hiệu hoá: không cấp phân công, không quét.</summary>
    Inactive = 3
}

/// <summary>Kết quả tạo cổng.</summary>
public enum GateCreateOutcome
{
    /// <summary>Đã tạo.</summary>
    Created = 0,

    /// <summary>Mã đã có trong show này.</summary>
    CodeTaken = 1
}

/// <summary>
/// Nguồn sự thật cho "cổng này có thật không, thuộc show nào, còn dùng được không" (D8).
///
/// <para><b>Vì sao cần lớp này.</b> Trước đây <c>gateId</c> chỉ là một <c>Guid</c> client gửi
/// lên: UUID đúng hình thức vẫn có thể là cổng của show khác, cổng không tồn tại, hoặc cổng đã
/// đóng. Không có bảng <c>gates</c> thì không có nơi nào để hỏi, và "cổng thuộc tổ chức nào"
/// không truy vết được — đúng khoảng trống đã ghi ở mục 12.1 của report Phase 9.</para>
///
/// <para><b>Không lưu OrganizationId ở đây.</b> Tổ chức suy ra từ show qua
/// <c>IShowOrganizationResolver</c> (show → event → organization). Nhân bản nó vào gate sẽ tạo
/// ra hai nguồn sự thật cho cùng một câu hỏi; FK composite với show thì đã đảm bảo tính đúng
/// đắn của dữ liệu mà không cần cột thừa.</para>
/// </summary>
public sealed class GateStore(AdmissionDbContext db)
{
    /// <summary>
    /// Tra một cổng theo đúng (showId, gateId). Không phân biệt "không tồn tại" với "thuộc show
    /// khác" ở tầng API — cùng một kết luận là không dùng được, và không lộ ra cổng của show
    /// nào tồn tại.
    /// </summary>
    public async Task<GateLookup> ResolveAsync(Guid showId, Guid gateId, CancellationToken ct)
    {
        var gate = await db.Gates.AsNoTracking()
            .Where(g => g.Id == gateId)
            .Select(g => new { g.ShowId, g.Status })
            .SingleOrDefaultAsync(ct);

        if (gate is null) return GateLookup.NotFound;
        if (gate.ShowId != showId) return GateLookup.OtherShow;
        return gate.Status == GateStatus.Active ? GateLookup.Usable : GateLookup.Inactive;
    }

    /// <summary>
    /// Chuẩn hoá mã cổng trước khi ghi: cắt khoảng trắng và VIẾT HOA.
    ///
    /// <para>Lý do: unique index là trên chuỗi, mà "GATE-A" và "gate a" là hai chuỗi khác nhau
    /// — cùng một cổng trên hai biển khác nhau sẽ né được ràng buộc trùng mã. Chuẩn hoá một lần
    /// ở đây giữ "một mã, một cổng" đúng với điều nhân viên hiểu.</para>
    /// </summary>
    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    /// <summary>Danh sách cổng của một show, theo mã (dùng cho màn hình vận hành cổng).</summary>
    public Task<List<Gate>> ListAsync(Guid showId, CancellationToken ct) =>
        db.Gates.AsNoTracking()
            .Where(g => g.ShowId == showId)
            .OrderBy(g => g.Code)
            .ToListAsync(ct);

    /// <summary>
    /// Đọc một cổng theo id để endpoint quyết định phạm vi tổ chức (tổ chức suy ra từ show của
    /// nó). Không lọc tổ chức ở đây vì Admission không biết tổ chức của show — việc đó hỏi
    /// <c>IShowOrganizationResolver</c> ở tầng API.
    /// </summary>
    public Task<Gate?> GetAsync(Guid gateId, CancellationToken ct) =>
        db.Gates.AsNoTracking().SingleOrDefaultAsync(g => g.Id == gateId, ct);

    /// <summary>
    /// Tạo cổng. <paramref name="code"/> được chuẩn hoá.
    ///
    /// <para><b>Vì sao kiểm tra trùng mã ở tầng ứng dụng, không chỉ dựa vào unique index.</b>
    /// Nếu chỉ dựa vào index thì lỗi trùng mã chỉ lộ ra dưới dạng ngoại lệ driver
    /// (<c>PostgresException 23505</c>), tức mã HTTP trả về phụ thuộc vào provider đang chạy —
    /// và một hạ tầng mà không siết unique index sẽ im lặng cho hai cổng cùng mã. Kiểm tra ở
    /// đây cho kết quả nhất quán mọi nơi; unique index vẫn giữ làm chốt chặn cuối cho
    /// trường hợp hai request cùng lúc đều qua bước kiểm tra (race), nên không phải lựa chọn
    /// hoặc/thay thế mà là lớp giữ cửa ở cả hai tầng.</para>
    /// </summary>
    public async Task<(GateCreateOutcome Outcome, Gate? Gate)> CreateAsync(
        Guid showId, string code, string name, Guid actorId, DateTime now, CancellationToken ct)
    {
        var normalized = NormalizeCode(code);
        if (await db.Gates.AnyAsync(g => g.ShowId == showId && g.Code == normalized, ct))
            return (GateCreateOutcome.CodeTaken, null);

        var gate = new Gate
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            Code = normalized,
            Name = name.Trim(),
            Status = GateStatus.Active,
            CreatedBy = actorId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Gates.Add(gate);
        await db.SaveChangesAsync(ct);
        return (GateCreateOutcome.Created, gate);
    }

    /// <summary>
    /// Chuyển trạng thái cổng. Idempotent: bật lại một cổng đang bật không lỗi.
    ///
    /// <para><b>Không có hàm xoá.</b> Cổng đã có lịch sử check-in là dữ liệu đối soát cửa; cách
    /// ngừng dùng là vô hiệu hoá, và FK Restrict chặn cả xoá cứng ở tầng DB.</para>
    /// </summary>
    public async Task<Gate?> SetStatusAsync(
        Guid gateId, GateStatus status, Guid actorId, DateTime now, CancellationToken ct)
    {
        var gate = await db.Gates.SingleOrDefaultAsync(g => g.Id == gateId, ct);
        if (gate is null) return null;
        if (gate.Status != status)
        {
            gate.Status = status;
            gate.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return gate;
    }
}
