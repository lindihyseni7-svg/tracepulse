using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;

namespace TracePulse.Api.Features;

public sealed record TraceRow(string TraceId, DateTime StartedAt, double DurationMs, int Steps, int Errors, string Service, string Name, string[] Services);
public sealed record StepView(string SpanId, string? ParentId, string Service, string Name, SpanKind Kind, string? Target, DateTime StartedAt, double DurationMs, bool IsError, string? Error, double? UsualMs, JsonElement? Attributes);
public sealed record LogView(long Id, DateTime At, string Service, int Severity, string Text, string? TraceId, string? SpanId, JsonElement? Attributes);
public sealed record TraceDetail(string TraceId, IReadOnlyList<StepView> Steps, IReadOnlyList<LogView> Logs, bool IsCut);
public sealed record LogCount(DateTime At, int Errors, int Warnings, int Others);
public sealed record LogPage(DateTime From, DateTime To, int BucketSeconds, IReadOnlyList<LogView> Lines, IReadOnlyList<LogCount> Counts);

public static class Traces
{
    private const int MostSteps = 1000;
    private sealed record Usual(string Service, string Name, double Ms);

    public static void MapTraces(this RouteGroupBuilder api)
    {
        api.MapGet("/traces", Search).WithTags("Traces");
        api.MapGet("/traces/{id}", Read).WithTags("Traces");
        api.MapGet("/logs", SearchLogs).WithTags("Logs");
    }

    private static string Like(string text) => $"%{text.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";

    private static async Task<IResult> Search(ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel, string range = "1h", string? service = null, string? text = null, double minMs = 0, bool failed = false, string sort = "newest")
    {
        if (Ranges.Of(range) is not { } time) return Ranges.Wrong();
        var from = clock.GetUtcNow().UtcDateTime - time.Length;
        var like = string.IsNullOrWhiteSpace(text) ? null : Like(text);
        var id = text?.Trim().ToLowerInvariant();
        service = string.IsNullOrWhiteSpace(service) ? null : service;
        var slowest = sort == "slowest";
        // With a service, its own steps have to match. Without one, any step of the trace can.
        return Results.Ok(await db.Database.SqlQuery<TraceRow>($"""
            with found as (
              select trace_id from spans where team_id = {who.Team()} and started_at >= {from} and ({service}::text is null or service = {service})
                and ({like}::text is null or name ilike {like} or error ilike {like} or trace_id = {id}) and (not {failed} or is_error)
              group by trace_id having {service}::text is null or max(duration_ms) >= {minMs}
            ), traces as (
              select s.trace_id, min(s.started_at) as started_at, extract(epoch from max(s.started_at + make_interval(secs => s.duration_ms / 1000)) - min(s.started_at))::float8 * 1000 as duration_ms,
                count(*)::int as steps, (count(*) filter (where s.is_error))::int as errors,
                (array_agg(s.service order by (s.parent_id is null) desc, s.started_at))[1] as service, (array_agg(s.name order by (s.parent_id is null) desc, s.started_at))[1] as name, array_agg(distinct s.service) as services
              from spans s join found using (trace_id) where s.team_id = {who.Team()} group by s.trace_id)
            select * from traces where {service}::text is not null or duration_ms >= {minMs}
            order by case when {slowest} then duration_ms end desc, started_at desc limit 200
            """).ToListAsync(cancel));
    }

    private static async Task<IResult> Read(string id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel)
    {
        var team = who.Team();
        var steps = await db.Spans.AsNoTracking().Where(x => x.TeamId == team && x.TraceId == id).OrderBy(x => x.StartedAt).ThenBy(x => x.Id).Take(MostSteps + 1).ToListAsync(cancel);
        if (steps.Count == 0) return Results.NotFound();
        // What each step usually takes, from the last day. It needs a few examples to say something.
        string[] services = [.. steps.Select(x => x.Service).Distinct()], names = [.. steps.Select(x => x.Name).Distinct()];
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        var usual = (await db.Database.SqlQuery<Usual>($"""
            select service, name, percentile_cont(0.5) within group (order by duration_ms) as ms from spans
            where team_id = {team} and started_at >= {since} and service = any({services}) and name = any({names}) and not is_error group by service, name having count(*) >= 10
            """).ToListAsync(cancel)).ToDictionary(x => (x.Service, x.Name), x => x.Ms);
        var logs = await db.Logs.AsNoTracking().Where(x => x.TeamId == team && x.TraceId == id).OrderBy(x => x.At).Take(300).ToListAsync(cancel);
        return Results.Ok(new TraceDetail(id, [.. steps.Take(MostSteps).Select(x => new StepView(x.SpanId, x.ParentId, x.Service, x.Name, x.Kind, x.Target, x.StartedAt, x.DurationMs, x.IsError, x.Error,
            usual.TryGetValue((x.Service, x.Name), out var ms) ? ms : null, Json(x.Attributes)))], [.. logs.Select(View)], steps.Count > MostSteps));
    }

    private static LogView View(LogLine line) => new(line.Id, line.At, line.Service, line.Severity, line.Text, line.TraceId, line.SpanId, Json(line.Attributes));
    private static JsonElement? Json(string? text) => text is null ? null : JsonDocument.Parse(text).RootElement;

    private static async Task<IResult> SearchLogs(ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel, string range = "1h", string? service = null, string? text = null, int severity = 0)
    {
        if (Ranges.Of(range) is not { } time) return Ranges.Wrong();
        var to = clock.GetUtcNow().UtcDateTime;
        var from = to - time.Length;
        var team = who.Team();
        service = string.IsNullOrWhiteSpace(service) ? null : service;
        var like = string.IsNullOrWhiteSpace(text) ? null : Like(text);
        var lines = await db.Logs.AsNoTracking().Where(x => x.TeamId == team && x.At >= from && (service == null || x.Service == service) && x.Severity >= severity && (like == null || EF.Functions.ILike(x.Text, like)))
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(200).ToListAsync(cancel);
        var counts = await db.Database.SqlQuery<LogCount>($"""
            select date_bin({time.Bucket}, at, {DateTime.UnixEpoch}) as at, (count(*) filter (where severity >= 17))::int as errors, (count(*) filter (where severity between 13 and 16))::int as warnings, (count(*) filter (where severity < 13))::int as others
            from logs where team_id = {team} and at >= {from} and ({service}::text is null or service = {service}) and severity >= {severity} and ({like}::text is null or text ilike {like}) group by 1 order by 1
            """).ToListAsync(cancel);
        return Results.Ok(new LogPage(from, to, (int)time.Bucket.TotalSeconds, [.. lines.Select(View)], counts));
    }
}
