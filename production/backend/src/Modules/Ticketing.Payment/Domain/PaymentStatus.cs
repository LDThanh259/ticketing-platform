namespace Ticketing.Payment.Domain;

public enum PaymentStatus { Pending, Paid, Expired, Refunded, UnknownPendingReconciliation }

/// <summary>
/// Pending = còn việc cho người xử lý; Resolved = discrepancy đã được giải quyết bởi một transition
/// đã xác minh (giữ nguyên dấu vết, không còn nằm trong hàng chờ); Refunded = đã hoàn tiền.
/// </summary>
public enum PaymentExceptionStatus { Pending, Resolved, Refunded }
