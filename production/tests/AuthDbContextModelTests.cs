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

        Assert.Equal("auth", entity.GetSchema());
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

    private static AuthDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseNpgsql("Host=localhost;Database=ticketing_test")
            .Options;

        return new AuthDbContext(options);
    }
}
