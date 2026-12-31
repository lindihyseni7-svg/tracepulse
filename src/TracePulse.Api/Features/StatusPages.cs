using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;

namespace TracePulse.Api.Features;

public sealed record StatusPageInput(
    [Required, StringLength(80, MinimumLength = 1)] string Title,
    [Required, StringLength(50, MinimumLength = 3), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$", ErrorMessage = "Use small letters, numbers and single hyphens.")] string Slug,
    [StringLength(300)] string? Description,
    [Required, MinLength(1, ErrorMessage = "Choose at least one monitor."), MaxLength(20)] Guid[] MonitorIds);

public sealed record StatusPageView(Guid Id, string Title, string Slug, string? Description, IReadOnlyList<Guid> MonitorIds);

/// <summary>What everybody can see. It has no addresses and no technical causes, because these can say too much.</summary>
public sealed record PublicMonitor(string Name, string State, IReadOnlyList<DayBar> Days);
public sealed record PublicIncident(string MonitorName, DateTime StartedAt, DateTime? ResolvedAt);
public sealed record PublicWork(string Title, DateTime StartsAt, DateTime EndsAt, IReadOnlyList<string> MonitorNames);
public sealed record PublicStatus(string Title, string? Description, bool IsDemo, DateTime? CheckedAt, IReadOnlyList<PublicMonitor> Monitors, IReadOnlyList<PublicIncident> Incidents, IReadOnlyList<PublicWork> Works);

public static class StatusPages
{
    private const int Most = 5;

    public static void MapStatusPages(this RouteGroupBuilder api)
    {
        var pages = api.MapGroup("/status-pages").WithTags("Status pages");
        pages.MapGet("/", async (ClaimsPrincipal who, AppDb db, CancellationToken cancel) => await db.StatusPages.Where(x => x.TeamId == who.Team()).OrderBy(x => x.CreatedAt)
            .Select(x => new StatusPageView(x.Id, x.Title, x.Slug, x.Description, x.Monitors.Select(m => m.Id).ToList())).ToListAsync(cancel));
        pages.MapPost("/", async (StatusPageInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await db.StatusPages.CountAsync(x => x.TeamId == who.Team(), cancel) >= Most) return Results.Problem($"A team can have {Most} status pages.", statusCode: 409);
            var page = new StatusPage { TeamId = who.Team(), Slug = "", Title = "", CreatedAt = clock.GetUtcNow().UtcDateTime };
            db.StatusPages.Add(page);
            return await SaveAsync(page, input, db, cancel) ?? Results.Created($"/api/status-pages/{page.Id}", new { page.Id });
        });
        pages.MapPut("/{id:guid}", async (Guid id, StatusPageInput input, ClaimsPrincipal who, AppDb db, CancellationToken cancel) =>
            await db.StatusPages.Include(x => x.Monitors).FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team(), cancel) is { } page ? await SaveAsync(page, input, db, cancel) ?? Results.NoContent() : Results.NotFound());
        pages.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, CancellationToken cancel) =>
            await db.StatusPages.Where(x => x.Id == id && x.TeamId == who.Team()).ExecuteDeleteAsync(cancel) == 1 ? Results.NoContent() : Results.NotFound());

    }

    public static void MapPublicStatus(this RouteGroupBuilder api) => api.MapGet("/public/status/{slug}", ReadPublic).WithTags("Without an account");

    private static async Task<IResult?> SaveAsync(StatusPage page, StatusPageInput input, AppDb db, CancellationToken cancel)
    {
        // Only own monitors count. The id of somebody else's looks like one that does not exist.
        var monitors = await db.Monitors.Where(x => x.TeamId == page.TeamId && input.MonitorIds.Contains(x.Id)).ToListAsync(cancel);
        if (monitors.Count != input.MonitorIds.Distinct().Count()) return Problems.Field("monitorIds", "One of the monitors does not exist any more.");
        page.Title = input.Title.Trim();
        page.Slug = input.Slug;
        page.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        page.Monitors.Clear();
        page.Monitors.AddRange(monitors);
        try { await db.SaveChangesAsync(cancel); }
        catch (DbUpdateException problem) when (problem.IsDuplicate()) { return Problems.Field("slug", "This address is taken. Choose another one."); }
        return null;
    }

    private static async Task<IResult> ReadPublic(string slug, AppDb db, TimeProvider clock, CancellationToken cancel)
    {
        var page = await db.StatusPages.AsNoTracking().Include(x => x.Team).Include(x => x.Monitors.OrderBy(m => m.Name)).FirstOrDefaultAsync(x => x.Slug == slug, cancel);
        if (page is null) return Results.NotFound();
        Guid[] ids = [.. page.Monitors.Select(x => x.Id)];
        var days = await Monitors.DaysAsync(db, ids, clock, cancel);
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-14);
        var incidents = await db.Incidents.Where(x => x.MonitorId != null && ids.Contains(x.MonitorId.Value) && (x.ResolvedAt == null || x.StartedAt >= since)).OrderByDescending(x => x.StartedAt).Take(20)
            .Select(x => new PublicIncident(x.Monitor!.Name, x.StartedAt, x.ResolvedAt)).ToListAsync(cancel);
        var now = clock.GetUtcNow().UtcDateTime;
        var works = await db.Maintenances.Where(x => x.TeamId == page.TeamId && x.EndsAt > now && x.StartsAt < now.AddDays(7) && (x.Monitors.Count == 0 || x.Monitors.Any(m => ids.Contains(m.Id)))).OrderBy(x => x.StartsAt).Take(10)
            .Select(x => new PublicWork(x.Title, x.StartsAt, x.EndsAt, x.Monitors.Where(m => ids.Contains(m.Id)).Select(m => m.Name).ToList())).ToListAsync(cancel);
        return Results.Ok(new PublicStatus(page.Title, page.Description, page.Team!.IsDemo, page.Monitors.Max(x => x.LastCheckedAt),
            [.. page.Monitors.Select(x => new PublicMonitor(x.Name, x.IsPaused ? "Paused" : x.State.ToString(), [.. days[x.Id]]))], incidents, works));
    }
}
