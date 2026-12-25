using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
        builder.Services.AddSingleton<ScanAttemptAuditService>(_ => null!);
        builder.Services.AddSingleton<CheckInAssignmentStore>(_ => null!);
        builder.Services.AddSingleton<StaffCheckInEligibility>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Admission.Application.GateStore>(_ => null!);
        builder.Services.AddSingleton<OfflineCheckInBundleService>(_ => null!);
        builder.Services.AddSingleton<OfflineCheckInSyncService>(_ => null!);
        // Handler suy luận tham số ngay lúc dựng endpoint: thiếu một dịch vụ là NỔ endpoint table,
        // chứ không phải chỉ một test đỏ.
        builder.Services.AddSingleton<global::Ticketing.Admission.Observability.CheckInMetrics>();
        builder.Services.AddSingleton<global::Ticketing.Infrastructure.Auditing.IAuditLogWriter>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Admission.Persistence.AdmissionDbContext>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Core.Abstractions.IOrgPermissionEvaluator>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Core.Contracts.IShowOrganizationResolver>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Core.Contracts.ICatalogShowScheduleReader>(_ => null!);
        builder.Services.AddSingleton<global::Ticketing.Core.Contracts.IOrganizationStaffDirectory>(_ => null!);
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

    private static RouteEndpoint OfflineSyncEndpoint(WebApplication app) =>
        All(app).Single(e => e.RoutePattern.RawText == "/api/admission/offline-check-ins/sync");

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
    public async Task CheckInUsesOneIdentityAwareRateLimitPolicy()
    {
        await using var app = BuildApp();
        var endpoint = CheckInEndpoint(app);

        // Một policy partition theo staff đã xác thực, hoặc IP khi chưa xác thực.
        var policies = endpoint.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>()
            .Select(a => a.PolicyName)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { AdmissionRateLimitPolicies.CheckIn }, policies);
    }

    [Fact]
    public async Task OfflineSyncUsesItsOwnAuthenticatedBatchRateLimitPolicy()
    {
        await using var app = BuildApp();
        var endpoint = OfflineSyncEndpoint(app);

        var policies = endpoint.Metadata.GetOrderedMetadata<EnableRateLimitingAttribute>()
            .Select(a => a.PolicyName)
            .ToArray();

        Assert.Equal(new[] { AdmissionRateLimitPolicies.OfflineSync }, policies);
        Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
    }

    [Fact]
    public async Task AssignmentAndGateEndpoints_RequirePrivilegedMfaAndStayUnderInternalPrefix()
    {
        await using var app = BuildApp();
        var all = All(app);

        // Liệt kê TẤT CẤ cặp (method, route): thêm một endpoint cổng mà quên cập nhật ở đây sẽ
        // làm test đỏ, tức không thể lặng lẽ mở thêm đường ghi vào dữ liệu soát vé.
        // Cùng một route có cả GET và POST là hai endpoint riêng (MapGet/MapPost), nên so cả
        // method chứ không chỉ chuỗi route — nếu không sẽ trông như route bị đăng ký hai lần.
        var routes = all
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
                .Select(method => $"{method} {e.RoutePattern.RawText}"))
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "GET /api/admission/internal/assignments",
                "GET /api/admission/internal/organizations/members",
                "GET /api/admission/internal/shows/{showId:guid}/gates",
                "GET /api/admission/my-check-in-scopes",
                "GET /api/admission/offline-check-in-bundles/{bundleId:guid}/ticket-changes",
                "POST /api/admission/check-ins",
                "POST /api/admission/internal/assignments",
                "POST /api/admission/internal/assignments/{assignmentId:guid}/revoke",
                "POST /api/admission/internal/gates/{gateId:guid}/activate",
                "POST /api/admission/internal/gates/{gateId:guid}/deactivate",
                "POST /api/admission/internal/shows/{showId:guid}/gates",
                "POST /api/admission/offline-check-in-bundles",
                "POST /api/admission/offline-check-ins/status",
                "POST /api/admission/offline-check-ins/sync"
            },
            routes);

        // Provisioning = thao tác nâng quyền (Operations) ⇒ phải MFA + permission.
        foreach (var endpoint in all.Where(e =>
                     e.RoutePattern.RawText!.Contains("/internal/", StringComparison.Ordinal)))
        {
            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(authorize, a => a.Policy == "PrivilegedMfa");
        }
    }

    [Fact]
    public async Task ThereIsNoEndpointThatDeletesAGate()
    {
        // Cổng đã có lịch sử check-in là dữ liệu đối soát. Cách ngừng dùng là vô hiệu hoá;
        // một route DELETE sau này sẽ xoá được dòng lịch sử theo gián tiếp, nên chặn ở đây.
        await using var app = BuildApp();

        Assert.DoesNotContain(All(app), e => e.Metadata.GetMetadata<HttpMethodMetadata>()?
            .HttpMethods.Any(m => m == HttpMethods.Delete) == true);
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
