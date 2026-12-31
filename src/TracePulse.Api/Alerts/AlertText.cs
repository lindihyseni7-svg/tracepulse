using System.Text.Json;
using TracePulse.Api.Data;

namespace TracePulse.Api.Alerts;

/// <summary>What an alert says, for each place it can go to.</summary>
public static class AlertText
{
    public static string Subject(Alert alert) => alert.Recovered ? $"{Name(alert)} works again" : IsService(alert) ? $"{Name(alert)} has a problem" : $"{Name(alert)} is down";

    public static string Body(Alert alert)
    {
        var incident = alert.Incident!;
        var address = incident.Monitor is { Url.Length: > 0 } monitor ? $"\n{monitor.Url}" : "";
        return alert.Recovered && incident.ResolvedAt is { } end
            ? $"{Subject(alert)}.{address}\nIt took {Duration(end - incident.StartedAt)}."
            : $"{Subject(alert)}.{address}\n{incident.Cause}\nSince {incident.StartedAt:yyyy-MM-dd HH:mm} UTC.";
    }

    /// <summary>Discord and Slack each expect their own form. Every other address gets the single values.</summary>
    public static string Json(Alert alert, Uri target) => target.Host switch
    {
        "discord.com" or "discordapp.com" => JsonSerializer.Serialize(new { content = Body(alert), allowed_mentions = new { parse = Array.Empty<string>() } }),
        "hooks.slack.com" => JsonSerializer.Serialize(new { text = Body(alert).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") }),
        _ => JsonSerializer.Serialize(new
        {
            id = alert.Id, @event = $"{(IsService(alert) ? "service" : "monitor")}.{(alert.Recovered ? "recovered" : "down")}", monitor = alert.Incident!.Monitor?.Name, service = alert.Incident.Service,
            incidentId = alert.IncidentId, url = alert.Incident.Monitor?.Url,
            cause = alert.Incident.Cause, startedAt = alert.Incident.StartedAt, resolvedAt = alert.Incident.ResolvedAt,
        }),
    };

    public static string Duration(TimeSpan time) => time switch
    {
        { TotalMinutes: < 1 } => "less than a minute",
        { TotalHours: < 1 } => $"{(int)time.TotalMinutes} min",
        { TotalDays: < 1 } => $"{(int)time.TotalHours} h {time.Minutes} min",
        _ => $"{(int)time.TotalDays} d {time.Hours} h",
    };

    private static string Name(Alert alert) => alert.Incident!.Subject;
    private static bool IsService(Alert alert) => alert.Incident!.Monitor is null;
}
