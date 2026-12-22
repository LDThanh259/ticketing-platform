using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Identity.Infrastructure;
using Ticketing.Infrastructure.Auth;
using Ticketing.Media.Infrastructure.Persistence;

namespace Ticketing.Api;

// Keep the authenticated principal intact. Only the authorized import endpoints
// use the owner's organization permissions and ownership for created resources.
public sealed class TicketboxImportMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http)
    {
        if (!http.Request.Headers.TryGetValue("X-Ticketbox-Owner-Id", out var header))
        {
            await next(http);
            return;
        }

        var services = http.RequestServices;
        var admin = services.GetRequiredService<ICurrentUserContext>();
        var ct = http.RequestAborted;
        if (!admin.IsAuthenticated || admin.UserId is not Guid actor ||
            !Guid.TryParseExact(header.ToString(), "D", out var owner) ||
            !Guid.TryParseExact(http.Request.Headers[OrganizationContext.HeaderName].ToString(), "D", out var org) ||
            OrganizationContext.TryRead(http) != org ||
            !await services.GetRequiredService<IAuthorizationDecisionService>()
                .HasPermissionAsync(actor, "catalog.ticketbox.import.admin", null, ct) ||
            !await ImportOwnerCheck.IsActiveAsync(services, org, owner, ct) ||
            !await AllowedAsync(http, org, owner))
        {
            http.Response.StatusCode = 403;
            return;
        }

        var audit = services.GetRequiredService<IAuditLogService>();
        Task Record(string action, int? status) => audit.WriteAsync(new AuditLogEntry(
            Guid.NewGuid(), actor, action, "organization", org.ToString("N"),
            AuditLog.Metadata(("ownerUserId", owner), ("method", http.Request.Method),
                ("path", http.Request.Path.Value), ("traceId", http.TraceIdentifier), ("status", status)),
            null, null, DateTime.UtcNow));

        await Record("ticketbox.import.start", null);
        http.Features.Set(new TicketboxImportOwner(owner, org));
        var result = 500;
        try
        {
            await next(http);
            result = http.Response.StatusCode;
        }
        finally
        {
            http.Features.Set<TicketboxImportOwner>(null);
            await Record("ticketbox.import.finish", result);
        }
    }

    private static async Task<bool> AllowedAsync(HttpContext http, Guid org, Guid owner)
    {
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText?.TrimStart('/');
        var ct = http.RequestAborted;
        Guid Id(string name) => Guid.TryParse(http.Request.RouteValues[name]?.ToString(), out var id) ? id : Guid.Empty;
        switch (http.Request.Method, route)
        {
            case ("GET", "api/catalog/imports/context"):
                var permissions = http.RequestServices.GetRequiredService<IAuthorizationDecisionService>();
                foreach (var key in new[] { "catalog.events.read.own", "catalog.events.update",
                    "catalog.shows.manage", "catalog.tickettypes.manage", "media.assets.upload.org" })
                {
                    if (!await permissions.HasPermissionAsync(owner, key, org, ct)) return false;
                }
                return true;
            case ("POST", "api/catalog/venues" or "api/catalog/events" or "api/media"):
                return true;
            case ("GET", "api/catalog/events/by-source"):
                return http.Request.Query["provider"].ToString() == "ticketbox.vn";
            case ("GET", "api/media/{id:guid}"):
                var mediaId = Id("id");
                return await http.RequestServices.GetRequiredService<MediaDbContext>().MediaAssets
                    .AnyAsync(m => m.Id == mediaId && m.CreatedOrganizationId == org &&
                        m.CreatedBy == owner && m.OwnerModule == "Catalog", ct);
            case ("GET", "api/catalog/events/mine/{id:guid}" or "api/catalog/shows/{showId:guid}/map/edit"
                or "api/catalog/shows/{showId:guid}/preview"):
            case ("POST", "api/catalog/events/{eventId:guid}/shows" or "api/catalog/events/{id:guid}/source/complete"
                or "api/catalog/events/{id:guid}/submit" or "api/catalog/shows/{showId:guid}/ticket-types"
                or "api/catalog/shows/{showId:guid}/configuration"):
                var db = http.RequestServices.GetRequiredService<CatalogDbContext>();
                var eid = Id("id");
                if (http.Request.RouteValues.ContainsKey("eventId")) eid = Id("eventId");
                if (http.Request.RouteValues.ContainsKey("showId"))
                {
                    var sid = Id("showId");
                    eid = await db.Shows.Where(x => x.Id == sid).Select(x => x.EventId).SingleOrDefaultAsync(ct);
                }
                var read = HttpMethods.IsGet(http.Request.Method);
                var submit = route.EndsWith("/submit", StringComparison.Ordinal);
                var configure = route.EndsWith("/configuration", StringComparison.Ordinal);
                return await db.EventSources.AnyAsync(x => x.EventId == eid && x.Provider == "ticketbox.vn" &&
                    x.OrganizationId == org && x.ImportedBy == owner && x.Event.OrganizerId == owner &&
                    ((!submit && x.Status == "partial") || ((read || submit) && x.Status == "complete")
                        || (configure && x.Status == "complete" && x.Event.Status == EventStatus.Draft)), ct);
            default:
                return false;
        }
    }
}
