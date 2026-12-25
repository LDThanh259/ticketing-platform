using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Services;

/// <summary>
/// Ảnh nền sơ đồ suất diễn (MapDefinition gắn với địa điểm) tải bởi nhân sự sự kiện không có quyền
/// tải lên cấp tổ chức: cần sự kiện đang sửa, có event.maps.edit và event.media.upload, đúng địa
/// điểm của sự kiện, trong tổ chức đang gửi.
/// </summary>
public sealed class MapBackgroundUploadTests
{
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _eventId = Guid.NewGuid();
    private readonly Guid _venueId = Guid.NewGuid();
    private readonly FakeCurrentUser _user = new() { UserId = Guid.NewGuid() };
    private readonly HttpAccessor _http = new();

    private MediaService Service(string[] permissions, bool flagOn = true)
    {
        _http.HttpContext = new DefaultHttpContext();
        _http.HttpContext.Request.Headers["X-Organization-Id"] = _organizationId.ToString();
        var access = new StubAccess(new EventAccessDto(_eventId, _organizationId, "Sự kiện", ["staff"], ["event_manager"],
            permissions, Guid.NewGuid(), "internal", null, false), _venueId);
        return new MediaService(
            new FakeStorageProvider(), new ImageProcessingService(), new FakeMediaRepository(), new FakePublicCatalogEventReader(),
            new FakeUploadSessionRepository(), _user, new FakeOutboxRepository(), new FakeRabbitMqPublisher(),
            Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { StorageProvider = "Local" }),
            NullLogger<MediaService>.Instance, new FakeOrgPermissionEvaluator(), _http, new FakeMediaReferenceReader(),
            access, new Flags(flagOn));
    }

    private Task UploadAsync(MediaService service, Guid? venueId, Guid? contextEventId)
    {
        var png = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        return service.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "MapDefinition", OwnerEntityId = venueId, ContextEventId = contextEventId,
            OrganizationId = _organizationId, FileName = "map.png", ContentType = "image/png",
            SizeBytes = png.Length, Content = png
        });
    }

    private static readonly string[] MapEditor = [EventPermissions.Read, EventPermissions.MapsEdit, EventPermissions.MediaUpload];

    [Fact]
    public async Task EventMapEditor_CanUploadBackgroundForTheEventVenue() =>
        await UploadAsync(Service(MapEditor), _venueId, _eventId);

    [Fact]
    public async Task Denied_WithoutEventContext_OtherVenue_MissingPermission_OrFlagOff()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadAsync(Service(MapEditor), _venueId, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadAsync(Service(MapEditor), Guid.NewGuid(), _eventId));
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadAsync(
            Service([EventPermissions.Read, EventPermissions.MapsEdit]), _venueId, _eventId));
        await Assert.ThrowsAsync<ForbiddenException>(() => UploadAsync(Service(MapEditor, flagOn: false), _venueId, _eventId));
    }

    private sealed class HttpAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class Flags(bool on) : IFeatureFlags
    {
        public bool IsEnabled(string feature) => on;
    }

    private sealed class StubAccess(EventAccessDto access, Guid venueId) : IEventAccessEvaluator
    {
        public Task<EventAccessDto?> GetAccessAsync(Guid userId, Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(eventId == access.EventId ? access : null);

        public Task<bool> CanAsync(Guid userId, Guid eventId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult(eventId == access.EventId && access.Has(eventPermission));

        public Task<Guid?> GetVenueIdAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Guid?>(eventId == access.EventId ? venueId : null);

        public Task<IReadOnlyCollection<Guid>> AccessibleEventIdsAsync(
            Guid userId, Guid? organizationId, string eventPermission, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<Guid>>(access.Has(eventPermission) ? [access.EventId] : []);
    }
}
