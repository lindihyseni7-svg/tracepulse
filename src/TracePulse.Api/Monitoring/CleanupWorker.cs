using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Monitoring;

/// <summary>Deletes spans and logs after 3 days, single checks after 30, sums after 90, and demo accounts after one.</summary>
public sealed class CleanupWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<CleanupWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await CleanAsync(scope.ServiceProvider.GetRequiredService<AppDb>(), clock.GetUtcNow().UtcDateTime, stop);
            }
            catch (Exception problem) when (!stop.IsCancellationRequested) { log.LogError(problem, "Cleaning up failed"); }
            await Task.Delay(TimeSpan.FromHours(1), clock, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    public static async Task CleanAsync(AppDb db, DateTime now, CancellationToken cancel)
    {
        await db.CheckResults.Where(x => x.CheckedAt < now.AddDays(-30)).ExecuteDeleteAsync(cancel);
        var oldest = DateOnly.FromDateTime(now).AddDays(-90);
        await db.DailyStats.Where(x => x.Day < oldest).ExecuteDeleteAsync(cancel);
        await db.Spans.Where(x => x.StartedAt < now - Keeping.Details).ExecuteDeleteAsync(cancel);
        await db.Logs.Where(x => x.At < now - Keeping.Details).ExecuteDeleteAsync(cancel);
        await db.ServiceHours.Where(x => x.Hour < now.AddDays(-90)).ExecuteDeleteAsync(cancel);
        await db.Releases.Where(x => x.FirstSeenAt < now.AddDays(-90) && db.Releases.Any(y => y.TeamId == x.TeamId && y.Service == x.Service && y.FirstSeenAt > x.FirstSeenAt)).ExecuteDeleteAsync(cancel);
        await db.ApiRuns.Where(x => x.StartedAt < now.AddDays(-30)).ExecuteDeleteAsync(cancel);
        await db.AuditEntries.Where(x => x.At < now.AddDays(-90)).ExecuteDeleteAsync(cancel);
        await db.Invites.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel);
        await db.Teams.Where(x => x.IsDemo && x.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync(cancel);
    }
}
