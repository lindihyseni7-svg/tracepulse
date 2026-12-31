using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Features;

public sealed record MonitorInput(
    [Required, StringLength(80, MinimumLength = 1)] string Name,
    [StringLength(2000)] string? Url,
    [AllowedValues("GET", "HEAD", ErrorMessage = "Choose GET or HEAD.")] string Method,
    [AllowedValues(60, 300, 900, 1800, 3600, 21_600, 86_400, ErrorMessage = "Choose one of the offered intervals.")] int IntervalSeconds,
    [Range(1, 30)] int TimeoutSeconds,
    [Range(100, 599)] int? ExpectedStatus,
    [StringLength(200)] string? Keyword,
    MonitorKind Kind = MonitorKind.Http,
    [StringLength(100)] string? Service = null,
    string? RecordType = null,
    [Range(1, 90)] int WarnDays = 14,
    [Range(60, 86_400)] int GraceSeconds = 300,
    Guid? CollectionId = null);

public sealed record DayBar(DateOnly Day, int Checks, int Failed);
public sealed record MonitorView(
    Guid Id, MonitorKind Kind, string Name, string Url, string Method, int IntervalSeconds, int TimeoutSeconds, int? ExpectedStatus, string? Keyword, string? Service, string? RecordType, int WarnDays,
    string? BeatPath, int GraceSeconds, Guid? CollectionId, bool IsPaused, bool IsPlanned, Guid? IncidentId,
    MonitorState State, DateTime NextCheckAt, DateTime? LastCheckedAt, int? LastResponseMs, string? LastError, DateTime? CertificateExpiresAt, IReadOnlyList<DayBar> Days);

/// <summary>One part of the chart. The times are null when nothing was up, and a part without checks is left out.</summary>
public sealed record Point(DateTime At, int Checks, int Failed, double? AverageMs);
public sealed record Series(string Range, int BucketSeconds, DateTime From, DateTime To, int Checks, int Failed, double? AverageMs, double? P95Ms, IReadOnlyList<Point> Points);
public sealed record CheckView(DateTime CheckedAt, bool IsUp, int? StatusCode, int ResponseMs, string? Error, string? TraceId);

public static class Monitors
{
    private sealed record Totals(int Checks, int Failed, double? AverageMs, double? P95Ms);

    public static void MapMonitors(this RouteGroupBuilder api)
    {
        var monitors = api.MapGroup("/monitors").WithTags("Monitors");
        monitors.MapGet("/", async (ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) => await ViewAsync(db, db.Monitors.Where(x => x.TeamId == who.Team()), clock, cancel));
        monitors.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
            (await ViewAsync(db, Own(db, who, id), clock, cancel)).FirstOrDefault() is { } found ? Results.Ok(found) : Results.NotFound());
        monitors.MapPost("/", Create);
        monitors.MapPut("/{id:guid}", Update);
        monitors.MapDelete("/{id:guid}", Delete);
        monitors.MapPost("/{id:guid}/pause", Pause);
        monitors.MapPost("/{id:guid}/resume", Resume);
        monitors.MapPost("/{id:guid}/check", CheckNow);
        monitors.MapGet("/{id:guid}/series", ReadSeries);
        monitors.MapGet("/{id:guid}/checks", async (Guid id, ClaimsPrincipal who, AppDb db, CancellationToken cancel) => await db.CheckResults
            .Where(x => x.MonitorId == id && x.Monitor!.TeamId == who.Team()).OrderByDescending(x => x.CheckedAt).Take(20)
            .Select(x => new CheckView(x.CheckedAt, x.IsUp, x.StatusCode, x.ResponseMs, x.Error, x.TraceId != null && db.Spans.Any(s => s.TeamId == who.Team() && s.TraceId == x.TraceId) ? x.TraceId : null)).ToListAsync(cancel));
    }

    private static IQueryable<Monitor> Own(AppDb db, ClaimsPrincipal who, Guid id) => db.Monitors.Where(x => x.Id == id && x.TeamId == who.Team());

    private static async Task<List<MonitorView>> ViewAsync(AppDb db, IQueryable<Monitor> query, TimeProvider clock, CancellationToken cancel)
    {
        var monitors = await query.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel);
        var days = await DaysAsync(db, [.. monitors.Select(x => x.Id)], clock, cancel);
        var now = clock.GetUtcNow().UtcDateTime;
        var team = monitors.FirstOrDefault()?.TeamId;
        var works = await db.Maintenances.Where(x => x.TeamId == team && x.StartsAt <= now && x.EndsAt > now).Select(x => x.Monitors.Select(m => m.Id).ToList()).ToListAsync(cancel);
        var open = await db.Incidents.Where(x => x.TeamId == team && x.ResolvedAt == null && x.MonitorId != null).ToDictionaryAsync(x => x.MonitorId!.Value, x => x.Id, cancel);
        return [.. monitors.Select(x => new MonitorView(x.Id, x.Kind, x.Name, x.Url, x.Method, x.IntervalSeconds, x.TimeoutSeconds, x.ExpectedStatus, x.Keyword, x.Service, x.RecordType, x.WarnDays,
            x.BeatToken is null ? null : $"/beat/{x.BeatToken}", x.GraceSeconds, x.CollectionId, x.IsPaused, works.Any(w => w.Count == 0 || w.Contains(x.Id)), open.TryGetValue(x.Id, out var incident) ? incident : null,
            x.State, x.NextCheckAt, x.LastCheckedAt, x.LastResponseMs, x.LastError, x.CertificateExpiresAt, [.. days[x.Id]]))];
    }

    /// <summary>The last 90 days that have checks. The page draws the days in between as "no data".</summary>
    public static async Task<ILookup<Guid, DayBar>> DaysAsync(AppDb db, Guid[] ids, TimeProvider clock, CancellationToken cancel)
    {
        var from = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-89);
        var days = await db.DailyStats.AsNoTracking().Where(x => ids.Contains(x.MonitorId) && x.Day >= from).OrderBy(x => x.Day).ToListAsync(cancel);
        return days.ToLookup(x => x.MonitorId, x => new DayBar(x.Day, x.Checks, x.Failed));
    }

    private static async Task<IResult> Create(MonitorInput input, ClaimsPrincipal who, AppDb db, AddressGuard guard, TimeProvider clock, CancellationToken cancel)
    {
        if (await CheckAsync(input, who, db, guard, cancel) is { } wrong) return wrong;
        // The lock on the team keeps two requests at the same moment from passing the limit together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var team = (await db.Teams.FromSql($"select * from teams where id = {who.Team()} for update").ToListAsync(cancel)).First();
        var most = Accounts.MostMonitors(team.IsDemo);
        if (await db.Monitors.CountAsync(x => x.TeamId == team.Id, cancel) >= most) return Results.Problem($"A team can have {most} monitors.", statusCode: 409);
        var now = clock.GetUtcNow().UtcDateTime;
        var monitor = new Monitor { TeamId = team.Id, Kind = input.Kind, Name = "", Url = "", CreatedAt = now, NextCheckAt = now, BeatToken = input.Kind == MonitorKind.Heartbeat ? Secrets.Make("") : null };
        Fill(monitor, input);
        db.Monitors.Add(monitor);
        db.Audit(who, $"Created the monitor {monitor.Name}", now);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return Results.Created($"/api/monitors/{monitor.Id}", new { monitor.Id });
    }

    private static async Task<IResult> Update(Guid id, MonitorInput input, ClaimsPrincipal who, AppDb db, AddressGuard guard, TimeProvider clock, CancellationToken cancel)
    {
        if (await Own(db, who, id).FirstOrDefaultAsync(cancel) is not { } monitor) return Results.NotFound();
        if (await CheckAsync(input with { Kind = monitor.Kind }, who, db, guard, cancel) is { } wrong) return wrong;
        Fill(monitor, input);
        var now = clock.GetUtcNow().UtcDateTime;
        monitor.NextCheckAt = monitor is { Kind: MonitorKind.Heartbeat, LastBeatAt: { } last } ? last.AddSeconds(monitor.IntervalSeconds + monitor.GraceSeconds) : now;
        db.Audit(who, $"Changed the monitor {monitor.Name}", now);
        await db.SaveChangesAsync(cancel);
        return Results.NoContent();
    }

    private static async Task<IResult> Delete(Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel)
    {
        if (await Own(db, who, id).FirstOrDefaultAsync(cancel) is not { } monitor) return Results.NotFound();
        db.Remove(monitor);
        db.Audit(who, $"Deleted the monitor {monitor.Name}", clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancel);
        return Results.NoContent();
    }

    private static async Task<IResult?> CheckAsync(MonitorInput input, ClaimsPrincipal who, AppDb db, AddressGuard guard, CancellationToken cancel)
    {
        var url = input.Url?.Trim() ?? "";
        return input.Kind switch
        {
            MonitorKind.Http when !Addresses.IsUsable(url, guard) => Problems.Field("url", "Enter a public address that starts with https:// or http://"),
            MonitorKind.Http when input.Method == "HEAD" && !string.IsNullOrWhiteSpace(input.Keyword) => Problems.Field("keyword", "HEAD brings no text. Choose GET to look for one."),
            MonitorKind.Dns when Uri.CheckHostName(url) != UriHostNameType.Dns || !url.Contains('.') => Problems.Field("url", "Enter only the name, like example.com"),
            MonitorKind.Dns when !DnsProbe.Types.Contains(input.RecordType) => Problems.Field("recordType", "Choose one of the offered types."),
            MonitorKind.Certificate when url.Contains('/') || !Addresses.IsUsable($"https://{url}", guard) => Problems.Field("url", "Enter only the name, like example.com or example.com:8443"),
            MonitorKind.Tests when !await db.ApiCollections.AnyAsync(x => x.Id == input.CollectionId && x.TeamId == who.Team(), cancel) => Problems.Field("collectionId", "Choose one of your API tests."),
            // The tests can take a minute, so they run less often.
            MonitorKind.Tests when input.IntervalSeconds < 300 => Problems.Field("intervalSeconds", "API tests can run every 5 minutes or less often."),
            _ => null,
        };
    }

    private static void Fill(Monitor monitor, MonitorInput input)
    {
        monitor.Name = input.Name.Trim();
        monitor.Url = monitor.Kind is MonitorKind.Heartbeat or MonitorKind.Tests ? "" : input.Url!.Trim();
        monitor.Service = string.IsNullOrWhiteSpace(input.Service) ? null : input.Service.Trim();
        monitor.RecordType = monitor.Kind == MonitorKind.Dns ? input.RecordType : null;
        monitor.WarnDays = input.WarnDays;
        monitor.GraceSeconds = input.GraceSeconds;
        monitor.CollectionId = monitor.Kind == MonitorKind.Tests ? input.CollectionId : null;
        monitor.Method = input.Method;
        monitor.IntervalSeconds = input.IntervalSeconds;
        monitor.TimeoutSeconds = input.TimeoutSeconds;
        monitor.ExpectedStatus = input.ExpectedStatus;
        monitor.Keyword = string.IsNullOrWhiteSpace(input.Keyword) ? null : input.Keyword.Trim();
    }

    /// <summary>Nobody watches a paused monitor, so an open incident ends here, without an alert.</summary>
    private static async Task<IResult> Pause(Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var changed = await Own(db, who, id).ExecuteUpdateAsync(x => x.SetProperty(m => m.IsPaused, true).SetProperty(m => m.State, MonitorState.Pending)
            .SetProperty(m => m.Failures, 0).SetProperty(m => m.FailingSince, (DateTime?)null).SetProperty(m => m.LastError, (string?)null), cancel);
        if (changed == 0) return Results.NotFound();
        if (await db.Incidents.FirstOrDefaultAsync(x => x.MonitorId == id && x.ResolvedAt == null, cancel) is { } open)
        {
            open.ResolvedAt = now;
            db.IncidentEvents.Add(new() { IncidentId = open.Id, At = now, Step = IncidentStep.Resolved, Who = who.Name(), Text = "The monitor was paused." });
        }
        db.Audit(who, $"Paused the monitor {await db.Monitors.Where(x => x.Id == id).Select(x => x.Name).FirstAsync(cancel)}", now);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return Results.NoContent();
    }

    private static async Task<IResult> Resume(Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        await Own(db, who, id).ExecuteUpdateAsync(x => x.SetProperty(m => m.IsPaused, false).SetProperty(m => m.NextCheckAt, clock.GetUtcNow().UtcDateTime), cancel) == 1 ? Results.NoContent() : Results.NotFound();

    private static async Task<IResult> CheckNow(Guid id, ClaimsPrincipal who, AppDb db, CheckService checks, TimeProvider clock, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (await Own(db, who, id).AsNoTracking().FirstOrDefaultAsync(cancel) is not { } monitor) return Results.NotFound();
        if (monitor.IsPaused) return Results.Problem("This monitor is paused.", statusCode: 409);
        if (monitor.Kind == MonitorKind.Heartbeat) return Results.Problem("This job reports by itself.", statusCode: 409);
        if (monitor.LastCheckedAt > now.AddSeconds(-10)) return Results.Problem("It was checked a moment ago. Try again in a few seconds.", statusCode: 429);
        await checks.RunAsync(id, cancel);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadSeries(Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel, string range = "24h")
    {
        var (length, bucket) = range switch
        {
            "24h" => (TimeSpan.FromHours(24), TimeSpan.FromMinutes(15)),
            "7d" => (TimeSpan.FromDays(7), TimeSpan.FromHours(2)),
            "30d" => (TimeSpan.FromDays(30), TimeSpan.FromHours(8)),
            _ => default,
        };
        if (length == default) return Problems.Field("range", "Choose 24h, 7d or 30d.");
        if (!await Own(db, who, id).AnyAsync(cancel)) return Results.NotFound();
        var to = clock.GetUtcNow().UtcDateTime;
        var from = to - length;
        var points = await db.Database.SqlQuery<Point>($"""
            select date_bin({bucket}, checked_at, {DateTime.UnixEpoch}) as at, count(*)::int as checks, (count(*) filter (where not is_up))::int as failed,
              (avg(response_ms) filter (where is_up))::float8 as average_ms
            from check_results where monitor_id = {id} and checked_at >= {from} group by 1 order by 1
            """).ToListAsync(cancel);
        var totals = (await db.Database.SqlQuery<Totals>($"""
            select count(*)::int as checks, (count(*) filter (where not is_up))::int as failed, (avg(response_ms) filter (where is_up))::float8 as average_ms,
              percentile_cont(0.95) within group (order by response_ms) filter (where is_up) as p95ms
            from check_results where monitor_id = {id} and checked_at >= {from}
            """).ToListAsync(cancel)).First();
        return Results.Ok(new Series(range, (int)bucket.TotalSeconds, from, to, totals.Checks, totals.Failed, totals.AverageMs, totals.P95Ms, points));
    }
}
