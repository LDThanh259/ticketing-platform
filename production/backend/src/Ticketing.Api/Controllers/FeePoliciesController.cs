using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Application;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Infrastructure.Auth;
using Ticketing.Identity;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Api.Controllers;

public sealed record FeePolicyWriteRequest(
    DateTime EffectiveFrom,
    string? FeeType,
    decimal? PercentageRate,
    long? FixedPerOrderMinor,
    long? MinimumFeeMinor,
    long? MaximumFeeMinor,
    bool? VatEnabled,
    decimal? VatRate,
    string? RoundingMode,
    IReadOnlyList<string>? SupportedCurrencies,
    string? FeeBearer,
    IReadOnlyDictionary<string, bool>? RefundFeeRules,
    string? ChangeNote);

public sealed record FeePolicyDto(
    Guid Id,
    int Version,
    FeePolicyStatus Status,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    string? FeeType,
    decimal? PercentageRate,
    long? FixedPerOrderMinor,
    long? MinimumFeeMinor,
    long? MaximumFeeMinor,
    bool? VatEnabled,
    decimal? VatRate,
    string RoundingMode,
    IReadOnlyList<string> SupportedCurrencies,
    string? FeeBearer,
    IReadOnlyDictionary<string, bool> RefundFeeRules,
    Guid? CreatedBy,
    DateTime CreatedAt,
    Guid? PublishedBy,
    DateTime? PublishedAt,
    string? ChangeNote)
{
    public static FeePolicyDto From(FeePolicy p) => new(
        p.Id, p.Version, p.Status, p.EffectiveFrom, p.EffectiveTo, p.FeeType?.ToString(),
        p.PercentageRate, p.FixedPerOrderMinor, p.MinimumFeeMinor, p.MaximumFeeMinor,
        p.VatEnabled, p.VatRate, p.RoundingMode.ToString(), p.CurrencyCodes, p.FeeBearer?.ToString(),
        p.RefundFeeRules.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value),
        p.CreatedBy, p.CreatedAt, p.PublishedBy, p.PublishedAt, p.ChangeNote);
}

[ApiController]
[Route("api/admin/fee-policies")]
[Authorize(Policy = "RequirePermission")]
[RequirePermission("financial.fee-policies.manage.global")]
[Produces("application/json")]
public sealed class FeePoliciesController(
    BookingDbContext db,
    ICurrentUserContext currentUser,
    IAuditLogService audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FeePolicyDto>>> List(CancellationToken ct) =>
        Ok((await db.FeePolicies.AsNoTracking().OrderByDescending(p => p.Version).ToListAsync(ct))
            .Select(FeePolicyDto.From));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FeePolicyDto>> Get(Guid id, CancellationToken ct)
    {
        var policy = await db.FeePolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        return policy is null ? NotFound() : Ok(FeePolicyDto.From(policy));
    }

    [HttpGet("{firstId:guid}/compare/{secondId:guid}")]
    public async Task<IActionResult> Compare(Guid firstId, Guid secondId, CancellationToken ct)
    {
        var policies = await db.FeePolicies.AsNoTracking()
            .Where(p => p.Id == firstId || p.Id == secondId).ToListAsync(ct);
        var first = policies.SingleOrDefault(p => p.Id == firstId);
        var second = policies.SingleOrDefault(p => p.Id == secondId);
        if (first is null || second is null) return NotFound();
        var left = FeePolicyDto.From(first);
        var right = FeePolicyDto.From(second);
        var leftValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(left))!;
        var rightValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(right))!;
        var changed = leftValues.Keys.Union(rightValues.Keys)
            .Where(key => !leftValues.GetValueOrDefault(key).Equals(rightValues.GetValueOrDefault(key)))
            .ToDictionary(key => key, key => new { before = leftValues.GetValueOrDefault(key), after = rightValues.GetValueOrDefault(key) });
        return Ok(new { first = left, second = right, changedFields = changed });
    }

    [HttpPost]
    public async Task<ActionResult<FeePolicyDto>> CreateDraft(FeePolicyWriteRequest request, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        FeePolicy policy;
        try { policy = Map(request); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        policy.Id = Guid.NewGuid();
        policy.Version = (await db.FeePolicies.MaxAsync(p => (int?)p.Version, ct) ?? -1) + 1;
        policy.Status = FeePolicyStatus.Draft;
        policy.CreatedAt = now;
        policy.CreatedBy = currentUser.UserId;
        db.FeePolicies.Add(policy);
        await db.SaveChangesAsync(ct);
        await AuditAsync("fee_policy.draft_created", policy, ct);
        return CreatedAtAction(nameof(Get), new { id = policy.Id }, FeePolicyDto.From(policy));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FeePolicyDto>> EditDraft(Guid id, FeePolicyWriteRequest request, CancellationToken ct)
    {
        var policy = await db.FeePolicies.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (policy is null) return NotFound();
        if (policy.Status != FeePolicyStatus.Draft) return Conflict(new { error = "Published fee policies are immutable." });
        try { Copy(Map(request), policy); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        await db.SaveChangesAsync(ct);
        await AuditAsync("fee_policy.draft_updated", policy, ct);
        return Ok(FeePolicyDto.From(policy));
    }

    [HttpPost("{id:guid}/validate")]
    public async Task<IActionResult> Validate(Guid id, CancellationToken ct)
    {
        var policy = await db.FeePolicies.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (policy is null) return NotFound();
        var errors = FeePolicyRules.Validate(policy).ToList();
        var active = await db.FeePolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Status == FeePolicyStatus.Active, ct);
        if (active is not null && policy.EffectiveFrom < active.EffectiveFrom)
            errors.Add("EffectiveFrom cannot precede the currently active policy.");
        await AuditAsync("fee_policy.validated", policy, ct, new { valid = errors.Count == 0 });
        return Ok(new { valid = errors.Count == 0, errors });
    }

    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<FeePolicyDto>> Publish(Guid id, CancellationToken ct)
    {
        var policy = await db.FeePolicies.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (policy is null) return NotFound();
        if (policy.Status != FeePolicyStatus.Draft)
            return Conflict(new { error = "Only a draft fee policy can be published." });
        var errors = FeePolicyRules.Validate(policy).ToList();
        var now = DateTime.UtcNow;
        if (policy.EffectiveFrom > now) errors.Add("A policy cannot be published before its EffectiveFrom time.");
        if (errors.Count > 0) return UnprocessableEntity(new { errors });

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var current = await db.FeePolicies.SingleOrDefaultAsync(p => p.Status == FeePolicyStatus.Active, ct);
        if (current is not null)
        {
            if (policy.EffectiveFrom < current.EffectiveFrom)
                return Conflict(new { error = "EffectiveFrom cannot precede the currently active policy." });
            current.Status = FeePolicyStatus.Retired;
            current.EffectiveTo = policy.EffectiveFrom;
            await db.SaveChangesAsync(ct);
        }
        policy.Status = FeePolicyStatus.Active;
        policy.PublishedBy = currentUser.UserId;
        policy.PublishedAt = now;
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (transaction is not null) await transaction.RollbackAsync(ct);
            return Conflict(new { error = "Another active fee policy overlaps this publish operation." });
        }
        await AuditAsync("fee_policy.published", policy, ct, new { retiredPolicyId = current?.Id });
        return Ok(FeePolicyDto.From(policy));
    }

    private FeePolicy Map(FeePolicyWriteRequest request) => new()
    {
        EffectiveFrom = DateTime.SpecifyKind(request.EffectiveFrom, DateTimeKind.Utc),
        PercentageRate = request.PercentageRate,
        FixedPerOrderMinor = request.FixedPerOrderMinor,
        MinimumFeeMinor = request.MinimumFeeMinor,
        MaximumFeeMinor = request.MaximumFeeMinor,
        VatEnabled = request.VatEnabled,
        VatRate = request.VatRate,
        RoundingMode = ParseEnum<FeeRoundingMode>(request.RoundingMode, FeeRoundingMode.HalfUp),
        CurrencyCodesJson = JsonSerializer.Serialize((request.SupportedCurrencies ?? []).Select(c => c.Trim().ToUpperInvariant()).Distinct(StringComparer.OrdinalIgnoreCase)),
        FeeBearer = ParseOptionalEnum<FeeBearer>(request.FeeBearer),
        RefundFeeRulesJson = request.RefundFeeRules is null ? null : JsonSerializer.Serialize(request.RefundFeeRules),
        FeeType = ParseOptionalEnum<PlatformFeeType>(request.FeeType),
        ChangeNote = request.ChangeNote?.Trim()
    };

    private static T ParseEnum<T>(string? value, T fallback) where T : struct, Enum =>
        value is null ? fallback : ParseOptionalEnum<T>(value) ?? fallback;

    private static T? ParseOptionalEnum<T>(string? value) where T : struct, Enum
    {
        if (value is null) return null;
        if (!Enum.TryParse<T>(value, true, out var result) || !Enum.IsDefined(result))
            throw new InvalidOperationException($"Invalid {typeof(T).Name} value.");
        return result;
    }

    private static void Copy(FeePolicy source, FeePolicy target)
    {
        target.EffectiveFrom = source.EffectiveFrom;
        target.FeeType = source.FeeType;
        target.PercentageRate = source.PercentageRate;
        target.FixedPerOrderMinor = source.FixedPerOrderMinor;
        target.MinimumFeeMinor = source.MinimumFeeMinor;
        target.MaximumFeeMinor = source.MaximumFeeMinor;
        target.VatEnabled = source.VatEnabled;
        target.VatRate = source.VatRate;
        target.RoundingMode = source.RoundingMode;
        target.CurrencyCodesJson = source.CurrencyCodesJson;
        target.FeeBearer = source.FeeBearer;
        target.RefundFeeRulesJson = source.RefundFeeRulesJson;
        target.ChangeNote = source.ChangeNote;
    }

    private Task AuditAsync(string action, FeePolicy policy, CancellationToken ct, object? extra = null) =>
        audit.WriteAsync(new AuditLogEntry(Guid.NewGuid(), currentUser.UserId, action,
            "fee_policy", policy.Id.ToString("N"), JsonSerializer.Serialize(new { policy.Version, policy.Status, extra }),
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString(), DateTime.UtcNow), ct);
}
