using System.Diagnostics.Metrics;
using Ticketing.Admission.Application;

namespace Ticketing.Admission.Observability;

/// <summary>
/// Metric của luồng check-in (Prompt 11).
///
/// <para>Metric tổng chỉ gắn nhãn kết quả. Metric theo cổng chỉ nhận gateId sau khi assignment
/// đã xác nhận cổng hợp lệ; cả hai tuyệt đối không gắn ticketId, showId, staffId hay token.</para>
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
        ScansByGate = _meter.CreateCounter<long>("ticketing.admission.check_in.scans_by_gate", "{scan}",
            "Số lần quét đã qua kiểm tra assignment, theo gate và kết quả.");
        Duration = _meter.CreateHistogram<double>("ticketing.admission.check_in.duration", "ms",
            "Độ trễ xử lý một lần quét vé, tính từ lúc nhận request.");
        HttpResponses = _meter.CreateCounter<long>("ticketing.admission.check_in.http.responses", "{response}",
            "HTTP status của request check-in, gồm cả request bị rate limit.");
        HttpDuration = _meter.CreateHistogram<double>("ticketing.admission.check_in.http.duration", "ms",
            "Độ trễ HTTP toàn request check-in, gồm cả rate limiter.");
        CrossGateTicketScans = _meter.CreateCounter<long>("ticketing.admission.check_in.cross_gate_ticket_scans", "{scan}",
            "Valid ticket scans observed at a different gate within five minutes.");
        OfflineAnomalies = _meter.CreateCounter<long>("ticketing.admission.offline.anomalies", "{scan}",
            "Offline check-in events with clock, assignment, or revocation anomalies.");
        OfflineConflicts = _meter.CreateCounter<long>("ticketing.admission.offline.conflicts", "{scan}",
            "Offline check-in events that lost the server-arrival uniqueness race.");
    }

    /// <summary>Bộ đếm theo kết quả. Nhãn duy nhất là <c>result</c>.</summary>
    public Counter<long> Scans { get; }

    public Counter<long> ScansByGate { get; }

    /// <summary>Độ trễ xử lý; nhãn <c>result</c> để Ops thấy nhánh chậm (khoá vé, idempotency).</summary>
    public Histogram<double> Duration { get; }

    public Counter<long> HttpResponses { get; }

    public Histogram<double> HttpDuration { get; }

    public Counter<long> CrossGateTicketScans { get; }

    public Counter<long> OfflineAnomalies { get; }

    public Counter<long> OfflineConflicts { get; }

    public void RecordCrossGateTicketScan() => CrossGateTicketScans.Add(1);

    public void RecordOfflineAnomaly(string type) =>
        OfflineAnomalies.Add(1, new KeyValuePair<string, object?>("type", type));

    public void RecordOfflineConflict() => OfflineConflicts.Add(1);

    /// <summary>Ghi nhận một lần quét. <paramref name="result"/> là enum, không phải chuỗi tự do.</summary>
    public void RecordScan(CheckInResultCode result) =>
        Scans.Add(1, new KeyValuePair<string, object?>("result", result.ToString()));

    public void RecordScanByGate(CheckInResultCode result, Guid gateId) =>
        ScansByGate.Add(1,
            new KeyValuePair<string, object?>("gate_id", gateId.ToString("N")),
            new KeyValuePair<string, object?>("result", result.ToString()));

    public void RecordDuration(CheckInResultCode result, double milliseconds) =>
        Duration.Record(milliseconds, new KeyValuePair<string, object?>("result", result.ToString()));

    public void RecordHttpResponse(int statusCode, double milliseconds)
    {
        var status = statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var tag = new KeyValuePair<string, object?>("status_code", status);
        HttpResponses.Add(1, tag);
        HttpDuration.Record(milliseconds, tag);
    }

    public void Dispose() => _meter.Dispose();
}
