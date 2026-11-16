namespace Ticketing.Core.Money;

/// <summary>
/// Một loại tiền tệ mà sự kiện được phép dùng, cùng SỐ CHỮ SỐ THẬP PHÂN của nó.
/// </summary>
/// <param name="Code">ISO 4217, luôn lưu và trả về dạng UPPER.</param>
/// <param name="MinorUnitDigits">
/// Số chữ số thập phân của đơn vị nhỏ nhất. VND = 0 (1 đồng là 1 minor unit), các
/// loại 2 chữ số = 2 (1 USD = 100 cents).
/// </param>
/// <param name="DisplayName">Tên tiếng Anh để hiển thị khi client cần nhãn.</param>
public sealed record CurrencyDefinition(string Code, int MinorUnitDigits, string DisplayName);

/// <summary>
/// Danh sách tiền tệ MỘT nguồn cho toàn hệ thống: Catalog chọn cho event, Booking quy
/// đổi sang minor unit, Payment hỏi provider, frontend định dạng.
///
/// <para><b>Vì sao danh sách này hẹp.</b> Một currency chỉ được liệt kê khi cả hai vế
/// đều đúng với code hiện tại:
///   - <b>Đơn vị lưu trữ</b>: <c>amountMinor</c> là số nguyên theo minor unit CỦA CHÍNH
///     currency đó, nên mọi chỗ đọc/ghi tiền phải hỏi <see cref="CurrencyCatalog"/> chứ
///     không được giả định ×100.
///   - <b>Adapter provider</b>: <c>PayPalAdapter</c> định dạng/parse đúng 2 chữ số thập
///     phân, nên chỉ nhận loại 2 chữ số. <c>VnpayAdapter</c> nhân ×100 sang đơn vị
///     hợp đồng của VNPay, chỉ đúng với VND (0 chữ số).
/// Thêm một loại mà không sửa adapter tương ứng sẽ tạo ra SỐ TIỀN SAI ngay tại request
/// đầu tiên — vì vậy mọi adapter đều phải hỏi <c>SupportsCurrency</c> trước khi gọi
/// provider, chứ không để provider từ chối.</para>
///
/// <para><b>Không có quy đổi ngoại tệ ở đây.</b> Currency là thuộc tính của sự kiện và
/// được chụp vào order; không tồn tại tỷ giá, rate snapshot hay FX. Nếu sau này cần cho
/// buyer trả VND qua PayPal thì đó là hạng mục riêng (conversion server-side, rate
/// snapshot, rounding, refund, settlement), KHÔNG mở rộng file này.</para>
/// </summary>
public static class CurrencyCatalog
{
    /// <summary>Currency mặc định cho event mới.</summary>
    public const string DefaultCode = "USD";

    /// <summary>Currency lịch sử dùng khi đọc payload cũ thiếu currency.</summary>
    public const string LegacyDefaultCode = "VND";

    public static readonly CurrencyDefinition Vnd = new("VND", 0, "Vietnamese Dong");
    public static readonly CurrencyDefinition Usd = new("USD", 2, "US Dollar");
    public static readonly CurrencyDefinition Eur = new("EUR", 2, "Euro");
    public static readonly CurrencyDefinition Gbp = new("GBP", 2, "Pound Sterling");

    private static readonly IReadOnlyList<CurrencyDefinition> All = [Vnd, Usd, Eur, Gbp];

    private static readonly Dictionary<string, CurrencyDefinition> ByCode =
        All.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    /// <summary>Danh sách cho form chọn currency của sự kiện.</summary>
    public static IReadOnlyList<CurrencyDefinition> Supported => All;

    /// <summary>
    /// Definition đã chuẩn hoá (UPPER), hoặc null khi null/blank/không hợp lệ.
    /// Đây là cổng duy nhất cho input của API: null = không có lựa chọn hợp lệ.
    /// </summary>
    public static CurrencyDefinition? Find(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : ByCode.GetValueOrDefault(code.Trim().ToUpperInvariant());

    public static bool IsSupported(string? code) => Find(code) is not null;

    public static int MinorUnitDigits(string code) =>
        Find(code)?.MinorUnitDigits
        ?? throw new ArgumentException($"Currency {code} is not supported.", nameof(code));

    /// <summary>
    /// Số minor unit có <paramref name="digits"/> chữ số thập phân (10^digits):
    /// VND = 1, các loại 2 chữ số = 100.
    /// </summary>
    private static decimal ScaleFor(int digits) => digits switch
    {
        0 => 1m,
        2 => 100m,
        _ => throw new ArgumentOutOfRangeException(nameof(digits), digits, "Unsupported minor unit precision.")
    };

    /// <summary>
    /// Quy đổi <paramref name="amount"/> (đơn vị lớn) sang minor unit của
    /// <paramref name="code"/>. Làm tròn NỬA RA XA SỐ 0 — đây là quyết định đã có cho
    /// VND và giữ nguyên cho mọi currency mới; không tự ý đổi thành cắt bỏ phần lẻ.
    /// </summary>
    public static long ToMinor(decimal amount, string code) =>
        checked((long)Math.Round(amount * ScaleFor(MinorUnitDigits(code)), 0, MidpointRounding.AwayFromZero));

    /// <summary>Ngược của <see cref="ToMinor"/> — dùng cho hiển thị và log.</summary>
    public static decimal FromMinor(long amountMinor, string code) =>
        amountMinor / ScaleFor(MinorUnitDigits(code));
}
