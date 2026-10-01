using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ticketing.Admission.Api;
using Ticketing.Admission.Api;
using Ticketing.Admission.Application;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Hợp đồng HTTP của check-in (D12: route đúng hệt docs; D1: header và mã trạng thái).
///
/// <para>Test này dựng endpoint table thật từ <see cref="AdmissionEndpoints"/> và kiểm tra metadata,
/// không đụng PostgreSQL. Nó không thay thế test end-to-end: nó bảo vệ đúng thứ dễ hỏng nhất —
/// đường dẫn bị đổi lệch docs, endpoint quên yêu cầu xác thực, hay provisioning endpoint bị quên
/// gắn policy.</para>
/// </summary>
public sealed class AdmissionEndpointContractTests
{
    private static WebApplication BuildApp()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(
            "Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<CheckInService>(_ => null!);   // chỉ để route table dựng được
        builder.Services.AddSingleton<CheckInAssignmentStore>(_ => null!);
        // Handler suy luận tham số ngay lúc dựng endpoint: thiếu một dịch vụ là NỔ endpoint table,
        // chứ không phải chỉ một test đỏ.
        builder.Services.AddSingleton<global::Ticketing.Admission.Observability.CheckInMetrics>();
        builder.Services.AddSingleton<global::Ticketing.Infrastructure.Auditing.IAuditLogWriter>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Core.Abstractions.ICurrentUserContext>(
            new StubCurrentUser(Guid.NewGuid()));
        var app = builder.Build();
        app.MapAdmissionEndpoints();
        return app;
    }

    /// <summary>
    /// Endpoint table c?a ch�nh <c>MapAdmissionEndpoints</c>. �?c th?ng t? DataSources c?a app v�
    /// <c>EndpointDataSource</c> t? DI ch? du?c composite l?i sau khi app kh?i d?ng.
    /// </summary>
    private static RouteEndpoint[] All(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

    private static RouteEndpoint CheckInEndpoint(WebApplication app) =>
        All(app).Single(e => e.RoutePattern.RawText == "/api/admission/check-ins");

    [Fact]
    public async Task CheckInRoute_IsExactlyWhatDocsDeclare()
    {
        await using var app = BuildApp();
        var endpoint = CheckInEndpoint(app);

        // D12: không được tự tạo biến thể thứ hai (ví dụ /api/v1/admission/check-in).
        Assert.Equal("/api/admission/check-ins", endpoint.RoutePattern.RawText);
        Assert.Contains(
            endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods,
            m => m == HttpMethods.Post);
    }

    [Fact]
    public async Task CheckInRequiresAuthentication()
    {
        await using var app = BuildApp();
        var endpoint = CheckInEndpoint(app);

        var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        Assert.NotEmpty(authorize);
        Assert.Contains(authorize, a => a.Policy is null && a.AuthenticationSchemes is null);
    }

    [Fact]
    public async Task CheckInAppliesBothRateLimitBudgets()
    {
        await using var app = BuildApp();
        var endpoint = CheckInEndpoint(app);

        // Phải có CẢ HAI ngân sách (D13): bỏ bớt một cái là mất một lớp chặn mà không ai thấy.
        var policies = endpoint.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>()
            .Select(a => a.PolicyName)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                AdmissionRateLimitPolicies.CheckIn,
                AdmissionRateLimitPolicies.CheckInIp
            },
            policies);
    }

    [Fact]
    public async Task AssignmentEndpoints_RequirePrivilegedMfaAndStayUnderInternalPrefix()
    {
        await using var app = BuildApp();
        var all = All(app);
        var routes = all.Select(e => e.RoutePattern.RawText!)
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "/api/admission/check-ins",
                "/api/admission/internal/assignments",
                "/api/admission/internal/assignments/{assignmentId:guid}/revoke"
            },
            routes);

        // Provisioning = thao tác nâng quyền (Operations) ⇒ phải MFA + permission.
        foreach (var route in routes.Where(r => r.Contains("/internal/", StringComparison.Ordinal)))
        {
            var endpoint = all.Single(e => e.RoutePattern.RawText == route);
            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(authorize, a => a.Policy == "PrivilegedMfa");
        }
    }

    private sealed class StubCurrentUser(Guid userId) : global::Ticketing.Core.Abstractions.ICurrentUserContext
    {
        public Guid? UserId { get; } = userId;
        public string? UserEmail => null;
        public string? AuthStrength => "oidc";
        public bool IsAuthenticated => true;
        public IReadOnlyList<string> Roles => [];
        public IReadOnlyList<string> Permissions => [];
        public bool HasPermission(string permission) => false;
        public bool HasRole(string role) => false;
    }

    private sealed class HeaderAuthHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.NoResult());
    }
}