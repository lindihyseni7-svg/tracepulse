using System.Text;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Alerts;

/// <summary>Sends saved alerts. One that fails is tried again later, with a longer pause each time.</summary>
public sealed class AlertSender(AppDb db, Mailer mailer, AddressGuard guard, TimeProvider clock, ILogger<AlertSender> log)
{
    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];

    /// <summary>Returns false when nothing is waiting.</summary>
    public async Task<bool> SendNextAsync(CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        // Moves the next attempt first. If the server stops while sending, the alert is sent again, which is better than never.
        var id = (await db.Database.SqlQuery<Guid>($"""
            update alerts set next_attempt_at = {now.AddMinutes(2)}
            where id = (select id from alerts where next_attempt_at <= {now} order by next_attempt_at limit 1 for update skip locked)
            returning id
            """).ToListAsync(cancel)).FirstOrDefault();
        if (id == default) return false;

        var alert = await db.Alerts.Include(x => x.Incident!.Monitor).Include(x => x.Incident!.Team).Include(x => x.User).FirstAsync(x => x.Id == id, cancel);
        try
        {
            await SendAsync(alert, cancel);
            (alert.SentAt, alert.NextAttemptAt, alert.LastError) = (clock.GetUtcNow().UtcDateTime, null, null);
            db.IncidentEvents.Add(new() { IncidentId = alert.IncidentId, At = alert.SentAt.Value, Step = IncidentStep.Alerted, Text = alert.Channel == AlertChannel.Email ? $"Email to {alert.User?.Name}" : "Webhook" });
        }
        catch (Exception problem) when (!cancel.IsCancellationRequested)
        {
            log.LogWarning("Alert {AlertId} was not sent: {Reason}", id, problem.Message);
            alert.LastError = problem is HttpRequestException { StatusCode: { } status } ? $"Answered with status {(int)status}" : "Could not be delivered";
            alert.NextAttemptAt = alert.Attempts < Pauses.Length ? now + Pauses[alert.Attempts] : null;
            alert.Attempts++;
        }
        await db.SaveChangesAsync(cancel);
        db.ChangeTracker.Clear();
        return true;
    }

    private Task SendAsync(Alert alert, CancellationToken cancel)
    {
        // Without a person, they have left the team in the meantime.
        if (alert.Channel == AlertChannel.Email) return alert.User is null ? Task.CompletedTask : mailer.SendAsync(alert.User.Email, AlertText.Subject(alert), AlertText.Body(alert), cancel);
        // Switched off in the meantime.
        return alert.Incident!.Team!.WebhookUrl is { } url ? PostAsync(new Uri(url), AlertText.Json(alert, new Uri(url)), cancel) : Task.CompletedTask;
    }

    public async Task PostAsync(Uri target, string json, CancellationToken cancel)
    {
        using var handler = new SocketsHttpHandler { ConnectCallback = guard.ConnectAsync, AllowAutoRedirect = false, UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        using var response = await client.PostAsync(target, new StringContent(json, Encoding.UTF8, "application/json"), cancel);
        response.EnsureSuccessStatusCode();
    }
}

public sealed class AlertWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AlertWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<AlertSender>();
                while (await sender.SendNextAsync(stop)) { }
            }
            catch (Exception problem) when (!stop.IsCancellationRequested) { log.LogError(problem, "Sending alerts failed"); }
            catch (OperationCanceledException) { return; }
            await Task.Delay(TimeSpan.FromSeconds(3), clock, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}
