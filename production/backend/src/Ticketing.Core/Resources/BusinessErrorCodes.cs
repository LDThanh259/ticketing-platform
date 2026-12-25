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
    public const int DependencyUnavailable = 1503;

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
    public const int AccountActionAccepted = 2008;
    public const int AccountConfirmationInvalid = 2009;
    public const int PasswordResetInvalid = 2010;
    public const int LoginFailed = 2011;
    public const int MembershipVersionConflict = 2012;
    public const int OrganizationOwnerInvariantViolation = 2013;
    public const int MembershipSelfChangeForbidden = 2014;
    public const int SystemRoleReadOnly = 2015;
    public const int OrganizationAlreadyHasValidOwner = 2016;

    // ==========================================
    // 3000 - 3999: Catalog Module
    // ==========================================
    public const int EventNotFound = 3001;
    public const int EventCancelled = 3002;
    public const int EventNotEditable = 3003;      // Event không còn Draft
    public const int EventNotPublishable = 3004;   // Thiếu banner / show / ticket type capacity
    public const int ShowNotFound = 3005;
    public const int ShowTimeOutOfEventRange = 3006;
    public const int ShowNotEditable = 3007;       // Show không còn Scheduled
    public const int TicketTypeNotFound = 3008;
    public const int TicketTypeCapacityImmutable = 3009; // capacity không được sửa sau khi tạo
    public const int TicketTypeInvalidSalesWindow = 3010;
    public const int TicketTypeMinMaxOrderInvalid = 3011;
    public const int VenueNotFound = 3012;
    public const int MediaBannerNotFound = 3013;   // banner media không tồn tại ở Media module
    public const int SeatMapSectionNotFound = 3014; // section map không tồn tại / chưa có capacity
    public const int SeatMapSectionCapacityExceeded = 3015; // capacity vượt số ghế thực tế của section
    public const int EventNotOwned = 3016;         // Organizer không sở hữu Event
    public const int EventAlreadyPublished = 3017;
    public const int InvalidEventStatusTransition = 3018;
    public const int EventCurrencyNotSupported = 3019;  // currency không có trong CurrencyCatalog
    public const int EventCurrencyChangeLocked = 3020; // đã có order/payment → không đổi currency
    public const int ShowConfigConflict = 3021;
    public const int DuplicateSectionAssignment = 3022;
    public const int TicketAssignedMultipleSections = 3023;
    public const int InvalidTicketShowMismatch = 3024;
    public const int SeatedCapacityMismatch = 3025;
    public const int PhysicalSafetyLimitExceeded = 3026;
    public const int ShowLockedPublished = 3027;
    public const int DraftSizeExceeded = 3028;
    public const int InvalidShowTimeWindow = 3029;
    public const int CannotDeleteActiveShow = 3030;
    public const int UnconfiguredTicketsRemain = 3031;
    public const int DraftConcurrentModification = 3032;
    public const int InvalidSchemaVersion = 3033;
    // Nhân sự sự kiện
    public const int EventMemberNotFound = 3034;
    public const int EventMemberAlreadyAssigned = 3035;   // đã có bản ghi chưa thu hồi cho (sự kiện, người)
    public const int EventRoleNotAvailable = 3036;        // mã lạ hoặc vai trò chưa mở ở đợt hiện tại
    public const int EventMemberVersionConflict = 3037;
    public const int EventMemberNotEligible = 3038;       // không phải thành viên BTC đang hoạt động của tổ chức sở hữu
    public const int EventMemberExpiryInvalid = 3039;     // hạn quyền không ở tương lai
    public const int EventMembershipDisabled = 3040;      // EventMembershipV1 đang tắt
    public const int EventMemberExpired = 3041;           // bản ghi đã quá hạn: phân công lại thay vì sửa

    // ==========================================
    // 4000 - 4999: Inventory & MapDefinition Module
    // ==========================================
    public const int SeatAlreadyLocked = 4001;
    public const int SeatNotAvailable = 4002;
    public const int MapImmutable = 4003;
    public const int MapVersionConflict = 4004;

    // ==========================================
    // 5000 - 5999: Booking Module
    // ==========================================
    public const int TicketSoldOut = 5001;
    public const int InventoryHoldExpired = 5002;
    public const int PriceChanged = 5003;
    public const int InventoryUnavailable = 5004;
    public const int IdempotencyKeyReused = 5005;
    public const int ConcurrentModification = 5006;
    public const int DuplicateSeatInRequest = 5007;
    public const int OrderQuantityOutOfRange = 5008;
    public const int TicketTypeNotActive = 5009;
    public const int OrderAlreadyCreated = 5010;
    public const int HoldNotActive = 5011;
    public const int ActiveHoldExists = 5012;
    public const int FeePolicyUnavailable = 5013;
    public const int FeeExceedsTicketSubtotal = 5014;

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
    public const int TicketRevoked = 7003;             // vé đã thu hồi (TICKETING-003)
    public const int CheckInWrongShow = 7004;           // vé thuộc show khác (D1 WrongShow)
    public const int CheckInKeyReused = 7005;           // Idempotency-Key dùng lại với payload khác
    public const int CheckInShowNotFound = 7006;
    public const int CheckInForbidden = 7007;           // thiếu permission hoặc ngoài phạm vi assignment
    public const int CheckInIdempotencyInProgress = 7008;
    public const int QrSigningNotConfigured = 7009;     // thiếu key ký vé (D5)

    // ==========================================
    // 8000 - 8999: Notification Module
    // ==========================================
    public const int EmailSendFailed = 8001;
    public const int TemplateNotFound = 8002;
    public const int NotificationNotFound = 8003;
    public const int ScheduledTimeInPast = 8004;
    public const int NotificationSuppressed = 8005;   // cấu hình chủ động tắt key này
    public const int NotificationKeyUnknown = 8006;   // key không có trong NotificationKeyCatalog
    public const int NotificationTemplateVariableInvalid = 8007;
    public const int NotificationSendFailed = 8008;      // ít nhất một kênh gửi hỏng (retry được)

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
