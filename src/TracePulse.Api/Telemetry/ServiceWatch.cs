using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Telemetry;

/// <summary>
/// Looks at the last five minutes of each service. When too many requests fail or are slow, it follows the traces to the
/// service where that begins and opens one incident there, instead of one for every service that passes the error on.
/// </summary>
public sealed class ServiceWatch(AppDb db, IncidentDesk desk, TimeProvider clock)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    /// <summary>With less, one single error would already be a high share.</summary>
    public const int FewestRequests = 10;

    private sealed record Reading(string Service, int Requests, int Errors, double P95Ms, double MaxErrorPercent, int? MaxP95Ms)
    {
        private bool IsOver => Errors * 100.0 / Requests > MaxErrorPercent;
        private bool IsLate => MaxP95Ms is { } most && P95Ms > most;
        public bool HasErrors => Requests >= FewestRequests && IsOver;
        public bool IsSlow => Requests >= FewestRequests && IsLate;
        public bool IsGood => !IsOver && !IsLate;
    }

    public async Task<List<Guid>> TeamsAsync(CancellationToken cancel)
    {
        var since = clock.GetUtcNow().UtcDateTime - Window;
        // The example shop stays as its story left it, until somebody sends new requests.
        return await db.Services.Where(x => x.LastSeenAt >= since && (!db.Teams.First(t => t.Id == x.TeamId).IsDemo || db.IngestKeys.Any(k => k.TeamId == x.TeamId && k.LastUsedAt != null))).Select(x => x.TeamId)
            .Union(db.Incidents.Where(x => x.Service != null && x.ResolvedAt == null && !x.Team!.IsDemo).Select(x => x.TeamId)).ToListAsync(cancel);
    }

    public async Task LookAsync(Guid teamId, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // One look at a time for each team.
        var team = (await db.Teams.FromSql($"select * from teams where id = {teamId} for update").AsNoTracking().ToListAsync(cancel)).FirstOrDefault();
        if (team is null || await desk.IsPlannedAsync(teamId, null, now, cancel)) return;

        var from = now - Window;
        var readings = await db.Database.SqlQuery<Reading>($"""
            select s.service, count(*)::int as requests, (count(*) filter (where s.is_error))::int as errors, percentile_cont(0.95) within group (order by s.duration_ms) as p95ms,
              r.max_error_percent, r.max_p95ms
            from spans s join services r on r.team_id = s.team_id and r.name = s.service
            where s.team_id = {teamId} and s.is_entry and s.started_at >= {from}
              -- What was before the end of the last incident is already known.
              and s.started_at > coalesce((select max(i.resolved_at) from incidents i where i.team_id = s.team_id and i.service = s.service), '-infinity')
            group by s.service, r.max_error_percent, r.max_p95ms
            """).ToListAsync(cancel);

        var causes = new Dictionary<string, (string Text, DateTime Since)>();
        foreach (var reading in readings.Where(x => x.HasErrors || x.IsSlow).OrderBy(x => x.Service, StringComparer.Ordinal))
        {
            var traces = await TracesAsync(teamId, reading.Service, from, reading.HasErrors, cancel);
            var origins = traces.Select(x => reading.HasErrors ? Origin.OfError(x) : Origin.OfSlowness(x)).OfType<Step>().ToList();
            if (origins.GroupBy(x => x.Service).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal).FirstOrDefault() is not { } worst || causes.ContainsKey(worst.Key)) continue;
            var source = readings.FirstOrDefault(x => x.Service == worst.Key) ?? reading;
            var example = worst.GroupBy(x => (x.Name, x.Error)).OrderByDescending(x => x.Count()).ThenBy(x => x.Key.Name, StringComparer.Ordinal).First().First();
            var text = reading.HasErrors
                ? $"{Percent(source)} of the requests fail. It begins at \"{example.Name}\": {example.Error}"
                : $"95 of 100 requests to {reading.Service} take up to {reading.P95Ms:0} ms, more than the limit of {reading.MaxP95Ms} ms. Most of it is spent in \"{example.Name}\"";
            causes[worst.Key] = (text.Length > 300 ? text[..300] : text, worst.Min(x => x.StartedAt));
        }

        var open = await db.Incidents.Where(x => x.TeamId == teamId && x.Service != null && x.ResolvedAt == null).ToListAsync(cancel);
        foreach (var (service, cause) in causes.Where(x => open.All(i => i.Service != x.Key)))
            await desk.OpenAsync(new() { TeamId = teamId, Service = service, StartedAt = cause.Since, Cause = cause.Text }, now, cancel);
        foreach (var incident in open.Where(x => !causes.ContainsKey(x.Service!)))
        {
            if (readings.Any(x => x.Service == incident.Service && x.IsGood)) await desk.ResolveAsync(incident, null, "The last five minutes are good again.", now, cancel);
            // The history of the demo is made up and gets no new requests, so silence says nothing there.
            else if (!team.IsDemo && !await db.Spans.AnyAsync(x => x.TeamId == teamId && x.Service == incident.Service && x.StartedAt > now.AddMinutes(-30), cancel))
                await desk.ResolveAsync(incident, null, "Closed, because there were no requests for 30 minutes.", now, cancel);
        }
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    private static string Percent(Reading reading) => $"{Math.Floor(reading.Errors * 100.0 / reading.Requests):0}%";

    /// <summary>All steps of up to 50 traces in which this service failed, or was the slowest.</summary>
    public async Task<List<Step[]>> TracesAsync(Guid teamId, string service, DateTime from, bool failed, CancellationToken cancel, DateTime? to = null)
    {
        var until = to ?? DateTime.MaxValue;
        var ids = failed
            ? await db.Spans.Where(x => x.TeamId == teamId && x.Service == service && x.IsError && x.StartedAt >= from && x.StartedAt <= until).GroupBy(x => x.TraceId).OrderByDescending(x => x.Max(s => s.StartedAt)).Take(50).Select(x => x.Key).ToListAsync(cancel)
            : await db.Spans.Where(x => x.TeamId == teamId && x.Service == service && x.IsEntry && x.StartedAt >= from && x.StartedAt <= until).OrderByDescending(x => x.DurationMs).Take(10).Select(x => x.TraceId).Distinct().ToListAsync(cancel);
        var steps = await StepsAsync(teamId, ids, cancel);
        return [.. ids.Select(id => steps[id].ToArray()).Where(x => x.Length > 0)];
    }

    public async Task<ILookup<string, Step>> StepsAsync(Guid teamId, IReadOnlyCollection<string> traceIds, CancellationToken cancel) =>
        (await db.Spans.Where(x => x.TeamId == teamId && traceIds.Contains(x.TraceId)).OrderBy(x => x.StartedAt).Take(20_000)
            .Select(x => new Step(x.TraceId, x.SpanId, x.ParentId, x.Service, x.Name, x.Kind, x.Target, x.StartedAt, x.DurationMs, x.IsError, x.Error)).ToListAsync(cancel)).ToLookup(x => x.TraceId);
}

public sealed class WatchWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WatchWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                foreach (var team in await scope.ServiceProvider.GetRequiredService<ServiceWatch>().TeamsAsync(stop))
                {
                    await using var inner = scopes.CreateAsyncScope();
                    try { await inner.ServiceProvider.GetRequiredService<ServiceWatch>().LookAsync(team, stop); }
                    catch (Exception problem) when (!stop.IsCancellationRequested) { log.LogWarning(problem, "The services of {TeamId} could not be looked at", team); }
                }
            }
            catch (Exception problem) when (!stop.IsCancellationRequested) { log.LogError(problem, "Looking at the services failed"); }
            catch (OperationCanceledException) { return; }
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
