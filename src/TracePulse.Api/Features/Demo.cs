using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using TracePulse.Api.ApiTests;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Features;

/// <summary>
/// A temporary account to look around without signing up. Its history is made up, and the app says so.
/// The checks that follow are real.
/// </summary>
public sealed class Demo(AppDb db, TelemetryStore store, CollectionBox box, TimeProvider clock)
{
    private const int MostAccounts = 30;

    private sealed record Example(string Name, string Url, int? Expected, int UsualMs, int Seed, bool IsDown, MonitorKind Kind = MonitorKind.Http, string? Service = null);
    private static readonly Example[] Examples =
    [
        new("Company website", "https://example.com/", null, 90, 1, false),
        new("GitHub status API", "https://www.githubstatus.com/api/v2/status.json", null, 180, 2, false),
        // This page does not exist, so everybody can see what an incident looks like.
        new("Checkout page", "https://example.com/checkout", 200, 240, 3, true, Service: "storefront"),
        new("Certificate of example.com", "example.com", null, 60, 4, false, MonitorKind.Certificate),
        new("Name example.com", "example.com", null, 18, 5, false, MonitorKind.Dns),
        new("Nightly backup", "", null, 0, 6, false, MonitorKind.Heartbeat),
    ];

    /// <param name="home">The address of this app. The example tests call its own public API.</param>
    public async Task<User?> CreateAsync(string home, CancellationToken cancel)
    {
        if (await db.Teams.CountAsync(x => x.IsDemo, cancel) >= MostAccounts) return null;
        var now = clock.GetUtcNow().UtcDateTime;
        var id = Guid.CreateVersion7();
        var team = new Team { Id = id, Name = "Example Shop", IsDemo = true, CreatedAt = now };
        var user = new User { Name = "Demo", Email = $"{id:n}@demo.invalid", IsDemo = true, CreatedAt = now, TeamId = id, Team = team };
        var page = new StatusPage { TeamId = id, Slug = $"demo-{Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()[..5])}", Title = "Example Shop status", Description = "The services of a shop that does not exist.", CreatedAt = now };
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        db.Add(team);
        db.Add(user);
        db.Add(page);
        List<Monitor> monitors = [];
        foreach (var example in Examples)
        {
            var monitor = new Monitor
            {
                TeamId = id, Kind = example.Kind, Name = example.Name, Url = example.Url, ExpectedStatus = example.Expected, Service = example.Service, CreatedAt = now.AddDays(-90), NextCheckAt = now,
                RecordType = example.Kind == MonitorKind.Dns ? "A" : null, IntervalSeconds = example.Kind switch { MonitorKind.Certificate or MonitorKind.Heartbeat => 86_400, _ => 300 },
                BeatToken = example.Kind == MonitorKind.Heartbeat ? Secrets.Make("") : null,
            };
            db.Add(monitor);
            monitors.Add(monitor);
            if (example.Kind == MonitorKind.Http) page.Monitors.Add(monitor);
            AddHistory(monitor, example, now);
        }
        var works = new Maintenance { TeamId = id, Title = "Move the shop to a new database", StartsAt = now.Date.AddDays(2).AddHours(22), EndsAt = now.Date.AddDays(3).AddHours(1) };
        works.Monitors.Add(monitors[0]);
        db.Add(works);
        AddGoals(id, monitors[0], now);
        db.Add(OwnTests(id, home, page, now));
        var (spans, logs) = Traces(now);
        var charges = spans.Where(x => x is { Service: "payments", IsEntry: true } && x.StartedAt > now.AddMinutes(-ProblemMinutes) && x.StartedAt < now.AddMinutes(5 - ProblemMinutes)).ToList();
        var cause = $"{charges.Count(x => x.IsError) * 100 / Math.Max(1, charges.Count)}% of the requests fail. It begins at \"POST /charge\": No answer from the bank within 3000 ms";
        db.Add(new Incident { TeamId = id, Service = "payments", StartedAt = now.AddMinutes(1 - ProblemMinutes), Cause = cause, Events = { new() { At = now.AddMinutes(4 - ProblemMinutes), Step = IncidentStep.Opened, Text = cause } } });
        await db.SaveChangesAsync(cancel);
        await store.SaveAsync(id, spans, cancel);
        await store.SaveAsync(id, logs, cancel);
        AddDays(id, now);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        // PostgreSQL knows nothing about this team yet and would plan its queries badly for the first minute.
        await db.Database.ExecuteSqlAsync($"analyze spans", cancel);
        return user;
    }

    private const int ProblemMinutes = 47;

    /// <summary>A day of requests, more of them in the last hour. The new version of payments begins 52 minutes ago.</summary>
    private static (List<SpanInput>, List<LogInput>) Traces(DateTime now)
    {
        var random = new Random(7);
        var shop = new ExampleShop(random);
        for (var at = now.AddHours(-23.5); at < now.AddSeconds(-5); at = at.AddMinutes((at < now.AddMinutes(-70) ? 5.0 : 0.38) * (0.4 + random.NextDouble() * 1.2)))
            shop.Add(at, shop.AnyVisit(), at > now.AddMinutes(-52) ? "2.4.1" : "2.4.0", at > now.AddMinutes(-ProblemMinutes));
        return shop.Take();
    }

    /// <summary>One sum for each day of the last month, so the goals have something to look back on.</summary>
    private void AddDays(Guid team, DateTime now)
    {
        var random = new Random(11);
        for (var day = 2; day < 30; day++)
            foreach (var service in ExampleShop.Services)
            {
                var requests = random.Next(260, 420);
                var errors = random.Next(9) == 0 ? random.Next(3, 9) : random.Next(3) / 2;
                var good = requests - errors;
                db.ServiceHours.Add(new() { TeamId = team, Service = service, Hour = now.Date.AddDays(-day).AddHours(12), Requests = requests, Errors = errors, Within = [.. new[] { 0.52, 0.74, 0.93, 0.975, 0.992, 0.999, 1.0 }.Select(x => (int)(good * x))] });
            }
    }

    private void AddGoals(Guid team, Monitor website, DateTime now)
    {
        db.Goals.Add(new() { TeamId = team, Name = "Payments go through", Service = "payments", Target = 99, Days = 30 });
        db.Goals.Add(new() { TeamId = team, Name = "The shop answers fast", Kind = GoalKind.Fast, Service = "storefront", WithinMs = 500, Target = 95, Days = 30 });
        db.Goals.Add(new() { TeamId = team, Name = "The website can be reached", MonitorId = website.Id, Target = 99.5, Days = 30 });
        db.AuditEntries.Add(new() { TeamId = team, At = now, Who = "Demo", Text = "Created the team" });
    }

    /// <summary>Real tests against the public API of this app, so the demo needs no other server.</summary>
    private ApiCollection OwnTests(Guid team, string home, StatusPage page, DateTime now)
    {
        ApiExpect Status(string code) => new("status", null, "is", code);
        ApiStep[] steps =
        [
            new("The app is healthy", "GET", "/health", [], null, [Status("200"), new("json", "status", "is", "ok"), new("time", null, "below", "2000")], []),
            new("Read the public status page", "GET", "/api/public/status/{{page}}", [], null, [Status("200"), new("json", "title", "is", page.Title), new("header", "content-type", "contains", "json")], [new("firstMonitor", "monitors[0].name")]),
            new("The page has the monitor that was read before", "GET", "/api/public/status/{{page}}", [], null, [new("text", null, "contains", "{{firstMonitor}}")], []),
            new("A page that does not exist is not found", "GET", "/api/public/status/nothing-here", [], null, [Status("404")], []),
        ];
        return new() { TeamId = team, Name = "TracePulse API", Environments = box.Close([new("This app", home, [new("page", page.Slug, false)])]), Requests = JsonSerializer.Serialize(steps, CollectionBox.Json), CreatedAt = now };
    }

    /// <summary>Two minutes of new example requests, either good ones or with the slow bank.</summary>
    public async Task<int> AddTrafficAsync(Guid team, bool bankIsSlow, CancellationToken cancel)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var random = new Random();
        var shop = new ExampleShop(random);
        for (var index = 0; index < 60; index++) shop.Add(now.AddSeconds(-6 - random.NextDouble() * 100), index < 36 ? ExampleShop.Visit.Checkout : shop.AnyVisit(), bankIsSlow ? "2.5.0" : "2.4.2", bankIsSlow);
        var (spans, logs) = shop.Take();
        if (!await store.TakeAsync(team, spans.Count + logs.Count, cancel)) return 0;
        await store.SaveAsync(team, spans, cancel);
        await store.SaveAsync(team, logs, cancel);
        return 60;
    }

    private void AddHistory(Monitor monitor, Example example, DateTime now)
    {
        void AddIncident(DateTime start, DateTime? end, string cause)
        {
            var incident = new Incident { TeamId = monitor.TeamId, MonitorId = monitor.Id, StartedAt = start, ResolvedAt = end, Cause = cause, Events = { new() { At = start.AddSeconds(30), Step = IncidentStep.Opened, Text = cause } } };
            if (end is { } at) incident.Events.Add(new() { At = at, Step = IncidentStep.Resolved, Text = "The check works again." });
            db.Add(incident);
        }
        if (example.Kind == MonitorKind.Heartbeat)
        {
            // It reported last night, so the next report is due tomorrow.
            var last = now.AddHours(-3);
            (monitor.State, monitor.LastBeatAt, monitor.LastCheckedAt, monitor.NextCheckAt) = (MonitorState.Up, last, last, last.AddSeconds(monitor.IntervalSeconds + monitor.GraceSeconds));
            for (var day = 0; day < 90; day++)
            {
                db.Add(new DailyStat { MonitorId = monitor.Id, Day = DateOnly.FromDateTime(last.AddDays(-day)), Checks = 1, Failed = 0 });
                if (day < 30) db.Add(new CheckResult { MonitorId = monitor.Id, CheckedAt = last.AddDays(-day), IsUp = true });
            }
            return;
        }
        var random = new Random(example.Seed);
        var today = now.Date;
        // Three short problems in 90 days, and one that is still open for the page that does not exist.
        List<(DateTime Start, DateTime End, string Cause)> problems =
        [
            .. (example.Kind == MonitorKind.Http ? new[] { 71, 38, 9 } : []).Select(daysAgo => (today.AddDays(-daysAgo - example.Seed).AddHours(random.Next(20)), random.Next(12, 150)))
                .Select(x => (x.Item1, x.Item1.AddMinutes(x.Item2), random.Next(2) == 0 ? "Answered with status 503" : "No answer within 10 seconds")),
        ];
        foreach (var (start, end, cause) in problems) AddIncident(start, end, cause);
        if (example.IsDown)
        {
            var start = now.AddMinutes(-47);
            problems.Add((start, DateTime.MaxValue, "Answered with status 404"));
            AddIncident(start, null, "Answered with status 404");
            (monitor.State, monitor.Failures, monitor.FailingSince, monitor.LastError, monitor.LastCheckedAt) = (MonitorState.Down, 10, start, "Answered with status 404", now.AddMinutes(-2));
        }

        for (var day = 0; day < 90; day++)
        {
            var from = today.AddDays(-day);
            var length = day == 0 ? now - from : TimeSpan.FromDays(1);
            var down = problems.Sum(x => Math.Max(0, (Min(x.End, from + length) - Max(x.Start, from)).TotalMinutes));
            var checks = Math.Max(1, (int)(length.TotalMinutes / 5));
            db.Add(new DailyStat { MonitorId = monitor.Id, Day = DateOnly.FromDateTime(from), Checks = checks, Failed = Math.Min(checks, (int)Math.Ceiling(down / 5)) });
        }

        // Every five minutes for the last day, and once an hour before that.
        for (var at = now.AddDays(-30); at < now; at += at < now.AddDays(-1) ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(5))
        {
            var problem = problems.FirstOrDefault(x => at >= x.Start && at < x.End);
            var busy = 1 + 0.35 * Math.Sin((at.TimeOfDay.TotalHours - 8) / 24 * 2 * Math.PI);
            var ms = (int)(example.UsualMs * busy * (0.85 + random.NextDouble() * 0.3) * (random.Next(60) == 0 ? 2.4 : 1));
            db.Add(new CheckResult { MonitorId = monitor.Id, CheckedAt = at, IsUp = problem.Cause is null, StatusCode = problem.Cause is null ? 200 : null, ResponseMs = ms, Error = problem.Cause });
        }
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}

public sealed record TrafficInput(bool BankIsSlow);

public static class DemoTraffic
{
    /// <summary>Lets a visitor break the example shop and repair it again. It goes the same way as real traces.</summary>
    public static void MapDemo(this RouteGroupBuilder api) => api.MapPost("/demo/traffic", async (TrafficInput input, ClaimsPrincipal who, Demo demo, ServiceWatch watch, CancellationToken cancel) =>
    {
        if (!who.IsDemo()) return Results.Problem("Only the demo has example requests.", statusCode: 403);
        if (await demo.AddTrafficAsync(who.Team(), input.BankIsSlow, cancel) == 0) return Results.Problem("The limit for today is used up.", statusCode: 409);
        await watch.LookAsync(who.Team(), cancel);
        return Results.NoContent();
    }).WithTags("Demo").RequireRateLimiting("run");
}
