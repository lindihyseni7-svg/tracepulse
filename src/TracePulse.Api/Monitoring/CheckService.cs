using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Monitoring;

/// <summary>Runs a check and saves everything that follows from it in one transaction.</summary>
public sealed class CheckService(AppDb db, IProbe probe, TimeProvider clock, IConfiguration configuration)
{
    public async Task RunAsync(Guid monitorId, CancellationToken cancel)
    {
        var settings = await db.Monitors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == monitorId, cancel);
        if (settings is null || settings.IsPaused) return;
        var result = await probe.RunAsync(settings, cancel);
        await SaveAsync(monitorId, result, cancel);
    }

    public async Task SaveAsync(Guid monitorId, ProbeResult result, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // The lock keeps two checks of the same monitor from opening two incidents.
        var monitor = (await db.Monitors.FromSql($"select * from monitors where id = {monitorId} for update").ToListAsync(cancel)).FirstOrDefault();
        if (monitor is null || monitor.IsPaused) return;

        var now = clock.GetUtcNow().UtcDateTime;
        var change = Transition.Apply(monitor, result, now);
        db.CheckResults.Add(new() { MonitorId = monitorId, CheckedAt = now, IsUp = result.IsUp, StatusCode = result.StatusCode, ResponseMs = result.ResponseMs, Error = Cut(result.Error) });
        monitor.LastError = Cut(monitor.LastError);

        if (change == Change.WentDown)
        {
            var incident = new Incident { MonitorId = monitorId, StartedAt = monitor.FailingSince ?? now, Cause = monitor.LastError ?? "The check failed" };
            db.Incidents.Add(incident);
            await AddAlertsAsync(monitor, incident, recovered: false, now, cancel);
        }
        else if (change == Change.Recovered)
        {
            var incident = await db.Incidents.FirstOrDefaultAsync(x => x.MonitorId == monitorId && x.ResolvedAt == null, cancel);
            if (incident is not null)
            {
                incident.ResolvedAt = now;
                await AddAlertsAsync(monitor, incident, recovered: true, now, cancel);
            }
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

    private async Task AddAlertsAsync(Monitor monitor, Incident incident, bool recovered, DateTime now, CancellationToken cancel)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(x => x.Id == monitor.UserId, cancel);
        if (user.IsDemo) return;
        if (user is { EmailAlerts: true, EmailConfirmed: true } && configuration["Mail:Host"] is { Length: > 0 })
            db.Alerts.Add(new() { IncidentId = incident.Id, Channel = AlertChannel.Email, Recovered = recovered, NextAttemptAt = now });
        if (user.WebhookUrl is { Length: > 0 })
            db.Alerts.Add(new() { IncidentId = incident.Id, Channel = AlertChannel.Webhook, Recovered = recovered, NextAttemptAt = now });
    }

    private static string? Cut(string? text) => text is { Length: > 300 } ? text[..300] : text;
}
