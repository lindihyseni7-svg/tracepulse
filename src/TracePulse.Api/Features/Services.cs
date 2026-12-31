using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Features;

public sealed record ServiceNumbers(string Name, int Requests, int Errors, double? P50Ms, double? P95Ms, double? P99Ms);
public sealed record ServiceView(string Name, DateTime LastSeenAt, string? Version, int Requests, int Errors, double PerMinute, double? P50Ms, double? P95Ms, double? P99Ms, Guid? IncidentId, IReadOnlyList<int> Traffic, double MaxErrorPercent, int? MaxP95Ms);
/// <summary>A line on the map. The target starts with "db:", "queue:" or "web:" when it sends no traces itself.</summary>
public sealed record Edge(string From, string To, int Calls, int Errors, double P95Ms);
public sealed record ServiceMap(DateTime From, DateTime To, IReadOnlyList<ServiceView> Services, IReadOnlyList<Edge> Edges);

public sealed record ServicePoint(DateTime At, int Requests, int Errors, double? P50Ms, double? P95Ms, double? P99Ms);
public sealed record Operation(string Name, string Kind, int Requests, int Errors, double P50Ms, double P95Ms, double TotalMs);
public sealed record ErrorGroup(string Text, string Name, int Count, DateTime LastAt, string TraceId);
public sealed record ServiceDetail(ServiceView Service, DateTime From, DateTime To, int BucketSeconds, IReadOnlyList<ServicePoint> Points, IReadOnlyList<Operation> Operations,
    IReadOnlyList<ErrorGroup> Errors, IReadOnlyList<ReleaseView> Releases, IReadOnlyList<Edge> Edges);
public sealed record ServiceLimits([Range(0.1, 100)] double MaxErrorPercent, [Range(10, 60_000)] int? MaxP95Ms);

public static class Ranges
{
    /// <summary>The offered lengths, each with parts that give a chart of about 60 points.</summary>
    public static (TimeSpan Length, TimeSpan Bucket)? Of(string range) => range switch
    {
        "15m" => (TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(15)),
        "1h" => (TimeSpan.FromHours(1), TimeSpan.FromMinutes(1)),
        "6h" => (TimeSpan.FromHours(6), TimeSpan.FromMinutes(6)),
        "24h" => (TimeSpan.FromHours(24), TimeSpan.FromMinutes(30)),
        "3d" => (TimeSpan.FromDays(3), TimeSpan.FromHours(1)),
        _ => null,
    };
    public static IResult Wrong() => Problems.Field("range", "Choose 15m, 1h, 6h, 24h or 3d.");
}

public static class Services
{
    private const int TrafficParts = 30;
    private sealed record Part(string Service, int Index, int Requests);

    public static void MapServices(this RouteGroupBuilder api)
    {
        var services = api.MapGroup("/services").WithTags("Services");
        services.MapGet("/", async (ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel, string range = "1h") =>
        {
            if (Ranges.Of(range) is not { } time) return Ranges.Wrong();
            var to = clock.GetUtcNow().UtcDateTime;
            var from = to - time.Length;
            return Results.Ok(new ServiceMap(from, to, await ViewAsync(db, who.Team(), null, from, to, cancel), await EdgesAsync(db, who.Team(), from, cancel)));
        });
        services.MapGet("/{name}", Read);
        services.MapPut("/{name}", async (string name, ServiceLimits input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await db.Services.FirstOrDefaultAsync(x => x.TeamId == who.Team() && x.Name == name, cancel) is not { } service) return Results.NotFound();
            (service.MaxErrorPercent, service.MaxP95Ms) = (input.MaxErrorPercent, input.MaxP95Ms);
            db.Audit(who, $"Changed the limits of {name}", clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        });
    }

    private static async Task<List<ServiceView>> ViewAsync(AppDb db, Guid team, string? only, DateTime from, DateTime to, CancellationToken cancel)
    {
        var services = await db.Services.AsNoTracking().Where(x => x.TeamId == team && (only == null || x.Name == only)).OrderBy(x => x.Name).Take(100).ToListAsync(cancel);
        var numbers = (await db.Database.SqlQuery<ServiceNumbers>($"""
            select service as name, count(*)::int as requests, (count(*) filter (where is_error))::int as errors, percentile_cont(0.5) within group (order by duration_ms) as p50ms,
              percentile_cont(0.95) within group (order by duration_ms) as p95ms, percentile_cont(0.99) within group (order by duration_ms) as p99ms
            from spans where team_id = {team} and is_entry and started_at >= {from} and ({only}::text is null or service = {only}) group by service
            """).ToListAsync(cancel)).ToDictionary(x => x.Name);
        var part = (to - from) / TrafficParts;
        var traffic = (await db.Database.SqlQuery<Part>($"""
            select service, least({TrafficParts - 1}, floor(extract(epoch from started_at - {from}) / {part.TotalSeconds}))::int as index, count(*)::int as requests
            from spans where team_id = {team} and is_entry and started_at >= {from} and ({only}::text is null or service = {only}) group by 1, 2
            """).ToListAsync(cancel)).ToLookup(x => x.Service);
        var versions = (await db.Releases.Where(x => x.TeamId == team).OrderBy(x => x.FirstSeenAt).Select(x => new { x.Service, x.Version }).ToListAsync(cancel)).ToLookup(x => x.Service, x => x.Version);
        var open = (await db.Incidents.Where(x => x.TeamId == team && x.ResolvedAt == null && x.Service != null).Select(x => new { x.Service, x.Id }).ToListAsync(cancel)).ToDictionary(x => x.Service!, x => x.Id);
        return [.. services.Select(x =>
        {
            var found = numbers.GetValueOrDefault(x.Name);
            var parts = new int[TrafficParts];
            foreach (var item in traffic[x.Name]) parts[Math.Max(0, item.Index)] = item.Requests;
            return new ServiceView(x.Name, x.LastSeenAt, versions[x.Name].LastOrDefault(), found?.Requests ?? 0, found?.Errors ?? 0, (found?.Requests ?? 0) / (to - from).TotalMinutes,
                found?.P50Ms, found?.P95Ms, found?.P99Ms, open.TryGetValue(x.Name, out var incident) ? incident : null, parts, x.MaxErrorPercent, x.MaxP95Ms);
        })];
    }

    /// <summary>Who calls whom: a step whose parent belongs to another service, and client steps that nobody answered with a trace.</summary>
    private static Task<List<Edge>> EdgesAsync(AppDb db, Guid team, DateTime from, CancellationToken cancel, string? only = null) => db.Database.SqlQuery<Edge>($"""
        select "from", "to", count(*)::int as calls, (count(*) filter (where is_error))::int as errors, percentile_cont(0.95) within group (order by duration_ms) as p95ms from (
          select p.service as "from", c.service as "to", c.is_error, c.duration_ms from spans c join spans p on p.team_id = c.team_id and p.trace_id = c.trace_id and p.span_id = c.parent_id
          where c.team_id = {team} and c.started_at >= {from} and p.service <> c.service
          union all
          select s.service, s.target, s.is_error, s.duration_ms from spans s
          where s.team_id = {team} and s.started_at >= {from} and s.target is not null
            and not exists (select 1 from spans c where c.team_id = s.team_id and c.trace_id = s.trace_id and c.parent_id = s.span_id and c.service <> s.service)
        ) x where {only}::text is null or "from" = {only} or "to" = {only} group by 1, 2 order by 1, 2
        """).ToListAsync(cancel);

    private static async Task<IResult> Read(string name, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel, string range = "1h")
    {
        if (Ranges.Of(range) is not { } time) return Ranges.Wrong();
        var (length, bucket) = time;
        var team = who.Team();
        var to = clock.GetUtcNow().UtcDateTime;
        var from = to - length;
        if ((await ViewAsync(db, team, name, from, to, cancel)).FirstOrDefault() is not { } service) return Results.NotFound();
        var points = await db.Database.SqlQuery<ServicePoint>($"""
            select date_bin({bucket}, started_at, {DateTime.UnixEpoch}) as at, count(*)::int as requests, (count(*) filter (where is_error))::int as errors, percentile_cont(0.5) within group (order by duration_ms) as p50ms,
              percentile_cont(0.95) within group (order by duration_ms) as p95ms, percentile_cont(0.99) within group (order by duration_ms) as p99ms
            from spans where team_id = {team} and service = {name} and is_entry and started_at >= {from} group by 1 order by 1
            """).ToListAsync(cancel);
        var operations = await db.Database.SqlQuery<Operation>($"""
            select name, kind, count(*)::int as requests, (count(*) filter (where is_error))::int as errors, percentile_cont(0.5) within group (order by duration_ms) as p50ms,
              percentile_cont(0.95) within group (order by duration_ms) as p95ms, sum(duration_ms) as total_ms
            from spans where team_id = {team} and service = {name} and started_at >= {from} group by name, kind order by bool_or(is_entry) desc, sum(duration_ms) desc limit 30
            """).ToListAsync(cancel);
        var errors = await db.Database.SqlQuery<ErrorGroup>($"""
            select error as text, name, count(*)::int as count, max(started_at) as last_at, (array_agg(trace_id order by started_at desc))[1] as trace_id
            from spans where team_id = {team} and service = {name} and is_error and started_at >= {from} group by error, name order by 3 desc, 4 desc limit 10
            """).ToListAsync(cancel);
        var releases = await db.Releases.Where(x => x.TeamId == team && x.Service == name).OrderByDescending(x => x.FirstSeenAt).Take(10).Select(x => new ReleaseView(x.Service, x.Version, x.FirstSeenAt)).ToListAsync(cancel);
        return Results.Ok(new ServiceDetail(service, from, to, (int)bucket.TotalSeconds, points, operations, errors, releases, await EdgesAsync(db, team, from, cancel, name)));
    }
}
