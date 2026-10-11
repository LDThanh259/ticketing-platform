using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Media.Api.Controllers;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Dtos;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Domain.Enums;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Options;
using Ticketing.Media.Tests.Fakes;
using Xunit;

namespace Ticketing.Media.Tests.Api;

/// <summary>
/// NEN_TANG-008 — lỗi từ controller phải là problem+json chuẩn (ContentResult),
/// KHÔNG được bọc NotFound(...)/Ok(...) khiến body thành JSON lồng (nested IActionResult).
/// </summary>
public sealed class ErrorResponseContractTests
{
    private readonly FakeMediaRepository _repository = new();
    private readonly FakeUploadSessionRepository _sessions = new();
    private readonly FakeCurrentUser _user = new();
    private readonly FakePublicCatalogEventReader _publicEvents = new();
    private readonly Guid _organizationId = Guid.NewGuid();

    private readonly MediaService _service;
    private readonly MediaController _media;
    private readonly LargeMediaUploadController _large;

    public ErrorResponseContractTests()
    {
        var protection = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        var signer = new LocalStorageUrlSigner(protection);
        var options = Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions
        {
            StorageProvider = "Local",
            Local = new() { RootPath = Path.Combine(Path.GetTempPath(), "media-err-" + Guid.NewGuid().ToString("N")) }
        });
        var storage = new LocalStorageProvider(options, signer);
        // Đường ghi của MediaService hỏi Identity trước mọi side effect; các test này
        // thiên về hợp đồng lỗi HTTP nên cấp sẵn quyền tải lên cho tổ chức của test.
        var permissions = new FakeOrgPermissionEvaluator();
        permissions.Granted.Add(MediaPermissions.UploadOrg);
        var service = new MediaService(
            storage,
            new ImageProcessingService(),
            _repository,
            _publicEvents,
            _sessions,
            _user,
            new FakeOutboxRepository(),
            new FakeRabbitMqPublisher(),
            options,
            NullLogger<MediaService>.Instance,
            permissions);
        _service = service;

        _media = new MediaController(service, storage, _user, NullLogger<MediaController>.Instance, _repository, signer, permissions)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext() }
        };
        _large = new LargeMediaUploadController(
            service, _sessions, _repository, storage, NullLogger<LargeMediaUploadController>.Instance)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext() }
        };
    }

    [Fact]
    public async Task Download_MissingAsset_ReturnsProblemJson_NotNestedBody()
    {
        var result = await _media.Download(Guid.NewGuid());

        var problem = AssertProblem(result, StatusCodes.Status404NotFound);
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.NotFound, problem.RootElement.GetProperty("code").GetInt32());
        Assert.True(problem.RootElement.TryGetProperty("correlationId", out _));
    }

    [Fact]
    public async Task Download_PublicCatalogImage_DoesNotRecheckOwnerAuthorization()
    {
        var eventId = Guid.NewGuid();
        _user.IsAuthenticated = true;
        _user.UserId = Guid.NewGuid();
        await using var image = new MemoryStream(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        var asset = await _service.CreateDirectUploadAsync(new DirectUploadCommand
        {
            OwnerModule = "Catalog",
            OrganizationId = _organizationId,
            OwnerEntityId = eventId,
            FileName = "banner.png",
            ContentType = "image/png",
            SizeBytes = image.Length,
            Content = image
        });
        _publicEvents.PublicEventIds.Add(eventId);
        _user.IsAuthenticated = false;
        _user.UserId = null;

        var result = await _media.Download(asset.Id);

        Assert.IsType<FileStreamResult>(result);
    }

    [Fact]
    public async Task UploadPart_MissingSession_ReturnsProblemJson_NotNestedBody()
    {
        var action = await _large.UploadPart(Guid.NewGuid(), 1);

        // Gọi thẳng action (không qua MVC pipeline) nên ContentResult bị bọc trong
        // ActionResult<T> qua implicit conversion — unwrap .Result để kiểm tra body.
        var problem = AssertProblem(action.Result!, StatusCodes.Status404NotFound);
        Assert.Equal(Ticketing.Core.Resources.BusinessErrorCodes.NotFound, problem.RootElement.GetProperty("code").GetInt32());
    }

    private static JsonDocument AssertProblem(object result, int status)
    {
        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal(status, content.StatusCode);
        Assert.Equal("application/problem+json", content.ContentType);
        Assert.NotNull(content.Content);

        // Chống regression "nested IActionResult": body không được là JSON của chính
        // ContentResult (sẽ chứa statusCode/contentType như property lồng).
        Assert.DoesNotContain("\"statusCode\":", content.Content);
        Assert.DoesNotContain("application/problem+json\"", content.Content);

        return JsonDocument.Parse(content.Content);
    }
}