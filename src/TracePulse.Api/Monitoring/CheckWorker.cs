using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;

namespace TracePulse.Api.Monitoring;

/// <summary>Looks every few seconds for monitors whose time has come, and checks many of them at once.</summary>
public sealed class CheckWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<CheckWorker> log) : BackgroundService
{
    private const int AtOnce = 20;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Pause, clock);
        do
        {
            try
            {
                var due = await ClaimAsync(stop);
                await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop }, CheckAsync);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception problem) { log.LogError(problem, "Looking for due monitors failed"); }
        }
        while (await timer.WaitForNextTickAsync(stop).AsTask().ContinueWith(task => task.IsCompletedSuccessfully && task.Result, CancellationToken.None));
    }

    /// <summary>
    /// Takes due monitors and moves their next check, in one statement. With "skip locked", several servers can do
    /// this at the same time and never take the same one. If a server stops in between, the next interval checks again.
    /// </summary>
    private async Task<List<Guid>> ClaimAsync(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Database.SqlQuery<Guid>($"""
            update monitors set next_check_at = {now} + make_interval(secs => interval_seconds)
            where id in (select id from monitors where not is_paused and next_check_at <= {now} order by next_check_at limit 200 for update skip locked)
            returning id
            """).ToListAsync(cancel);
    }

    private async ValueTask CheckAsync(Guid monitorId, CancellationToken cancel)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<CheckService>().RunAsync(monitorId, cancel);
        }
        // Somebody can delete a monitor while it is being checked. One problem must never stop the others.
        catch (Exception problem) when (!cancel.IsCancellationRequested) { log.LogWarning(problem, "The check of {MonitorId} could not be saved", monitorId); }
    }
}
