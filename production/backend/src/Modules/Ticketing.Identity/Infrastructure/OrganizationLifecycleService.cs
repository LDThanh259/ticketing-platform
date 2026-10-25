using System.Text.RegularExpressions;
using Npgsql;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Identity.Infrastructure;

public interface IOrganizationLifecycleService
{
    Task<IReadOnlyList<OrganizationDto>> ListAsync(CancellationToken ct = default);
    Task<OrganizationDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<OrganizationDto> CreateAsync(CreateOrganizationRequest request, Guid actorId, CancellationToken ct = default);
    Task<OrganizationDto> RestoreOwnerAsync(Guid orgId, Guid ownerUserId, Guid actorId, CancellationToken ct = default);
    Task<OrganizationDto> UpdateAsync(Guid id, UpdateOrganizationRequest request, Guid actorId, CancellationToken ct = default);
    Task<OrganizationDto> DisableAsync(Guid id, int expectedVersion, Guid actorId, CancellationToken ct = default);
    Task<IReadOnlyList<OrganizationUserCandidateDto>> ListOwnerCandidatesAsync(CancellationToken ct = default);
}

internal static class OrganizationValidation
{
    private static readonly Regex Slug = new("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public static (string LegalName, string DisplayName, string? Slug) Validate(string legalName, string displayName, string? slug)
    {
        legalName = legalName?.Trim() ?? string.Empty; displayName = displayName?.Trim() ?? string.Empty;
        slug = string.IsNullOrWhiteSpace(slug) ? null : slug.Trim().ToLowerInvariant();
        if (legalName.Length == 0 || displayName.Length == 0) throw new ValidationException(BusinessErrorCodes.ValidationError, "LegalName and DisplayName are required.");
        if (slug is not null && (slug.Length > 100 || !Slug.IsMatch(slug))) throw new ValidationException(BusinessErrorCodes.ValidationError, "Slug must contain lowercase letters, numbers and single hyphens only.");
        return (legalName, displayName, slug);
    }
    public static int Version(int? expected, int? row) => expected ?? row ?? throw new ValidationException(BusinessErrorCodes.ValidationError, "ExpectedVersion or row_version is required.");
}

public sealed class InMemoryOrganizationLifecycleService : IOrganizationLifecycleService
{
    private readonly InMemoryRbacStore store;
    private readonly InMemoryUserStore users;
    private readonly IAuditLogService? _audit;

    public InMemoryOrganizationLifecycleService(InMemoryRbacStore store, InMemoryUserStore users, IAuditLogService? audit = null)
    {
        this.store = store;
        this.users = users;
        _audit = audit;
    }
    public Task<IReadOnlyList<OrganizationDto>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OrganizationDto>>(store.OrganizationDetails.Values.Concat(store.Organizations.Where(x => !store.OrganizationDetails.ContainsKey(x.Key)).Select(x => { var now = DateTime.UtcNow; return new OrganizationDto(x.Key, x.Value.DisplayName, x.Value.DisplayName, x.Value.Status, 1, x.Value.Slug, now, now); })).OrderBy(x => x.DisplayName).ToList());
    public Task<OrganizationDto> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult(Get(id));
    public Task<IReadOnlyList<OrganizationUserCandidateDto>> ListOwnerCandidatesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OrganizationUserCandidateDto>>(users.Users.Values.Where(x => x.Status == "active").Select(x => new OrganizationUserCandidateDto(x.Id, x.Email, x.DisplayName, x.Status)).OrderBy(x => x.DisplayName ?? x.Email).ToList());
    public Task<OrganizationDto> CreateAsync(CreateOrganizationRequest request, Guid actorId, CancellationToken ct = default)
    {
        var v = OrganizationValidation.Validate(request.LegalName, request.DisplayName, request.Slug);
        if (request.OwnerUserId is not { } ownerId)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "OwnerUserId is required.");
        lock (store)
        {
            var owner = users.Get(ownerId) ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
            if (owner.Status != "active")
                throw new ConflictException(BusinessErrorCodes.Conflict, "Organization owner must be an active user.");
            if (store.OrganizationDetails.Values.Any(x => v.Slug is not null && string.Equals(x.Slug, v.Slug, StringComparison.Ordinal))) throw new ConflictException(BusinessErrorCodes.Conflict, "Organization slug already exists.");
            var role = store.Roles.Values.FirstOrDefault(x => x.Name == "org_owner" && x.Scope == "organization")
                ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "org_owner role not found.");
            var now = DateTime.UtcNow; var id = Guid.NewGuid(); var dto = new OrganizationDto(id, v.LegalName, v.DisplayName, "active", 1, v.Slug, now, now); store.OrganizationDetails[id] = dto; store.Organizations[id] = (v.DisplayName, v.Slug, "active");
            store.OrgMembers.TryAdd((id, ownerId), new InMemoryRbacStore.OrganizationMemberRow(Guid.NewGuid(), id, ownerId, "active", now, now, 1));
            store.UserRolesByUser.GetOrAdd(ownerId, _ => new()).TryAdd((role.Id, id), new InMemoryRbacStore.UserRoleRow(Guid.NewGuid(), ownerId, role.Id, id, actorId, now));
            return Task.FromResult(dto);
        }
    }

    public async Task<OrganizationDto> RestoreOwnerAsync(Guid orgId, Guid ownerUserId, Guid actorId, CancellationToken ct = default)
    {
        OrganizationDto organization;
        lock (store)
        {
            organization = Get(orgId);
            var owner = users.Get(ownerUserId) ?? throw new NotFoundException(BusinessErrorCodes.UserNotFound);
            if (owner.Status != "active") throw new ConflictException(BusinessErrorCodes.Conflict, "Organization owner must be an active user.");
            if (OrganizationOwnerGuard.HasActiveOwner(store, orgId, users: users))
                throw new ConflictException(BusinessErrorCodes.Conflict, "Organization already has an active owner.");
            var role = store.Roles.Values.FirstOrDefault(x => x.Name == "org_owner" && x.Scope == "organization")
                ?? throw new NotFoundException(BusinessErrorCodes.NotFound, "org_owner role not found.");
            var key = (orgId, ownerUserId);
            var now = DateTime.UtcNow;
            if (store.OrgMembers.TryGetValue(key, out var current))
                store.OrgMembers[key] = current with { Status = "active", UpdatedAt = now, RowVersion = current.RowVersion + 1 };
            else
                store.OrgMembers[key] = new InMemoryRbacStore.OrganizationMemberRow(Guid.NewGuid(), orgId, ownerUserId, "active", now, now, 1);
            store.UserRolesByUser.GetOrAdd(ownerUserId, _ => new()).TryAdd(
                (role.Id, orgId), new InMemoryRbacStore.UserRoleRow(Guid.NewGuid(), ownerUserId, role.Id, orgId, actorId, now));
        }
        if (_audit is not null)
            await _audit.WriteAsync(OrganizationOwnerGuard.OwnerRestoredAudit(actorId, orgId, ownerUserId), ct);
        return organization;
    }
    public Task<OrganizationDto> UpdateAsync(Guid id, UpdateOrganizationRequest request, Guid actorId, CancellationToken ct = default)
    {
        var v = OrganizationValidation.Validate(request.LegalName, request.DisplayName, request.Slug); var version = OrganizationValidation.Version(request.ExpectedVersion, request.RowVersion); lock (store)
        { var current = Get(id); if (current.Version != version) throw new ConflictException(BusinessErrorCodes.Conflict, "Organization was modified by another request."); if (store.OrganizationDetails.Values.Any(x => x.Id != id && v.Slug is not null && string.Equals(x.Slug, v.Slug, StringComparison.Ordinal))) throw new ConflictException(BusinessErrorCodes.Conflict, "Organization slug already exists."); var updated = current with { LegalName = v.LegalName, DisplayName = v.DisplayName, Slug = v.Slug, Version = version + 1, UpdatedAt = DateTime.UtcNow }; store.OrganizationDetails[id] = updated; store.Organizations[id] = (v.DisplayName, v.Slug, current.Status); return Task.FromResult(updated); }
    }
    public Task<OrganizationDto> DisableAsync(Guid id, int expectedVersion, Guid actorId, CancellationToken ct = default)
    { lock (store) { var current = Get(id); if (current.Version != expectedVersion) throw new ConflictException(BusinessErrorCodes.Conflict, "Organization was modified by another request."); OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwner(store, id, users: users); var updated = current with { Status = "disabled", Version = current.Version + 1, UpdatedAt = DateTime.UtcNow }; store.OrganizationDetails[id] = updated; store.Organizations[id] = (updated.DisplayName, updated.Slug, updated.Status); return Task.FromResult(updated); } }
    private OrganizationDto Get(Guid id) => store.OrganizationDetails.TryGetValue(id, out var value) ? value : throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found.");
}

public sealed class PostgresOrganizationLifecycleService(IConfiguration configuration, IAuditLogService audit) : IOrganizationLifecycleService
{
    private const string Select = "SELECT id,legal_name,display_name,status,version,slug,created_at,updated_at FROM organizations";
    public async Task<IReadOnlyList<OrganizationDto>> ListAsync(CancellationToken ct = default) { await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct); await using var cmd = new NpgsqlCommand(Select + " ORDER BY display_name", c); return await ReadMany(cmd, ct); }
    public async Task<OrganizationDto> GetAsync(Guid id, CancellationToken ct = default) { await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct); await using var cmd = new NpgsqlCommand(Select + " WHERE id=@id", c); cmd.Parameters.AddWithValue("id", id); await using var r = await cmd.ExecuteReaderAsync(ct); if (!await r.ReadAsync(ct)) throw new NotFoundException(BusinessErrorCodes.NotFound, "Organization not found."); return Read(r); }
    public async Task<IReadOnlyList<OrganizationUserCandidateDto>> ListOwnerCandidatesAsync(CancellationToken ct = default) { await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct); await using var cmd = new NpgsqlCommand("SELECT id,email,display_name,status FROM users WHERE status='active' ORDER BY display_name,email", c); var result = new List<OrganizationUserCandidateDto>(); await using var r = await cmd.ExecuteReaderAsync(ct); while (await r.ReadAsync(ct)) result.Add(new(r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3))); return result; }
    public async Task<OrganizationDto> CreateAsync(CreateOrganizationRequest request, Guid actorId, CancellationToken ct = default)
    {
        var v = OrganizationValidation.Validate(request.LegalName, request.DisplayName, request.Slug);
        if (request.OwnerUserId is not { } ownerId)
            throw new ValidationException(BusinessErrorCodes.ValidationError, "OwnerUserId is required.");

        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await OrganizationOwnerGuard.EnsureActiveUserAsync(c, tx, ownerId, ct);
        var id = Guid.NewGuid();
        try
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO organizations(id,legal_name,display_name,status,version,slug,created_at,updated_at) VALUES(@id,@legal,@display,'active',1,@slug,now(),now()) RETURNING id,legal_name,display_name,status,version,slug,created_at,updated_at",
                c, tx);
            Add(cmd, id, v);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var organization = Read(reader);
            await reader.CloseAsync();

            await using var member = new NpgsqlCommand(
                "INSERT INTO organization_members(id,org_id,user_id,status,joined_at,updated_at,row_version) VALUES(@id,@org,@user,'active',now(),now(),1)", c, tx);
            member.Parameters.AddWithValue("id", Guid.NewGuid());
            member.Parameters.AddWithValue("org", id);
            member.Parameters.AddWithValue("user", ownerId);
            await member.ExecuteNonQueryAsync(ct);

            await using var role = new NpgsqlCommand(
                "INSERT INTO user_roles(id,user_id,role_id,org_id,assigned_by,assigned_at,row_version) SELECT @id,@user,id,@org,@actor,now(),1 FROM roles WHERE name='org_owner' AND scope='organization'",
                c, tx);
            role.Parameters.AddWithValue("id", Guid.NewGuid());
            role.Parameters.AddWithValue("user", ownerId);
            role.Parameters.AddWithValue("org", id);
            role.Parameters.AddWithValue("actor", actorId);
            if (await role.ExecuteNonQueryAsync(ct) != 1)
                throw new NotFoundException(BusinessErrorCodes.NotFound, "org_owner role not found.");

            await tx.CommitAsync(ct);
            return organization;
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            throw new ConflictException(BusinessErrorCodes.Conflict, "Organization slug already exists.");
        }
    }

    public async Task<OrganizationDto> RestoreOwnerAsync(Guid orgId, Guid ownerUserId, Guid actorId, CancellationToken ct = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await OrganizationOwnerGuard.EnsureActiveUserAsync(c, tx, ownerUserId, ct);
        await OrganizationOwnerGuard.LockOrganizationAsync(c, tx, orgId, ct);
        if (await OrganizationOwnerGuard.HasActiveOwnerAsync(c, tx, orgId, null, ct))
            throw new ConflictException(BusinessErrorCodes.Conflict, "Organization already has an active owner.");

        Guid roleId;
        await using (var roleLookup = new NpgsqlCommand(
            "SELECT id FROM roles WHERE name='org_owner' AND scope='organization' LIMIT 1;", c, tx))
        {
            var value = await roleLookup.ExecuteScalarAsync(ct);
            roleId = value is Guid id ? id : throw new NotFoundException(BusinessErrorCodes.NotFound, "org_owner role not found.");
        }

        await using (var member = new NpgsqlCommand(
            "INSERT INTO organization_members(id,org_id,user_id,status,joined_at,updated_at,row_version) VALUES(@id,@org,@user,'active',now(),now(),1) ON CONFLICT(org_id,user_id) DO UPDATE SET status='active',updated_at=now(),row_version=organization_members.row_version+1;",
            c, tx))
        {
            member.Parameters.AddWithValue("id", Guid.NewGuid());
            member.Parameters.AddWithValue("org", orgId);
            member.Parameters.AddWithValue("user", ownerUserId);
            await member.ExecuteNonQueryAsync(ct);
        }

        await using (var assignment = new NpgsqlCommand(
            "INSERT INTO user_roles(id,user_id,role_id,org_id,assigned_by,assigned_at,row_version) VALUES(@id,@user,@role,@org,@actor,now(),1) ON CONFLICT DO NOTHING;",
            c, tx))
        {
            assignment.Parameters.AddWithValue("id", Guid.NewGuid());
            assignment.Parameters.AddWithValue("user", ownerUserId);
            assignment.Parameters.AddWithValue("role", roleId);
            assignment.Parameters.AddWithValue("org", orgId);
            assignment.Parameters.AddWithValue("actor", actorId);
            await assignment.ExecuteNonQueryAsync(ct);
        }

        await audit.WriteInTransactionAsync(OrganizationOwnerGuard.OwnerRestoredAudit(actorId, orgId, ownerUserId), c, tx, ct);
        await tx.CommitAsync(ct);
        return await GetAsync(orgId, ct);
    }
    public async Task<OrganizationDto> UpdateAsync(Guid id, UpdateOrganizationRequest request, Guid actorId, CancellationToken ct = default) { var v = OrganizationValidation.Validate(request.LegalName, request.DisplayName, request.Slug); var version = OrganizationValidation.Version(request.ExpectedVersion, request.RowVersion); await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct); await using var cmd = new NpgsqlCommand("UPDATE organizations SET legal_name=@legal,display_name=@display,slug=@slug,version=version+1,updated_at=now() WHERE id=@id AND version=@version RETURNING id,legal_name,display_name,status,version,slug,created_at,updated_at", c); cmd.Parameters.AddWithValue("id", id); cmd.Parameters.AddWithValue("version", version); Add(cmd, id, v, false); try { await using var r = await cmd.ExecuteReaderAsync(ct); if (await r.ReadAsync(ct)) return Read(r); } catch (PostgresException ex) when (ex.SqlState == "23505") { throw new ConflictException(BusinessErrorCodes.Conflict, "Organization slug already exists."); } _ = await GetAsync(id, ct); throw new ConflictException(BusinessErrorCodes.Conflict, "Organization was modified by another request."); }
    public async Task<OrganizationDto> DisableAsync(Guid id, int expectedVersion, Guid actorId, CancellationToken ct = default)
    {
        await using var c = await PostgresConnectionFactory.OpenAsync(configuration, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await OrganizationOwnerGuard.LockOrganizationAsync(c, tx, id, ct);
        await OrganizationOwnerGuard.EnsureOrganizationKeepsActiveOwnerAsync(c, tx, id, null, ct);
        await using var cmd = new NpgsqlCommand(
            "UPDATE organizations SET status='disabled',version=version+1,updated_at=now() WHERE id=@id AND version=@version RETURNING id,legal_name,display_name,status,version,slug,created_at,updated_at",
            c, tx);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("version", expectedVersion);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new ConflictException(BusinessErrorCodes.Conflict, "Organization was modified by another request.");
        var organization = Read(reader);
        await reader.CloseAsync();
        await tx.CommitAsync(ct);
        return organization;
    }
    private static void Add(NpgsqlCommand c, Guid id, (string LegalName, string DisplayName, string? Slug) v, bool includeId = true) { if (includeId) c.Parameters.AddWithValue("id", id); c.Parameters.AddWithValue("legal", v.LegalName); c.Parameters.AddWithValue("display", v.DisplayName); c.Parameters.AddWithValue("slug", (object?)v.Slug ?? DBNull.Value); }
    private static async Task<List<OrganizationDto>> ReadMany(NpgsqlCommand cmd, CancellationToken ct) { var result = new List<OrganizationDto>(); await using var r = await cmd.ExecuteReaderAsync(ct); while (await r.ReadAsync(ct)) result.Add(Read(r)); return result; }
    private static OrganizationDto Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.IsDBNull(5) ? null : r.GetString(5), RbacGuard.Utc(r.GetDateTime(6)), RbacGuard.Utc(r.GetDateTime(7)));
}
