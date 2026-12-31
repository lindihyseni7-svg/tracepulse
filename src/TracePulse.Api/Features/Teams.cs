using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Features;

public sealed record TeamInput([Required, StringLength(80, MinimumLength = 1)] string Name);
public sealed record InviteInput(Role Role);
public sealed record RoleInput(Role Role);
public sealed record MemberView(Guid Id, string Name, string? Email, Role Role, DateTime CreatedAt);
public sealed record AuditView(DateTime At, string Who, string Text);
public sealed record TeamView(string Name, IReadOnlyList<MemberView> Members, IReadOnlyList<AuditView> Audit);
public sealed record KeyInput([Required, StringLength(80, MinimumLength = 1)] string Name);
public sealed record KeyView(Guid Id, string Name, string Ending, DateTime CreatedAt, DateTime? LastUsedAt);
public sealed record IntakeView(int Today, int MostPerDay, bool HasTraces, IReadOnlyList<KeyView> Keys);
public sealed record MaintenanceInput([Required, StringLength(120, MinimumLength = 1)] string Title, DateTime StartsAt, DateTime EndsAt, [Required, MaxLength(20)] Guid[] MonitorIds);
public sealed record MaintenanceView(Guid Id, string Title, DateTime StartsAt, DateTime EndsAt, IReadOnlyList<Guid> MonitorIds);

public static class Teams
{
    private const int MostMembers = 10, MostKeys = 5, MostWorks = 20;

    public static void MapTeams(this RouteGroupBuilder api)
    {
        var team = api.MapGroup("/team").WithTags("Team");
        team.MapGet("/", async (ClaimsPrincipal who, AppDb db, CancellationToken cancel) =>
        {
            var id = who.Team();
            var found = await db.Teams.AsNoTracking().FirstAsync(x => x.Id == id, cancel);
            return new TeamView(found.Name, await db.Users.Where(x => x.TeamId == id).OrderBy(x => x.CreatedAt).Select(x => new MemberView(x.Id, x.Name, x.IsDemo ? null : x.Email, x.Role, x.CreatedAt)).ToListAsync(cancel),
                await db.AuditEntries.Where(x => x.TeamId == id).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(50).Select(x => new AuditView(x.At, x.Who, x.Text)).ToListAsync(cancel));
        });
        team.MapPut("/", async (TeamInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            (await db.Teams.FirstAsync(x => x.Id == who.Team(), cancel)).Name = input.Name.Trim();
            db.Audit(who, $"Renamed the team to {input.Name.Trim()}", clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        }).RequireAuthorization("owner");
        team.MapPost("/invites", async (InviteInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (who.IsDemo()) return Results.Problem("The demo has no other members. Create an account to invite people.", statusCode: 403);
            if (await db.Users.CountAsync(x => x.TeamId == who.Team(), cancel) + await db.Invites.CountAsync(x => x.TeamId == who.Team(), cancel) >= MostMembers) return Results.Problem($"A team can have {MostMembers} people.", statusCode: 409);
            var now = clock.GetUtcNow().UtcDateTime;
            var secret = Secrets.Make("");
            db.Invites.Add(new() { TeamId = who.Team(), Hash = Intake.HashOf(secret), Role = input.Role, ExpiresAt = now.AddDays(3) });
            db.Audit(who, $"Invited somebody as {input.Role}", now);
            await db.SaveChangesAsync(cancel);
            return Results.Ok(new { path = $"/register#{secret}" });
        }).RequireAuthorization("owner");
        team.MapPut("/members/{id:guid}", (Guid id, RoleInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
            ChangeAsync(id, who, db, clock, input.Role != Role.Owner, cancel, person => { person.Role = input.Role; return $"Made {person.Name} {input.Role}"; })).RequireAuthorization("owner");
        team.MapDelete("/members/{id:guid}", (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
            ChangeAsync(id, who, db, clock, true, cancel, person => { db.Users.Remove(person); return $"Removed {person.Name} from the team"; })).RequireAuthorization("owner");

        var keys = api.MapGroup("/intake").WithTags("OpenTelemetry");
        keys.MapGet("/", async (ClaimsPrincipal who, AppDb db, TelemetryStore store, TimeProvider clock, CancellationToken cancel) =>
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var found = await db.Teams.AsNoTracking().FirstAsync(x => x.Id == who.Team(), cancel);
            return new IntakeView(found.IntakeDay == today ? found.IntakeCount : 0, store.MostPerDay, await db.Services.AnyAsync(x => x.TeamId == who.Team(), cancel),
                await db.IngestKeys.Where(x => x.TeamId == who.Team()).OrderBy(x => x.CreatedAt).Select(x => new KeyView(x.Id, x.Name, x.Ending, x.CreatedAt, x.LastUsedAt)).ToListAsync(cancel));
        });
        keys.MapPost("/keys", async (KeyInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await db.IngestKeys.CountAsync(x => x.TeamId == who.Team(), cancel) >= MostKeys) return Results.Problem($"A team can have {MostKeys} keys.", statusCode: 409);
            var now = clock.GetUtcNow().UtcDateTime;
            var secret = Secrets.Make("tp_");
            db.IngestKeys.Add(new() { TeamId = who.Team(), Name = input.Name.Trim(), Hash = Intake.HashOf(secret), Ending = secret[^4..], CreatedAt = now });
            db.Audit(who, $"Created the key {input.Name.Trim()}", now);
            await db.SaveChangesAsync(cancel);
            // The only time that the key can be read.
            return Results.Ok(new { key = secret });
        }).RequireAuthorization("owner");
        keys.MapDelete("/keys/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await db.IngestKeys.FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team(), cancel) is not { } key) return Results.NotFound();
            db.Remove(key);
            db.Audit(who, $"Deleted the key {key.Name}", clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        }).RequireAuthorization("owner");

        var works = api.MapGroup("/maintenance").WithTags("Maintenance");
        works.MapGet("/", async (ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var since = clock.GetUtcNow().UtcDateTime.AddDays(-7);
            return await db.Maintenances.Where(x => x.TeamId == who.Team() && x.EndsAt > since).OrderByDescending(x => x.StartsAt).Select(x => new MaintenanceView(x.Id, x.Title, x.StartsAt, x.EndsAt, x.Monitors.Select(m => m.Id).ToList())).ToListAsync(cancel);
        });
        works.MapPost("/", async (MaintenanceInput input, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var (now, from, to) = (clock.GetUtcNow().UtcDateTime, input.StartsAt.ToUniversalTime(), input.EndsAt.ToUniversalTime());
            if (to <= from || to <= now) return Problems.Field("endsAt", "The end has to be after the start and in the future.");
            if (to - from > TimeSpan.FromDays(7)) return Problems.Field("endsAt", "Planned work can take up to 7 days.");
            if (await db.Maintenances.CountAsync(x => x.TeamId == who.Team() && x.EndsAt > now, cancel) >= MostWorks) return Results.Problem($"A team can plan {MostWorks} at a time.", statusCode: 409);
            var monitors = await db.Monitors.Where(x => x.TeamId == who.Team() && input.MonitorIds.Contains(x.Id)).ToListAsync(cancel);
            if (monitors.Count != input.MonitorIds.Distinct().Count()) return Problems.Field("monitorIds", "One of the monitors does not exist any more.");
            var work = new Maintenance { TeamId = who.Team(), Title = input.Title.Trim(), StartsAt = from, EndsAt = to };
            work.Monitors.AddRange(monitors);
            db.Add(work);
            db.Audit(who, $"Planned maintenance: {work.Title}", now);
            await db.SaveChangesAsync(cancel);
            return Results.Created($"/api/maintenance/{work.Id}", new { work.Id });
        });
        // Work that has begun ends now, so its history stays right. Work in the future is deleted.
        works.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            if (await db.Maintenances.FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team() && x.EndsAt > now, cancel) is not { } work) return Results.NotFound();
            if (work.StartsAt > now) db.Remove(work); else work.EndsAt = now;
            db.Audit(who, $"Ended the maintenance: {work.Title}", now);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> ChangeAsync(Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, bool losesOwner, CancellationToken cancel, Func<User, string> change)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // The lock keeps two owners from removing each other at the same moment.
        await db.Database.ExecuteSqlAsync($"select 1 from teams where id = {who.Team()} for update", cancel);
        if (await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.TeamId == who.Team(), cancel) is not { } person) return Results.NotFound();
        if (losesOwner && person.Role == Role.Owner && !await db.Users.AnyAsync(x => x.TeamId == who.Team() && x.Role == Role.Owner && x.Id != id, cancel)) return Results.Problem("A team needs at least one owner.", statusCode: 409);
        db.Audit(who, change(person), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return Results.NoContent();
    }
}

public static class Secrets
{
    public static string Make(string start) => start + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}

public static class Audits
{
    /// <summary>Notes a change. It is saved together with the change itself.</summary>
    public static void Audit(this AppDb db, ClaimsPrincipal who, string text, DateTime now) =>
        db.AuditEntries.Add(new() { TeamId = who.Team(), Who = who.Name(), At = now, Text = text.Length > 300 ? text[..300] : text });
}
