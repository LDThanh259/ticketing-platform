namespace Ticketing.Core.Contracts;

/// <summary>Reports whether an enabled payment route can settle an event currency.</summary>
public interface IEventPaymentCurrencySupport
{
    bool SupportsCurrency(string currency);
}
