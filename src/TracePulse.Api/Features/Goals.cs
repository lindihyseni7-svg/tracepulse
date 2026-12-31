using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Features;

public sealed record GoalInput(
    [Required, StringLength(80, MinimumLength = 1)] string Name, GoalKind Kind, Guid? MonitorId, [StringLength(100)] string? Service, int? WithinMs,
    [Range(50, 99.99)] double Target, [AllowedValues(7, 30, ErrorMessage = "Choose 7 or 30 days.")] int Days);
public sealed record GoalDay(DateOnly Day, long Total, long Bad);
/// <summary>The budget is how much may go wrong. BudgetLeft is 1 at the start, 0 when it is used up, and below that when the goal is missed.</summary>
public sealed record GoalView(Guid Id, string Name, GoalKind Kind, Guid? MonitorId, string? MonitorName, string? Service, int? WithinMs, double Target, int Days, long Total, long Bad, double? BudgetLeft, double? BurnRate, IReadOnlyList<GoalDay> History);

public static class Goals
{
    private const int Most = 20;
    private sealed record Sum(long Total, long Bad);

    public static void MapGoals(this RouteGroupBuilder api)
    {
        var goals = api.MapGroup("/goals").WithTags("Goals");
        goals.MapGet("/", async (ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            List<GoalView> views = [];
            foreach (var goal in await db.Goals.AsNoTracking().Include(x => x.Monitor).Where(x => x.TeamId == who.Team()).OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel)) views.Add(await ViewAsync(db, goal, now, cancel));
            return views;
        });
        goals.MapPost("/", async (GoalInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await db.Goals.CountAsync(x => x.TeamId == who.Team(), cancel) >= Most) return Results.Problem($"A team can have {Most} goals.", statusCode: 409);
            var goal = new Goal { TeamId = who.Team(), Name = "" };
            db.Goals.Add(goal);
            return await SaveAsync(goal, input, who, db, clock, cancel) ?? Results.Created($"/api/goals/{goal.Id}", new { goal.Id });
        });
        goals.MapPut("/{id:guid}", async (Guid id, GoalInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
            await db.Goals.FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team(), cancel) is { } goal ? await SaveAsync(goal, input, who, db, clock, cancel) ?? Results.NoContent() : Results.NotFound());
        goals.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, CancellationToken cancel) =>
            await db.Goals.Where(x => x.Id == id && x.TeamId == who.Team()).ExecuteDeleteAsync(cancel) == 1 ? Results.NoContent() : Results.NotFound());
    }

    private static async Task<IResult?> SaveAsync(Goal goal, GoalInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel)
    {
        if (input.MonitorId is null == input.Service is null) return Problems.Field("monitorId", "Choose one monitor or one service.");
        if (input.MonitorId is { } monitor && !await db.Monitors.AnyAsync(x => x.Id == monitor && x.TeamId == goal.TeamId, cancel)) return Problems.Field("monitorId", "This monitor does not exist any more.");
        if (input.Service is { } service && !await db.Services.AnyAsync(x => x.Name == service && x.TeamId == goal.TeamId, cancel)) return Problems.Field("monitorId", "This service has not sent anything yet.");
        if (input.Kind == GoalKind.Fast && !Keeping.Steps.Contains(input.WithinMs ?? 0)) return Problems.Field("withinMs", "Choose one of the offered times.");
        (goal.Name, goal.Kind, goal.MonitorId, goal.Service, goal.Target, goal.Days) = (input.Name.Trim(), input.Kind, input.MonitorId, input.Service, input.Target, input.Days);
        goal.WithinMs = input.Kind == GoalKind.Fast ? input.WithinMs : null;
        db.Audit(who, $"Saved the goal {goal.Name}", clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancel);
        return null;
    }

    private static async Task<GoalView> ViewAsync(AppDb db, Goal goal, DateTime now, CancellationToken cancel)
    {
        var first = DateOnly.FromDateTime(now).AddDays(1 - goal.Days);
        var from = first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var place = Array.IndexOf(Keeping.Steps, goal.WithinMs ?? 0) + 1;
        var within = goal.WithinMs ?? 0;
        var isFast = goal.Kind == GoalKind.Fast;
        var hourAgo = now.AddHours(-1);
        List<GoalDay> days;
        Sum recent;
        if (goal.Service is { } service)
        {
            days = await db.Database.SqlQuery<GoalDay>($"""
                select (hour at time zone 'UTC')::date as day, sum(requests) as total, sum(case when {isFast} then requests - within[{place}] else errors end) as bad
                from service_hours where team_id = {goal.TeamId} and service = {service} and hour >= {from} group by 1 order by 1
                """).ToListAsync(cancel);
            recent = (await db.Database.SqlQuery<Sum>($"""
                select count(*) as total, count(*) filter (where is_error or ({isFast} and duration_ms > {within})) as bad from spans
                where team_id = {goal.TeamId} and service = {service} and is_entry and started_at >= {hourAgo}
                """).ToListAsync(cancel)).First();
        }
        else
        {
            days = isFast
                ? await db.Database.SqlQuery<GoalDay>($"""
                    select (checked_at at time zone 'UTC')::date as day, count(*) as total, count(*) filter (where not is_up or response_ms > {within}) as bad
                    from check_results where monitor_id = {goal.MonitorId} and checked_at >= {from} group by 1 order by 1
                    """).ToListAsync(cancel)
                : await db.DailyStats.Where(x => x.MonitorId == goal.MonitorId && x.Day >= first).OrderBy(x => x.Day).Select(x => new GoalDay(x.Day, x.Checks, x.Failed)).ToListAsync(cancel);
            recent = (await db.Database.SqlQuery<Sum>($"""
                select count(*) as total, count(*) filter (where not is_up or ({isFast} and response_ms > {within})) as bad from check_results where monitor_id = {goal.MonitorId} and checked_at >= {hourAgo}
                """).ToListAsync(cancel)).First();
        }
        var (total, bad) = (days.Sum(x => x.Total), days.Sum(x => x.Bad));
        var allowed = 1 - goal.Target / 100;
        return new(goal.Id, goal.Name, goal.Kind, goal.MonitorId, goal.Monitor?.Name, goal.Service, goal.WithinMs, goal.Target, goal.Days, total, bad,
            total == 0 ? null : 1 - bad / (total * allowed), recent.Total == 0 ? null : (double)recent.Bad / recent.Total / allowed, days);
    }
}
