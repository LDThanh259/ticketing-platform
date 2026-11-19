using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using Ticketing.Identity.Infrastructure.Persistence.Auth;
using Xunit;

namespace Ticketing.Tests;

public sealed class AuthDbContextModelTests
{
    [Fact]
    public void AuthUser_UsesAuthSchemaAndCanonicalGuidKey()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(ApplicationUser))!;

        Assert.Equal("identity", entity.GetSchema());
        Assert.Equal("users", entity.GetTableName());
        Assert.Equal(typeof(Guid), entity.FindPrimaryKey()!.Properties.Single().ClrType);
    }

    [Fact]
    public void AuthUser_HasUniqueNormalizedEmailAndLegacySubject()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(ApplicationUser))!;

        var normalizedEmail = entity.GetIndexes().Single(i => i.GetDatabaseName() == "auth_users_normalized_email_uq");
        Assert.True(normalizedEmail.IsUnique);
        Assert.Equal("NormalizedEmail", normalizedEmail.Properties.Single().Name);

        var legacySubject = entity.GetIndexes().Single(i => i.GetDatabaseName() == "auth_users_legacy_keycloak_subject_uq");
        Assert.True(legacySubject.IsUnique);
        Assert.Equal(nameof(ApplicationUser.LegacyKeycloakSubject), legacySubject.Properties.Single().Name);
    }

    public static TheoryData<Type, string> OpenIddictStoreTables => new()
    {
        { typeof(OpenIddictEntityFrameworkCoreApplication<Guid>), "openiddict_applications" },
        { typeof(OpenIddictEntityFrameworkCoreAuthorization<Guid>), "openiddict_authorizations" },
        { typeof(OpenIddictEntityFrameworkCoreScope<Guid>), "openiddict_scopes" },
        { typeof(OpenIddictEntityFrameworkCoreToken<Guid>), "openiddict_tokens" }
    };

    [Theory]
    [MemberData(nameof(OpenIddictStoreTables))]
    public void OpenIddictStores_UseAuthSchema(Type type, string tableName)
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(type)!;

        Assert.Equal("auth", entity.GetSchema());
        Assert.Equal(tableName, entity.GetTableName());
    }

    /// <summary>Bảo vệ mapping EF mà OpenIddictTokenCleanupWorker (MIG-013) phụ thuộc.</summary>
    [Fact]
    public void OpenIddictTokenEntity_HasExpirationDateAndAuthorizationId()
    {
        using var db = CreateContext();
        var token = db.Model.FindEntityType(typeof(OpenIddictEntityFrameworkCoreToken<Guid>))!;

        var expiration = token.FindProperty("ExpirationDate");
        Assert.NotNull(expiration);
        Assert.Contains("timestamp", expiration!.GetColumnType());

        var authorizationId = token.FindProperty("AuthorizationId");
        Assert.NotNull(authorizationId);
        Assert.Equal(typeof(Guid?), authorizationId!.ClrType);
    }

    /// <summary>Authorization không có expiration (model EF) — cleanup dùng cột CreationDate + orphan token.</summary>
    [Fact]
    public void OpenIddictAuthorizationEntity_HasCreationDateOnly()
    {
        using var db = CreateContext();
        var authorization = db.Model.FindEntityType(typeof(OpenIddictEntityFrameworkCoreAuthorization<Guid>))!;

        Assert.NotNull(authorization.FindProperty("CreationDate"));
        Assert.Null(authorization.FindProperty("ExpirationDate"));
    }

    private static AuthDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseNpgsql("Host=localhost;Database=ticketing_test")
            .Options;

        return new AuthDbContext(options);
    }
}
