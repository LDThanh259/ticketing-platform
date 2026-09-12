namespace Ticketing.Payment.Domain;

public enum PaymentStatus { Pending, Paid, Expired, Refunded, UnknownPendingReconciliation }
public enum PaymentExceptionStatus { Pending, Refunded }
