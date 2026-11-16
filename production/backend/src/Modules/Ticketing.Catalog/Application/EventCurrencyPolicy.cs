using Ticketing.Core.Exceptions;
using Ticketing.Core.Contracts;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application;

/// <summary>
/// Chính sách currency của sự kiện, dùng chung cho create và update để hai nhánh trả
/// về CÙNG một lỗi.
///
/// <para>Không validate ở đây việc "hai hạng vé khác currency": điều đó không thể xảy
/// ra vì <c>TicketType</c> không mang currency — nó thuộc <c>Event</c>. Xem
/// <see cref="Domain.Entities.Event.Currency"/>.</para>
/// </summary>
public static class EventCurrencyPolicy
{
    public const string ChangeBlockedMessage =
        "Event currency cannot be changed once the event has orders or payments. Existing transactions keep the currency captured at checkout.";

    /// <summary>
    /// Chuẩn hoá + kiểm tra currency do client gửi. null/blank trả về mặc định USD.
    /// Mã không hợp lệ ném <see cref="ValidationException"/> với mã lỗi ổn định
    /// <see cref="BusinessErrorCodes.EventCurrencyNotSupported"/> — không bao giờ thay
    /// bằng VND, vì đó là ghi sai đơn vị tiền vào một sự kiện đã chọn.
    /// </summary>
    public static string Resolve(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
            return CurrencyCatalog.DefaultCode;

        return CurrencyCatalog.Find(requested)?.Code
            ?? throw new ValidationException(
                BusinessErrorCodes.EventCurrencyNotSupported,
                $"Currency '{requested.Trim()}' is not supported. Allowed: {AllowedList()}.");
    }

    /// <summary>Danh sách mã hợp lệ để nhúng vào message lỗi.</summary>
    public static string AllowedList() =>
        string.Join(", ", CurrencyCatalog.Supported.Select(c => c.Code));

    /// <summary>Rejects publication when no enabled payment route can settle the event currency.</summary>
    public static void EnsureSupportedForPublishing(
        string currency,
        IEventPaymentCurrencySupport paymentCurrencySupport)
    {
        var definition = CurrencyCatalog.Find(currency);
        if (definition is null || !paymentCurrencySupport.SupportsCurrency(definition.Code))
            throw new ValidationException(
                BusinessErrorCodes.EventCurrencyNotSupported,
                $"Currency '{currency}' is not supported by any enabled payment provider.");
    }
}
