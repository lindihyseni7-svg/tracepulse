using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;

namespace TracePulse.Api.Monitoring;

/// <summary>Deletes single checks after 30 days, days after 90, and demo accounts after one.</summary>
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
        await db.Users.Where(x => x.IsDemo && x.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync(cancel);
    }
}
