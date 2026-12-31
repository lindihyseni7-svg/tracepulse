using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Features;

public sealed record IncidentView(Guid Id, Guid? MonitorId, string Subject, string? Service, DateTime StartedAt, DateTime? ResolvedAt, string Cause, DateTime? AcknowledgedAt, string? Assignee);
public sealed record IncidentStepView(DateTime At, IncidentStep Step, string? Who, string? Text);
public sealed record AlertView(AlertChannel Channel, bool Recovered, DateTime? SentAt, DateTime? NextAttemptAt, string? LastError);
public sealed record Suspect(string Service, string Name, string? Target, string? Error, int Traces, int OfTraces, string TraceId, IReadOnlyList<PathStep> Path);
public sealed record PathStep(string Service, string Name, string? Target, double DurationMs, bool IsError);
public sealed record Affected(string Service, int Requests, int Errors);
public sealed record ReleaseView(string Service, string Version, DateTime FirstSeenAt);
public sealed record FailedCheck(DateTime CheckedAt, string? Error, string? TraceId);
public sealed record IncidentDetail(IncidentView Incident, Guid? AssigneeId, IReadOnlyList<IncidentStepView> Steps, IReadOnlyList<AlertView> Alerts, IReadOnlyList<Suspect> Suspects,
    IReadOnlyList<Affected> Affected, IReadOnlyList<ReleaseView> Releases, IReadOnlyList<FailedCheck> Checks);

public sealed record AssignInput(Guid? UserId);
public sealed record NoteInput([Required, StringLength(1000, MinimumLength = 1)] string Text);
public sealed record ResolveInput([StringLength(1000)] string? Text);

public static class Incidents
{
    public static void MapIncidents(this RouteGroupBuilder api)
    {
        var incidents = api.MapGroup("/incidents").WithTags("Incidents");
        incidents.MapGet("/", async (Guid? monitorId, string? service, ClaimsPrincipal who, AppDb db, CancellationToken cancel) => await db.Incidents
            .Where(x => x.TeamId == who.Team() && (monitorId == null || x.MonitorId == monitorId) && (service == null || x.Service == service || x.Monitor!.Service == service))
            .OrderByDescending(x => x.ResolvedAt == null).ThenByDescending(x => x.StartedAt).Take(100).Select(View).ToListAsync(cancel));
        incidents.MapGet("/{id:guid}", Read);
        incidents.MapPost("/{id:guid}/acknowledge", (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) => ChangeAsync(id, who, db, cancel, incident =>
        {
            if (incident.AcknowledgedAt is not null) return;
            incident.AcknowledgedAt = clock.GetUtcNow().UtcDateTime;
            incident.AssigneeId ??= who.Id();
            Add(db, incident, IncidentStep.Acknowledged, who, null, clock);
        }));
        incidents.MapPost("/{id:guid}/assign", async (Guid id, AssignInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var person = input.UserId is { } userId ? await db.Users.Where(x => x.Id == userId && x.TeamId == who.Team()).Select(x => x.Name).FirstOrDefaultAsync(cancel) : null;
            if (input.UserId is not null && person is null) return Problems.Field("userId", "This person is not in the team.");
            return await ChangeAsync(id, who, db, cancel, incident =>
            {
                if (incident.AssigneeId == input.UserId) return;
                incident.AssigneeId = input.UserId;
                Add(db, incident, IncidentStep.Assigned, who, person ?? "nobody", clock);
            });
        });
        incidents.MapPost("/{id:guid}/notes", (Guid id, NoteInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
            ChangeAsync(id, who, db, cancel, incident => Add(db, incident, IncidentStep.Note, who, input.Text.Trim(), clock), alsoClosed: true));
        incidents.MapPost("/{id:guid}/resolve", Resolve);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Incident, IncidentView>> View =
        x => new(x.Id, x.MonitorId, x.Monitor != null ? x.Monitor.Name : x.Service!, x.Service ?? x.Monitor!.Service, x.StartedAt, x.ResolvedAt, x.Cause, x.AcknowledgedAt, x.Assignee!.Name);

    private static void Add(AppDb db, Incident incident, IncidentStep step, ClaimsPrincipal who, string? text, TimeProvider clock) =>
        db.IncidentEvents.Add(new() { IncidentId = incident.Id, At = clock.GetUtcNow().UtcDateTime, Step = step, Who = who.Name(), Text = text });

    private static async Task<IResult> ChangeAsync(Guid id, ClaimsPrincipal who, AppDb db, CancellationToken cancel, Action<Incident> change, bool alsoClosed = false)
    {
        if (await db.Incidents.FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team(), cancel) is not { } incident) return Results.NotFound();
        if (incident.ResolvedAt is not null && !alsoClosed) return Results.Problem("This incident is already closed.", statusCode: 409);
        change(incident);
        await db.SaveChangesAsync(cancel);
        return Results.NoContent();
    }

    private static async Task<IResult> Resolve(Guid id, ResolveInput input, ClaimsPrincipal who, AppDb db, IncidentDesk desk, TimeProvider clock, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var incident = (await db.Incidents.FromSql($"select * from incidents where id = {id} and team_id = {who.Team()} for update").ToListAsync(cancel)).FirstOrDefault();
        if (incident is null) return Results.NotFound();
        if (incident.ResolvedAt is not null) return Results.Problem("This incident is already closed.", statusCode: 409);
        await desk.ResolveAsync(incident, who.Name(), string.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim(), now, cancel);
        // The monitor starts from the beginning: when it still fails, two more checks open a new incident.
        if (incident.MonitorId is { } monitorId)
            await db.Monitors.Where(x => x.Id == monitorId).ExecuteUpdateAsync(x => x.SetProperty(m => m.State, MonitorState.Pending).SetProperty(m => m.Failures, 0).SetProperty(m => m.FailingSince, (DateTime?)null), cancel);
        db.Audit(who, $"Closed an incident by hand: {incident.Cause}", now);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return Results.NoContent();
    }

    private static async Task<IResult> Read(Guid id, ClaimsPrincipal who, AppDb db, ServiceWatch watch, TimeProvider clock, CancellationToken cancel)
    {
        var team = who.Team();
        if (await db.Incidents.Where(x => x.Id == id && x.TeamId == team).Select(View).FirstOrDefaultAsync(cancel) is not { } incident) return Results.NotFound();
        var steps = await db.IncidentEvents.Where(x => x.IncidentId == id).OrderBy(x => x.At).ThenBy(x => x.Id).Select(x => new IncidentStepView(x.At, x.Step, x.Who, x.Text)).ToListAsync(cancel);
        var alerts = await db.Alerts.Where(x => x.IncidentId == id).OrderBy(x => x.Id).Select(x => new AlertView(x.Channel, x.Recovered, x.SentAt, x.NextAttemptAt, x.LastError)).ToListAsync(cancel);
        var assignee = await db.Incidents.Where(x => x.Id == id).Select(x => x.AssigneeId).FirstAsync(cancel);

        var from = incident.StartedAt.AddMinutes(-5);
        var to = new[] { incident.ResolvedAt ?? clock.GetUtcNow().UtcDateTime, incident.StartedAt.AddHours(2) }.Min();
        var checks = incident.MonitorId is null ? [] : await db.CheckResults.Where(x => x.MonitorId == incident.MonitorId && !x.IsUp && x.CheckedAt >= incident.StartedAt && x.CheckedAt <= to)
            .OrderByDescending(x => x.CheckedAt).Take(5).Select(x => new FailedCheck(x.CheckedAt, x.Error, x.TraceId != null && db.Spans.Any(s => s.TeamId == team && s.TraceId == x.TraceId) ? x.TraceId : null)).ToListAsync(cancel);

        List<Suspect> suspects = [];
        List<Affected> affected = [];
        List<ReleaseView> releases = [];
        if (incident.Service is { } service)
        {
            var traces = await watch.TracesAsync(team, service, from, failed: true, cancel, to);
            var origins = traces.Select(trace => (Trace: trace, Step: Origin.OfError(trace))).Where(x => x.Step is not null).ToList();
            suspects = [.. origins.GroupBy(x => (x.Step!.Service, x.Step.Name, x.Step.Error)).OrderByDescending(x => x.Count()).ThenBy(x => x.Key.Name, StringComparer.Ordinal).Take(3).Select(group =>
            {
                var (trace, step) = group.First();
                return new Suspect(step!.Service, step.Name, step.Target, step.Error, group.Count(), origins.Count, step.TraceId,
                    [.. Origin.PathTo(step, trace).Select(x => new PathStep(x.Service, x.Name, x.Target, x.DurationMs, x.IsError))]);
            })];
            affected = await db.Database.SqlQuery<Affected>($"""
                select service, count(*)::int as requests, (count(*) filter (where is_error))::int as errors from spans
                where team_id = {team} and is_entry and started_at between {from} and {to} group by service having count(*) filter (where is_error) > 0 order by 3 desc, 1
                """).ToListAsync(cancel);
            string[] names = [.. affected.Select(x => x.Service).Append(service)];
            releases = await db.Releases.Where(x => x.TeamId == team && names.Contains(x.Service) && x.FirstSeenAt >= incident.StartedAt.AddHours(-2) && x.FirstSeenAt <= to
                    && db.Releases.Any(y => y.TeamId == team && y.Service == x.Service && y.FirstSeenAt < x.FirstSeenAt))
                .OrderByDescending(x => x.FirstSeenAt).Select(x => new ReleaseView(x.Service, x.Version, x.FirstSeenAt)).ToListAsync(cancel);
        }
        return Results.Ok(new IncidentDetail(incident, assignee, steps, alerts, suspects, affected, releases, checks));
    }
}
