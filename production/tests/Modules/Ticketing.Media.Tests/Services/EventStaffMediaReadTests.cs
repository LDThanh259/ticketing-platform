using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Services;

/// <summary>
/// Ảnh chưa công khai của sự kiện (bản nháp) đọc được bởi nhân sự có <c>event.read</c> trên sự
/// kiện đó trong tổ chức đang gửi, kể cả ảnh cũ hoặc ảnh seed chưa ghi tổ chức tải lên.
/// </summary>
public sealed class EventStaffMediaReadTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _eventId = Guid.NewGuid();
    private readonly FakeCurrentUser _user = new() { UserId = Guid.NewGuid(), IsAuthenticated = true };
    private readonly HttpAccessor _http = new();
    private readonly FakeMediaRepository _repository = new();
    private readonly FakeStorageProvider _storage = new();

    private MediaService Service(string[] permissions, Guid? eventOrganizationId = null, bool flagOn = true)
    {
        _http.HttpContext = new DefaultHttpContext();
        _http.HttpContext.Request.Headers["X-Organization-Id"] = _organizationId.ToString();
        var access = new EventAccessDto(_eventId, eventOrganizationId ?? _organizationId, "Sự kiện", ["event_member"],
            ["event_manager"], permissions, Guid.NewGuid(), "internal", null, false);
        return new MediaService(
            _storage, new ImageProcessingService(), _repository, new FakePublicCatalogEventReader(),
            new FakeUploadSessionRepository(), _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(),
            Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { StorageProvider = "Local" }),
            NullLogger<MediaService>.Instance, new FakeOrgPermissionEvaluator(), _http, new FakeMediaReferenceReader(),
            new StubAccess(access), new Flags(flagOn));
    }

    private MediaAsset Seed(Guid? createdOrganizationId, string ownerModule = "Catalog")
    {
        var asset = MediaAsset.New(ownerModule, _eventId, "banner.png", "image/png", 3, MediaKind.Image, "Local",
            $"catalog/{Guid.NewGuid():N}.png", createdBy: null, createdOrganizationId: createdOrganizationId);
        asset.MarkUploaded(null);
        asset.MarkReady();
        _repository.Assets[asset.Id] = asset;
        _storage.Objects[asset.StorageKey] = [1, 2, 3];
        return asset;
    }

    private static readonly string[] Reader = [EventPermissions.Read];

    [Fact]
    public async Task EventReader_OpensDraftEventImage_UploadedInTheOrganization()
    {
        var asset = Seed(_organizationId);
        await using var stream = await Service(Reader).OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task EventReader_OpensLegacyImage_WithoutUploadOrganization()
    {
        var asset = Seed(createdOrganizationId: null);
        await using var stream = await Service(Reader).OpenAssetStreamAsync(asset.Id);
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task Denied_ForOtherOrganizationUpload_OtherOrganizationEvent_MissingRead_OrFlagOff()
    {
        var foreign = Seed(Guid.NewGuid());
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(Reader).OpenAssetStreamAsync(foreign.Id));

        var legacy = Seed(createdOrganizationId: null);
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(Reader, eventOrganizationId: Guid.NewGuid()).OpenAssetStreamAsync(legacy.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => Service([EventPermissions.ScannerEligible]).OpenAssetStreamAsync(legacy.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(Reader, flagOn: false).OpenAssetStreamAsync(legacy.Id));
    }

    [Fact]
    public async Task MissingStoredObject_ReturnsNull_InsteadOfThrowing()
    {
        var asset = Seed(_organizationId);
        _storage.Objects.Remove(asset.StorageKey);
        Assert.Null(await Service(Reader).OpenAssetStreamAsync(asset.Id));
    }

    [Fact]
    public async Task MapBackground_WithoutUploadOrganization_IsNotReadThroughEventStaff()
    {
        var asset = Seed(createdOrganizationId: null, ownerModule: "MapDefinition");
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service([EventPermissions.Read, EventPermissions.MapsEdit]).OpenAssetStreamAsync(asset.Id));
    }

    private sealed class HttpAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class Flags(bool on) : IFeatureFlags
    {
        public bool IsEnabled(string feature) => on;
    }

    private sealed class StubAccess(EventAccessDto access) : IEventAccessEvaluator
    {
        public Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(eventId == access.EventId ? access : null);

        public Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult(eventId == access.EventId && access.Has(eventPermission));

        public Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
            Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Guid>>(access.Has(eventPermission) ? [access.EventId] : []);
    }
}
