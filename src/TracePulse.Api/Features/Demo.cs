using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Features;

/// <summary>
/// A temporary account to look around without signing up. Its history is made up, and the app says so.
/// The checks that follow are real.
/// </summary>
public sealed class Demo(AppDb db, TimeProvider clock)
{
    private const int MostAccounts = 50;

    private sealed record Example(string Name, string Url, int? Expected, int UsualMs, int Seed, bool IsDown);
    private static readonly Example[] Examples =
    [
        new("Company website", "https://example.com/", null, 90, 1, false),
        new("GitHub status API", "https://www.githubstatus.com/api/v2/status.json", null, 180, 2, false),
        // This page does not exist, so everybody can see what an incident looks like.
        new("Checkout page", "https://example.com/checkout", 200, 240, 3, true),
    ];

    public async Task<User?> CreateAsync(CancellationToken cancel)
    {
        if (await db.Users.CountAsync(x => x.IsDemo, cancel) >= MostAccounts) return null;
        var now = clock.GetUtcNow().UtcDateTime;
        var id = Guid.CreateVersion7();
        var user = new User { Id = id, Name = "Demo", Email = $"{id:n}@demo.invalid", IsDemo = true, CreatedAt = now };
        var page = new StatusPage { UserId = id, Slug = $"demo-{Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()[..5])}", Title = "Example Shop status", Description = "The services of a shop that does not exist.", CreatedAt = now };
        db.Add(user);
        db.Add(page);
        foreach (var example in Examples)
        {
            var monitor = new Monitor { UserId = id, Name = example.Name, Url = example.Url, ExpectedStatus = example.Expected, CreatedAt = now.AddDays(-90), NextCheckAt = now };
            db.Add(monitor);
            page.Monitors.Add(monitor);
            AddHistory(monitor, example, now);
        }
        await db.SaveChangesAsync(cancel);
        return user;
    }

    private void AddHistory(Monitor monitor, Example example, DateTime now)
    {
        var random = new Random(example.Seed);
        var today = now.Date;
        // Three short problems in 90 days, and one that is still open for the page that does not exist.
        List<(DateTime Start, DateTime End, string Cause)> problems =
        [
            .. new[] { 71, 38, 9 }.Select(daysAgo => (today.AddDays(-daysAgo - example.Seed).AddHours(random.Next(20)), random.Next(12, 150)))
                .Select(x => (x.Item1, x.Item1.AddMinutes(x.Item2), random.Next(2) == 0 ? "Answered with status 503" : "No answer within 10 seconds")),
        ];
        foreach (var (start, end, cause) in problems) db.Add(new Incident { MonitorId = monitor.Id, StartedAt = start, ResolvedAt = end, Cause = cause });
        if (example.IsDown)
        {
            var start = now.AddMinutes(-47);
            problems.Add((start, DateTime.MaxValue, "Answered with status 404"));
            db.Add(new Incident { MonitorId = monitor.Id, StartedAt = start, Cause = "Answered with status 404" });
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
