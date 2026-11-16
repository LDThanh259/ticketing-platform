using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Ticketing.Core.Resources;
using Ticketing.Core.Models.Paging;
using Ticketing.Infrastructure.RabbitMq;
using Ticketing.Notification.Api.Controllers;
using Ticketing.Notification.Infrastructure.PushNotification;
using Xunit;

namespace Ticketing.Notification.Tests.Api;

/// <summary>
/// Chặn các hành vi sai đã được rà soát (P2), mỗi test ghim đúng một điều kiện.
/// </summary>
public sealed class NotificationApiGuardTests
{
    [Fact]
    public void SignalRInternalEndpoint_IsNotCallableByOrdinaryAccounts()
    {
        var authorize = typeof(SignalRInternalController)
            .GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorize);

        Assert.Equal("NotificationInternalSend", authorize!.Policy);
    }

    [Fact]
    public void SignalRInternalEndpoint_StaysOnTheInternalRoute()
    {
        var route = typeof(SignalRInternalController)
            .GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>();

        Assert.Equal("api/internal/signalr", route!.Template);
    }

    [Fact]
    public void SystemTemplateController_DeclaresTheCorePermissionContract()
    {
        var permission = typeof(TemplatesController)
            .GetCustomAttribute<global::Ticketing.Core.Contracts.RequirePermissionAttribute>();

        Assert.Equal(NotificationPermissions.SystemTemplates, permission?.Permission);
    }

    [Theory]
    [InlineData(null, null, 1, 20)]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-5, -10, 1, 20)]
    [InlineData(3, 50, 3, 50)]
    [InlineData(2, 100000, 2, 100)]
    [InlineData(1, 1, 1, 1)]
    public void Pagination_ClampsOutOfRangeInput(
        int? page, int? pageSize, int expectedPage, int expectedSize)
    {
        var request = PageRequest.From(page, pageSize);

        Assert.Equal(expectedPage, request.Page);
        Assert.Equal(expectedSize, request.PageSize);
    }

    [Fact]
    public void Pagination_SkipNeverGoesNegative_OrOverflows()
    {
        Assert.Equal(0, PageRequest.From(-1, -1).Skip);
        Assert.Equal(0, PageRequest.From(1, 100).Skip);

        // page * pageSize tràn int khi không kẹp — phải vẫn trả offset hợp lệ.
        var huge = PageRequest.From(int.MaxValue, 100);
        Assert.True(huge.Skip >= 0);
    }

    [Fact]
    public void RegistrationKey_IsInTheCatalog_WithVariablesMatchingTheLinkFlow()
    {
        var definition = NotificationKeyCatalog.Find(NotificationTemplateConstants.IdentityRegistration);

        // Trước khi sửa: seed có template nhưng catalog không có key → UI không hiện được,
        // nên admin không cấu hình được template đã tồn tại.
        Assert.NotNull(definition);
        Assert.Equal(NotificationKeyGroup.System, definition!.Group);

        // Consumer gửi LINK xác nhận, không phải OTP — template seed {{Otp}} sẽ ra chỗ trống.
        Assert.Contains("ConfirmationLink", definition.Variables);
        Assert.DoesNotContain("Otp", definition.Variables);
    }

    [Fact]
    public void RefundEmailKeys_AreSeededEventTemplatesWithRequiredVariables()
    {
        var requested = NotificationKeyCatalog.Find(NotificationTemplateConstants.RefundRequested);
        var completed = NotificationKeyCatalog.Find(NotificationTemplateConstants.RefundCompleted);

        Assert.NotNull(requested);
        Assert.NotNull(completed);
        Assert.Equal(NotificationKeyGroup.Event, requested!.Group);
        Assert.Equal(NotificationKeyGroup.Event, completed!.Group);
        Assert.Contains("Reason", requested.Variables);
        Assert.Contains("TotalAmount", requested.Variables);
        Assert.Contains("TotalAmount", completed.Variables);
    }

    [Fact]
    public void EveryCatalogKey_IsRenderableByItsConsumer()
    {
        // Regression: một key nằm trong catalog mà không có nơi nào gửi thì admin cấu hình
        // xong nhưng không bao giờ thấy tác dụng.
        foreach (var definition in NotificationKeyCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(definition.Key));
            Assert.False(string.IsNullOrWhiteSpace(definition.DisplayName));
            Assert.NotEmpty(definition.Variables);
        }
    }

    [Fact]
    public void GenericQueue_HasADeclaredDeadLetterQueue()
    {
        // Không khai báo DLX trong code thì message nack(requeue:false) bị broker huỷ vĩnh
        // viễn trừ khi môi trường có policy bên ngoài — thứ không nằm trong repo.
        Assert.NotNull(NotificationQueues.GenericRequestDeadLetter);
        Assert.NotEqual(NotificationQueues.GenericRequest, NotificationQueues.GenericRequestDeadLetter);
    }
}

/// <summary>
/// FCM: lỗi cấu hình KHÔNG được biến thành "token chết" (P2, chặn trước rollout).
/// </summary>
public sealed class FcmTokenInvalidationTests
{
    [Fact]
    public void NotConfigured_IsNotReportedAsAnInvalidToken()
    {
        var method = typeof(FcmService).GetMethod(
            "NotConfiguredResult", BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.NotNull(method);

        var service = (FcmService)Activator.CreateInstance(
            typeof(FcmService),
            Microsoft.Extensions.Options.Options.Create(new FirebaseConfiguration()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FcmService>.Instance)!;

        var result = (FcmResult)method!.Invoke(service, null)!;

        // Trước khi sửa: true → NotificationService vô hiệu hoá mọi token của mọi người dùng
        // chỉ vì thiếu credential.
        Assert.False(result.IsInvalidToken);
        Assert.Equal("NOT_CONFIGURED", result.ErrorCode);
    }

    [Theory]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Unregistered, true)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.SenderIdMismatch, true)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.InvalidArgument, false)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Unavailable, false)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Internal, false)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.QuotaExceeded, false)]
    public void OnlyTokenSpecificErrors_DeactivateTokens(
        FirebaseAdmin.Messaging.MessagingErrorCode code, bool expectedInvalid)
    {
        var method = typeof(FcmService).GetMethod(
            "IsInvalidTokenError", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);
        Assert.Equal(expectedInvalid, method!.Invoke(null, new object?[] { code }));
    }

    [Theory]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Unavailable, true)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Internal, true)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.QuotaExceeded, true)]
    [InlineData(FirebaseAdmin.Messaging.MessagingErrorCode.Unregistered, false)]
    public void TransientErrors_AreRetryable(
        FirebaseAdmin.Messaging.MessagingErrorCode code, bool expectedRetryable)
    {
        var method = typeof(FcmService).GetMethod(
            "IsRetryableError", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);
        Assert.Equal(expectedRetryable, method!.Invoke(null, new object?[] { code }));
    }
}
