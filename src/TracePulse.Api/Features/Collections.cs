using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.ApiTests;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Features;

public sealed record CollectionInput([Required, StringLength(80, MinimumLength = 1)] string Name, [Required, MinLength(1, ErrorMessage = "Keep at least one environment."), MaxLength(5)] ApiEnvironment[] Environments,
    [Required, MinLength(1, ErrorMessage = "Add at least one request."), MaxLength(OpenApiImport.Most)] ApiStep[] Steps);
public sealed record RunSummary(Guid Id, DateTime StartedAt, string Environment, int Passed, int Failed, int DurationMs);
public sealed record CollectionRow(Guid Id, string Name, int Steps, RunSummary? LastRun);
public sealed record CollectionView(Guid Id, string Name, ApiEnvironment[] Environments, ApiStep[] Steps, IReadOnlyList<RunSummary> Runs);
public sealed record RunView(RunSummary Run, StepResult[] Results);
public sealed record RunInput([StringLength(40)] string? Environment);
public sealed record ImportInput([StringLength(2000)] string? Url, [StringLength(2_000_000)] string? Text);

public static class Collections
{
    private const int Most = 10, MostBytes = 2_000_000;

    public static void MapCollections(this RouteGroupBuilder api)
    {
        var collections = api.MapGroup("/collections").WithTags("API tests");
        collections.MapGet("/", async (ClaimsPrincipal who, AppDb db, CancellationToken cancel) => (await db.ApiCollections.AsNoTracking().Where(x => x.TeamId == who.Team()).OrderBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.Requests, Last = db.ApiRuns.Where(r => r.CollectionId == x.Id).OrderByDescending(r => r.StartedAt).Select(r => new RunSummary(r.Id, r.StartedAt, r.Environment, r.Passed, r.Failed, r.DurationMs)).FirstOrDefault() }).ToListAsync(cancel))
            .Select(x => new CollectionRow(x.Id, x.Name, JsonDocument.Parse(x.Requests).RootElement.GetArrayLength(), x.Last)));
        collections.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, CollectionBox box, CancellationToken cancel) =>
        {
            if (await Own(db, who, id).AsNoTracking().FirstOrDefaultAsync(cancel) is not { } found) return Results.NotFound();
            // A secret never leaves the server again. Null tells the page that there is one.
            ApiEnvironment[] environments = [.. box.Open(found).Select(x => x with { Variables = [.. x.Variables.Select(v => v.IsSecret ? v with { Value = null } : v)] })];
            return Results.Ok(new CollectionView(found.Id, found.Name, environments, CollectionBox.Steps(found), await db.ApiRuns.Where(x => x.CollectionId == id).OrderByDescending(x => x.StartedAt).Take(20)
                .Select(x => new RunSummary(x.Id, x.StartedAt, x.Environment, x.Passed, x.Failed, x.DurationMs)).ToListAsync(cancel)));
        });
        collections.MapPost("/", async (CollectionInput input, ClaimsPrincipal who, AppDb db, CollectionBox box, TimeProvider clock, CancellationToken cancel) =>
        {
            if (Check(input) is { } wrong) return wrong;
            if (await db.ApiCollections.CountAsync(x => x.TeamId == who.Team(), cancel) >= Most) return Results.Problem($"A team can have {Most} collections.", statusCode: 409);
            var now = clock.GetUtcNow().UtcDateTime;
            var made = new ApiCollection { TeamId = who.Team(), Name = input.Name.Trim(), Environments = box.Close(input.Environments), Requests = JsonSerializer.Serialize(input.Steps, CollectionBox.Json), CreatedAt = now };
            db.ApiCollections.Add(made);
            db.Audit(who, $"Created the API tests {made.Name}", now);
            await db.SaveChangesAsync(cancel);
            return Results.Created($"/api/collections/{made.Id}", new { made.Id });
        });
        collections.MapPut("/{id:guid}", async (Guid id, CollectionInput input, ClaimsPrincipal who, AppDb db, CollectionBox box, TimeProvider clock, CancellationToken cancel) =>
        {
            if (Check(input) is { } wrong) return wrong;
            if (await Own(db, who, id).FirstOrDefaultAsync(cancel) is not { } found) return Results.NotFound();
            var before = box.Open(found).SelectMany(x => x.Variables.Where(v => v.IsSecret).Select(v => (Key: (x.Name, v.Name), v.Value))).DistinctBy(x => x.Key).ToDictionary(x => x.Key, x => x.Value);
            found.Name = input.Name.Trim();
            found.Environments = box.Close([.. input.Environments.Select(x => x with { Variables = [.. x.Variables.Select(v => v is { IsSecret: true, Value: null } ? v with { Value = before.GetValueOrDefault((x.Name, v.Name)) } : v)] })]);
            found.Requests = JsonSerializer.Serialize(input.Steps, CollectionBox.Json);
            db.Audit(who, $"Changed the API tests {found.Name}", clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        });
        collections.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            if (await Own(db, who, id).FirstOrDefaultAsync(cancel) is not { } found) return Results.NotFound();
            db.Remove(found);
            db.Audit(who, $"Deleted the API tests {found.Name}", clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancel);
            return Results.NoContent();
        });
        collections.MapPost("/{id:guid}/run", async (Guid id, RunInput input, ClaimsPrincipal who, AppDb db, ApiRunner runner, CancellationToken cancel) =>
            await Own(db, who, id).AsNoTracking().FirstOrDefaultAsync(cancel) is { } found ? Results.Ok(View(await runner.RunAsync(found, input.Environment, cancel))) : Results.NotFound()).RequireRateLimiting("run");
        collections.MapGet("/runs/{id:guid}", async (Guid id, ClaimsPrincipal who, AppDb db, CancellationToken cancel) =>
            await db.ApiRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Collection!.TeamId == who.Team(), cancel) is { } run ? Results.Ok(View(run)) : Results.NotFound());
        collections.MapPost("/import", Import).RequireRateLimiting("run").WithMetadata(new RequestSizeLimitAttribute(5_000_000));
    }

    private sealed class RequestSizeLimitAttribute(long bytes) : Attribute, Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata { public long? MaxRequestBodySize => bytes; }

    private static IQueryable<ApiCollection> Own(AppDb db, ClaimsPrincipal who, Guid id) => db.ApiCollections.Where(x => x.Id == id && x.TeamId == who.Team());

    private static RunView View(ApiRun run) => new(new(run.Id, run.StartedAt, run.Environment, run.Passed, run.Failed, run.DurationMs), JsonSerializer.Deserialize<StepResult[]>(run.Results, CollectionBox.Json)!);

    private static IResult? Check(CollectionInput input) =>
        input.Environments.DistinctBy(x => x.Name).Count() != input.Environments.Length ? Problems.Field("environments", "Two environments have the same name.")
        : input.Environments.Any(x => x.Variables.DistinctBy(v => v.Name).Count() != x.Variables.Length) ? Problems.Field("environments", "Two variables have the same name.")
        : input.Environments.FirstOrDefault(x => !x.BaseUrl.StartsWith("http://") && !x.BaseUrl.StartsWith("https://")) is { } wrong ? Problems.Field("environments", $"The address of {wrong.Name} has to start with https:// or http://")
        : null;

    /// <summary>Only makes a proposal. The page shows it, and nothing is saved before the person agrees.</summary>
    private static async Task<IResult> Import(ImportInput input, AddressGuard guard, CancellationToken cancel)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(input.Text)) return Results.Ok(OpenApiImport.Read(input.Text, null));
            var url = input.Url?.Trim() ?? "";
            if (!Addresses.IsUsable(url, guard)) return Problems.Field("url", "Enter a public address that starts with https:// or http://");
            using var handler = new SocketsHttpHandler { ConnectCallback = guard.ConnectAsync, MaxAutomaticRedirections = 5, UseProxy = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MostBytes };
            return Results.Ok(OpenApiImport.Read(Encoding.UTF8.GetString(await client.GetByteArrayAsync(url, cancel)).TrimStart('\uFEFF'), url));
        }
        catch (FormatException problem) { return Problems.Field(string.IsNullOrWhiteSpace(input.Text) ? "url" : "text", problem.Message); }
        catch (Exception problem) when (problem is HttpRequestException or IOException or TaskCanceledException && !cancel.IsCancellationRequested) { return Problems.Field("url", $"It could not be loaded. {HttpProbe.Explain(problem)}."); }
    }
}
