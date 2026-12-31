using Microsoft.EntityFrameworkCore;
using TracePulse.Api.ApiTests;
using TracePulse.Api.Data;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Monitoring;

/// <summary>Runs a check and saves everything that follows from it in one transaction.</summary>
public sealed class CheckService(AppDb db, IProbe probe, ApiRunner runner, IncidentDesk desk, TimeProvider clock)
{
    public async Task RunAsync(Guid monitorId, CancellationToken cancel)
    {
        var settings = await db.Monitors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == monitorId, cancel);
        if (settings is null || settings.IsPaused) return;
        var result = settings.Kind switch
        {
            MonitorKind.Heartbeat => MissedBeat(settings),
            MonitorKind.Tests => await runner.CheckAsync(settings.CollectionId!.Value, cancel),
            _ => await probe.RunAsync(settings, cancel),
        };
        if (result is not null) await SaveAsync(monitorId, result, cancel);
    }

    /// <summary>A job reports by itself, so there is only something to say when it is late. Before its first report, nothing is late.</summary>
    private ProbeResult? MissedBeat(Monitor monitor) =>
        monitor.LastBeatAt is { } last && last.AddSeconds(monitor.IntervalSeconds + monitor.GraceSeconds) <= clock.GetUtcNow().UtcDateTime
            ? new(false, null, 0, $"No sign of life since {last:yyyy-MM-dd HH:mm} UTC") : null;

    /// <summary>The job called its address. More than one report in ten seconds changes nothing.</summary>
    public async Task<bool> BeatAsync(string token, bool failed, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (await db.Monitors.AsNoTracking().FirstOrDefaultAsync(x => x.BeatToken == token, cancel) is not { } monitor) return false;
        if (monitor.IsPaused) return true;
        var changed = await db.Monitors.Where(x => x.Id == monitor.Id && (x.LastBeatAt == null || x.LastBeatAt < now.AddSeconds(-10) || failed)).ExecuteUpdateAsync(x => x.SetProperty(m => m.LastBeatAt, now), cancel);
        if (changed == 1) await SaveAsync(monitor.Id, failed ? new(false, null, 0, "The job reported a failure") : new(true, null, 0, null), cancel);
        return true;
    }

    public async Task SaveAsync(Guid monitorId, ProbeResult result, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // The lock keeps two checks of the same monitor from opening two incidents.
        var monitor = (await db.Monitors.FromSql($"select * from monitors where id = {monitorId} for update").ToListAsync(cancel)).FirstOrDefault();
        if (monitor is null || monitor.IsPaused) return;

        var now = clock.GetUtcNow().UtcDateTime;
        db.CheckResults.Add(new() { MonitorId = monitorId, CheckedAt = now, IsUp = result.IsUp, StatusCode = result.StatusCode, ResponseMs = result.ResponseMs, Error = Cut(result.Error), TraceId = result.TraceId });
        if (!result.IsUp && await desk.IsPlannedAsync(monitor.TeamId, monitorId, now, cancel))
        {
            // Planned work: the failure can be read in the list of checks, but it changes nothing else.
            (monitor.LastCheckedAt, monitor.LastError, monitor.NextCheckAt) = (now, Cut(result.Error), now.AddSeconds(monitor.IntervalSeconds));
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return;
        }
        var change = Transition.Apply(monitor, result, now);
        monitor.LastError = Cut(monitor.LastError);

        if (change == Change.WentDown)
        {
            await desk.OpenAsync(new() { TeamId = monitor.TeamId, MonitorId = monitorId, StartedAt = monitor.FailingSince ?? now, Cause = monitor.LastError ?? "The check failed" }, now, cancel);
        }
        else if (change == Change.Recovered)
        {
            var incident = await db.Incidents.FirstOrDefaultAsync(x => x.MonitorId == monitorId && x.ResolvedAt == null, cancel);
            if (incident is not null) await desk.ResolveAsync(incident, null, "The check works again.", now, cancel);
        }
        await db.SaveChangesAsync(cancel);

        var day = DateOnly.FromDateTime(now);
        var failed = result.IsUp ? 0 : 1;
        await db.Database.ExecuteSqlAsync($"""
            insert into daily_stats (monitor_id, day, checks, failed) values ({monitorId}, {day}, 1, {failed})
            on conflict (monitor_id, day) do update set checks = daily_stats.checks + 1, failed = daily_stats.failed + excluded.failed
            """, cancel);
        await transaction.CommitAsync(cancel);
    }

    private static string? Cut(string? text) => text is { Length: > 300 } ? text[..300] : text;
}
