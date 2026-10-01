using System.Diagnostics.Metrics;
using Ticketing.Admission.Application;

namespace Ticketing.Admission.Observability;

/// <summary>
/// Metric của luồng check-in (Prompt 11).
///
/// <para><b>Cardinality là hàng duy nhất khiến metric giết được Prometheus.</b> Vì vậy ở đây
/// chỉ gắn nhãn theo MÃ KẾT QUẢ (tập hữu hạn ~12 giá trị) — tuyệt đối không gắn ticketId,
/// showId, gateId, staffId hay token. Một metric "số vé đã quét theo từng vé" không phải metric,
/// mà là một cái tự làm nghẽn hệ thống giám sát chính nó.</para>
///
/// <para>Ops cần biết vé nào hỏng khi hỗ trợ: thông tin đó đến từ bảng <c>check_ins</c> và
/// structured log, không đến từ label metric. Trộn hai loại dữ liệu đó lại là cách quen thuộc
/// làm hỏng cả dashboard lẫn đường truy vết sự cố.</para>
///
/// <para>Cố ý KHÔNG phát metric cho mỗi bước con (replay/conflict/verifier/authorization):
/// chúng đều là một giá trị của nhãn <c>result</c>, và đếm riêng sẽ tạo nhiều chuỗi chỉ để
/// phân biệt những thứ mà dashboard đã gộp sẵn.</para>
/// </summary>
public sealed class CheckInMetrics : IDisposable
{
    /// <summary>Tên meter để cấu hình exporter theo đúng tên này.</summary>
    public const string MeterName = "Ticketing.Admission";

    private readonly Meter _meter;

    public CheckInMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");
        Scans = _meter.CreateCounter<long>("ticketing.admission.check_in.scans", "{scan}",
            "Số lần quét vé theo mã kết quả (accepted, already_used, replayed, revoked, ...).");
        Duration = _meter.CreateHistogram<double>("ticketing.admission.check_in.duration", "ms",
            "Độ trễ xử lý một lần quét vé, tính từ lúc nhận request.");
    }

    /// <summary>Bộ đếm theo kết quả. Nhãn duy nhất là <c>result</c>.</summary>
    public Counter<long> Scans { get; }

    /// <summary>Độ trễ xử lý; nhãn <c>result</c> để Ops thấy nhánh chậm (khoá vé, idempotency).</summary>
    public Histogram<double> Duration { get; }

    /// <summary>Ghi nhận một lần quét. <paramref name="result"/> là enum, không phải chuỗi tự do.</summary>
    public void RecordScan(CheckInResultCode result) =>
        Scans.Add(1, new KeyValuePair<string, object?>("result", result.ToString()));

    public void RecordDuration(CheckInResultCode result, double milliseconds) =>
        Duration.Record(milliseconds, new KeyValuePair<string, object?>("result", result.ToString()));

    public void Dispose() => _meter.Dispose();
}