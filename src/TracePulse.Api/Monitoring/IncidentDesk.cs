using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;

namespace TracePulse.Api.Monitoring;

/// <summary>Opens and closes incidents, with their timeline and their alerts. The caller saves.</summary>
public sealed class IncidentDesk(AppDb db, IConfiguration configuration)
{
    public async Task OpenAsync(Incident incident, DateTime now, CancellationToken cancel)
    {
        incident.Events.Add(new() { At = now, Step = IncidentStep.Opened, Text = incident.Cause });
        db.Incidents.Add(incident);
        await AddAlertsAsync(incident, recovered: false, now, cancel);
    }

    public async Task ResolveAsync(Incident incident, string? who, string? text, DateTime now, CancellationToken cancel)
    {
        incident.ResolvedAt = now;
        db.IncidentEvents.Add(new() { IncidentId = incident.Id, At = now, Step = IncidentStep.Resolved, Who = who, Text = text });
        await AddAlertsAsync(incident, recovered: true, now, cancel);
    }

    /// <summary>True while planned work is going on for this monitor, or for everything.</summary>
    public Task<bool> IsPlannedAsync(Guid teamId, Guid? monitorId, DateTime now, CancellationToken cancel) =>
        db.Maintenances.AnyAsync(x => x.TeamId == teamId && x.StartsAt <= now && x.EndsAt > now && (x.Monitors.Count == 0 || x.Monitors.Any(m => m.Id == monitorId)), cancel);

    private async Task AddAlertsAsync(Incident incident, bool recovered, DateTime now, CancellationToken cancel)
    {
        var team = await db.Teams.AsNoTracking().Include(x => x.Members).FirstAsync(x => x.Id == incident.TeamId, cancel);
        if (team.IsDemo) return;
        if (configuration["Mail:Host"] is { Length: > 0 })
            foreach (var person in team.Members.Where(x => x is { EmailAlerts: true, EmailConfirmed: true }))
                db.Alerts.Add(new() { IncidentId = incident.Id, Channel = AlertChannel.Email, UserId = person.Id, Recovered = recovered, NextAttemptAt = now });
        if (team.WebhookUrl is { Length: > 0 })
            db.Alerts.Add(new() { IncidentId = incident.Id, Channel = AlertChannel.Webhook, Recovered = recovered, NextAttemptAt = now });
    }
}
