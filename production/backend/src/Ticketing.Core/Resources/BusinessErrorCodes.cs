namespace Ticketing.Core.Resources;

/// <summary>
/// Numeric Business Error Codes categorized by domain modules.
/// </summary>
public static class BusinessErrorCodes
{
    // ==========================================
    // 1000 - 1999: System & Common Errors
    // ==========================================
    public const int ValidationError = 1001;
    public const int Unauthorized = 1002;
    public const int Forbidden = 1003;
    public const int NotFound = 1004;
    public const int Conflict = 1009;
    public const int RateLimited = 1429;
    public const int InternalError = 1500;
    public const int BadGateway = 1502;

    // ==========================================
    // 2000 - 2999: Identity & Authentication Module
    // ==========================================
    public const int InvalidToken = 2001;
    public const int TokenExpired = 2002;
    public const int UserNotFound = 2003;
    public const int SessionExpired = 2004;
    public const int CsrfInvalid = 2005;
    public const int UserLocked = 2006;
    public const int UserBlocked = 2007;

    // ==========================================
    // 3000 - 3999: Catalog Module
    // ==========================================
    public const int EventNotFound = 3001;
    public const int EventCancelled = 3002;

    // ==========================================
    // 4000 - 4999: Inventory & MapDefinition Module
    // ==========================================
    public const int SeatAlreadyLocked = 4001;
    public const int SeatNotAvailable = 4002;

    // ==========================================
    // 5000 - 5999: Booking Module
    // ==========================================
    public const int TicketSoldOut = 5001;
    public const int InventoryHoldExpired = 5002;

    // ==========================================
    // 6000 - 6999: Payment Module
    // ==========================================
    public const int PaymentFailed = 6001;
    public const int PaymentDeclined = 6002;

    // ==========================================
    // 7000 - 7999: Ticketing & Admission Module
    // ==========================================
    public const int TicketAlreadyScanned = 7001;
    public const int InvalidQrCode = 7002;

    // ==========================================
    // 8000 - 8999: Notification Module
    // ==========================================
    public const int EmailSendFailed = 8001;
    public const int TemplateNotFound = 8002;
    public const int NotificationNotFound = 8003;
    public const int ScheduledTimeInPast = 8004;

    // ==========================================
    // 9000 - 9999: Media Module
    // ==========================================
    public const int MediaNotFound = 9001;
    public const int MediaInvalidContentType = 9002;
    public const int MediaFileTooLarge = 9003;
    public const int MediaUploadSessionExpired = 9004;
    public const int MediaUploadSessionAborted = 9005;
    public const int MediaPartMissing = 9006;
    public const int MediaTranscodeFailed = 9007;
}
