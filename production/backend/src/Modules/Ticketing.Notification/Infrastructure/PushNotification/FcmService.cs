using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;
using Ticketing.Notification.Application.Interfaces;
using Ticketing.Notification.Domain.Entities;
using DomainNotificationPriority = Ticketing.Notification.Domain.Entities.NotificationPriority;

namespace Ticketing.Notification.Infrastructure.PushNotification;

/// <summary>
/// Dịch vụ gửi push notification qua Firebase Admin SDK (FCM).
/// Khởi tạo lazy + graceful: nếu thiếu credential file, mọi lệnh gửi trả về
/// kết quả failed thay vì crash host.
/// </summary>
public class FcmService : IFcmService
{
    private readonly FirebaseConfiguration _config;
    private readonly ILogger<FcmService> _logger;
    private readonly Lazy<FirebaseMessaging?> _messaging;

    public FcmService(IOptions<FirebaseConfiguration> options, ILogger<FcmService> logger)
    {
        _config = options.Value;
        _logger = logger;
        _messaging = new Lazy<FirebaseMessaging?>(Initialize);
    }

    private FirebaseMessaging? Initialize()
    {
        var credentialPath = _config.CredentialPath?.Trim();
        if (string.IsNullOrEmpty(credentialPath) || !File.Exists(credentialPath))
        {
            _logger.LogError(
                "Firebase credential file not found at '{CredentialPath}'. Push notifications disabled.",
                credentialPath);
            return null;
        }

        try
        {
            if (FirebaseApp.DefaultInstance == null)
            {
                FirebaseApp.Create(new AppOptions
                {
                    Credential = GoogleCredential.FromFile(credentialPath),
                    ProjectId = string.IsNullOrWhiteSpace(_config.ProjectId) ? null : _config.ProjectId
                });
            }

            return FirebaseMessaging.DefaultInstance;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Firebase Admin SDK. Push notifications disabled.");
            return null;
        }
    }

    public async Task<FcmResult> SendToDeviceAsync(
        string token,
        string title,
        string body,
        Dictionary<string, string> data,
        DomainNotificationPriority priority,
        int ttlHours)
    {
        var messaging = _messaging.Value;
        if (messaging == null)
        {
            return NotConfiguredResult();
        }

        try
        {
            var message = BuildMessage(token, title, body, data, priority, ttlHours);
            var response = await messaging.SendAsync(message);

            _logger.LogInformation("FCM message sent successfully. MessageId: {MessageId}", response);

            return new FcmResult
            {
                Success = true,
                MessageId = response,
                IsRetryable = false,
                IsInvalidToken = false
            };
        }
        catch (FirebaseMessagingException ex)
        {
            return HandleFirebaseException(ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error sending FCM message");
            return new FcmResult
            {
                Success = false,
                ErrorCode = "UNKNOWN_ERROR",
                ErrorMessage = ex.Message,
                IsRetryable = true,
                IsInvalidToken = false
            };
        }
    }

    public async Task<FcmMulticastResult> SendMulticastAsync(
        List<string> tokens,
        string title,
        string body,
        Dictionary<string, string> data,
        DomainNotificationPriority priority,
        int ttlHours,
        string? collapseKey = null)
    {
        var messaging = _messaging.Value;
        if (messaging == null)
        {
            _logger.LogWarning(
                "FCM not configured; skipping multicast to {TokenCount} token(s).", tokens.Count);

            // KHÔNG trả toàn bộ token vào InvalidTokens. Thiếu credential là lỗi cấu hình
            // của hệ thống, không phải bằng chứng token hỏng; coi là hỏng sẽ khiến
            // NotificationService vô hiệu hoá đúng những token đang tốt, và chỉ một lần
            // deploy thiếu credential là mất toàn bộ push của mọi người dùng.
            return new FcmMulticastResult
            {
                SuccessCount = 0,
                FailureCount = 0
            };
        }

        if (tokens.Count == 0)
        {
            return new FcmMulticastResult();
        }

        try
        {
            var message = new MulticastMessage
            {
                Tokens = tokens,
                Notification = new FirebaseAdmin.Messaging.Notification
                {
                    Title = title,
                    Body = body
                },
                Data = data,
                Android = new AndroidConfig
                {
                    Priority = priority == DomainNotificationPriority.High
                        ? Priority.High
                        : Priority.Normal,
                    TimeToLive = TimeSpan.FromHours(ttlHours),
                    Notification = new AndroidNotification
                    {
                        Sound = "default",
                        ChannelId = "default"
                    },
                    CollapseKey = collapseKey
                },
                Apns = new ApnsConfig
                {
                    Aps = new Aps
                    {
                        Sound = "default",
                        Badge = 1
                    },
                    Headers = new Dictionary<string, string>
                    {
                        {
                            "apns-expiration",
                            DateTimeOffset.UtcNow.AddHours(ttlHours).ToUnixTimeSeconds().ToString()
                        },
                        { "apns-priority", priority == DomainNotificationPriority.High ? "10" : "5" }
                    }
                },
                Webpush = new WebpushConfig
                {
                    Notification = new WebpushNotification
                    {
                        Title = title,
                        Body = body,
                        Icon = "/icon.png"
                    },
                    Headers = new Dictionary<string, string>
                    {
                        { "TTL", (ttlHours * 3600).ToString() }
                    }
                }
            };

            var response = await messaging.SendEachForMulticastAsync(message);

            var invalidTokens = new List<string>();
            var successfulTokens = new List<string>();
            var results = new List<FcmResult>();

            for (var i = 0; i < response.Responses.Count; i++)
            {
                var sendResponse = response.Responses[i];
                if (sendResponse.IsSuccess)
                {
                    successfulTokens.Add(tokens[i]);
                    results.Add(new FcmResult
                    {
                        Success = true,
                        MessageId = sendResponse.MessageId
                    });
                    continue;
                }

                var result = HandleFirebaseException(sendResponse.Exception as FirebaseMessagingException);
                results.Add(result);

                if (result.IsInvalidToken)
                {
                    invalidTokens.Add(tokens[i]);
                }
            }

            _logger.LogInformation(
                "FCM multicast sent. Success: {Success}, Failure: {Failure}",
                response.SuccessCount, response.FailureCount);

            return new FcmMulticastResult
            {
                SuccessCount = response.SuccessCount,
                FailureCount = response.FailureCount,
                Results = results,
                SuccessfulTokens = successfulTokens,
                InvalidTokens = invalidTokens
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending FCM multicast message");

            // Sự cố hạ tầng/GC, KHÔNG phải tín hiệu "token không hợp lệ". Trả danh sách rỗng để
            // không vô hiệu hoá token đang tốt; thông báo sẽ được thử lại theo chu kỳ.
            return new FcmMulticastResult
            {
                SuccessCount = 0,
                FailureCount = tokens.Count
            };
        }
    }

    public async Task<bool> ValidateTokenAsync(string token)
    {
        var messaging = _messaging.Value;
        if (messaging == null)
        {
            return false;
        }

        try
        {
            var message = new Message
            {
                Token = token,
                Data = new Dictionary<string, string> { { "test", "true" } }
            };

            await messaging.SendAsync(message, dryRun: true);
            return true;
        }
        catch (FirebaseMessagingException)
        {
            return false;
        }
    }

    public async Task SendNotificationAsync(
        string token,
        string title,
        string body,
        string? imageUrl = null,
        string? actionCode = null,
        Dictionary<string, string>? payload = null)
    {
        var data = payload != null
            ? new Dictionary<string, string>(payload)
            : new Dictionary<string, string>();

        if (!string.IsNullOrEmpty(actionCode))
        {
            data["actionCode"] = actionCode;
        }

        if (!string.IsNullOrEmpty(imageUrl))
        {
            data["imageUrl"] = imageUrl;
        }

        await SendToDeviceAsync(token, title, body, data, DomainNotificationPriority.Normal, 72);
    }

    public async Task<PushNotificationResult> SendAsync(
        List<string> tokens,
        string title,
        string body,
        IDictionary<string, string>? data = null,
        DomainNotificationPriority priority = DomainNotificationPriority.Normal,
        int ttlHours = 72,
        string? collapseKey = null)
    {
        var result = await SendMulticastAsync(
            tokens,
            title,
            body,
            data != null ? new Dictionary<string, string>(data) : new Dictionary<string, string>(),
            priority,
            ttlHours,
            collapseKey);

        return new PushNotificationResult
        {
            SuccessCount = result.SuccessCount,
            FailureCount = result.FailureCount,
            SuccessfulTokens = result.SuccessfulTokens,
            InvalidTokens = result.InvalidTokens
        };
    }

    private Message BuildMessage(
        string token,
        string title,
        string body,
        Dictionary<string, string> data,
        DomainNotificationPriority priority,
        int ttlHours)
    {
        var message = new Message
        {
            Token = token,
            Notification = new FirebaseAdmin.Messaging.Notification
            {
                Title = title,
                Body = body
            },
            Data = data,
            Android = new AndroidConfig
            {
                Priority = priority == DomainNotificationPriority.High
                    ? Priority.High
                    : Priority.Normal,
                TimeToLive = TimeSpan.FromHours(ttlHours),
                Notification = new AndroidNotification
                {
                    Title = title,
                    Body = body,
                    Sound = "default",
                    ChannelId = "default",
                    Priority = priority == DomainNotificationPriority.High
                        ? FirebaseAdmin.Messaging.NotificationPriority.MAX
                        : FirebaseAdmin.Messaging.NotificationPriority.DEFAULT
                }
            },
            Apns = new ApnsConfig
            {
                Aps = new Aps
                {
                    Alert = new ApsAlert
                    {
                        Title = title,
                        Body = body
                    },
                    Sound = "default",
                    Badge = 1
                },
                Headers = new Dictionary<string, string>
                {
                    {
                        "apns-expiration",
                        DateTimeOffset.UtcNow.AddHours(ttlHours).ToUnixTimeSeconds().ToString()
                    },
                    { "apns-priority", priority == DomainNotificationPriority.High ? "10" : "5" }
                }
            },
            Webpush = new WebpushConfig
            {
                Notification = new WebpushNotification
                {
                    Title = title,
                    Body = body,
                    Icon = "/icon.png",
                    Badge = "/badge.png"
                },
                Headers = new Dictionary<string, string>
                {
                    { "TTL", (ttlHours * 3600).ToString() },
                    { "Urgency", priority == DomainNotificationPriority.High ? "high" : "normal" }
                }
            }
        };

        if (data.TryGetValue("imageUrl", out var imageUrl) && !string.IsNullOrEmpty(imageUrl))
        {
            message.Notification.ImageUrl = imageUrl;
            if (message.Android.Notification != null)
            {
                message.Android.Notification.ImageUrl = imageUrl;
            }

            if (message.Webpush.Notification != null)
            {
                message.Webpush.Notification.Image = imageUrl;
            }
        }

        return message;
    }

    private FcmResult NotConfiguredResult()
    {
        _logger.LogWarning("FCM is not configured; skipping push send.");

        // IsInvalidToken PHẢI false: đây là lỗi cấu hình phía hệ thống, đánh dấu token là
        // hỏng sẽ khiến NotificationService vô hiệu hoá token đang hoạt động bình thường.
        return new FcmResult
        {
            Success = false,
            ErrorCode = "NOT_CONFIGURED",
            ErrorMessage = "Firebase credentials are not configured.",
            IsRetryable = false,
            IsInvalidToken = false
        };
    }

    private FcmResult HandleFirebaseException(FirebaseMessagingException? ex)
    {
        if (ex == null)
        {
            return new FcmResult
            {
                Success = false,
                ErrorCode = "UNKNOWN",
                ErrorMessage = "Unknown error",
                IsRetryable = true,
                IsInvalidToken = false
            };
        }

        var errorCode = ex.MessagingErrorCode.ToString();
        var isRetryable = IsRetryableError(ex.MessagingErrorCode);
        var isInvalidToken = IsInvalidTokenError(ex.MessagingErrorCode);

        _logger.LogWarning(
            "FCM error: {ErrorCode}, Message: {Message}, Retryable: {Retryable}, InvalidToken: {InvalidToken}",
            errorCode, ex.Message, isRetryable, isInvalidToken);

        return new FcmResult
        {
            Success = false,
            ErrorCode = errorCode,
            ErrorMessage = ex.Message,
            IsRetryable = isRetryable,
            IsInvalidToken = isInvalidToken
        };
    }

    private static bool IsRetryableError(MessagingErrorCode? errorCode)
        => errorCode is MessagingErrorCode.Unavailable
            or MessagingErrorCode.Internal
            or MessagingErrorCode.QuotaExceeded;

    /// <summary>
    /// Chỉ coi là "token chết" khi lỗi nói thẳng về token.
    ///
    /// <para><b>Vì sao không tính <c>InvalidArgument</c>.</b> Firebase trả mã này cho cả
    /// request hỏng (payload/giá trị không hợp lệ) lẫn token sai định dạng. Một lỗi ở tầng
    /// gọi sẽ khiến TOÀN BỘ token trong batch bị đánh dấu hỏng và bị vô hiệu hoá — đúng cái
    /// sự cố mà nhánh "chưa cấu hình" ở trên vừa gây ra, chỉ khác đường vào. Hai mã còn lại
    /// là kết luận riêng về từng token và đáng tin.</para>
    ///
    /// <para><c>Unavailable</c>/<c>Internal</c>/<c>QuotaExceeded</c> là lỗi tạm thời nên đã
    /// được loại khỏi danh sách này và đi vào <see cref="IsRetryableError"/>.</para>
    /// </summary>
    private static bool IsInvalidTokenError(MessagingErrorCode? errorCode)
        => errorCode is MessagingErrorCode.Unregistered
            or MessagingErrorCode.SenderIdMismatch;
}
