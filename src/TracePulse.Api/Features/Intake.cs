using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Api.Features;

/// <summary>
/// Takes traces and logs over OTLP/HTTP, the standard way of OpenTelemetry, in its binary form and as JSON.
/// Programs send here directly, so no other server is needed in between.
/// </summary>
public static class Intake
{
    private const int MostBytes = 4 * 1024 * 1024;
    public const string KeyHeader = "x-tracepulse-key";

    public static void MapIntake(this WebApplication app)
    {
        var intake = app.MapGroup("/v1").WithTags("OpenTelemetry").RequireRateLimiting("intake").DisableAntiforgery();
        intake.MapPost("/traces", (HttpContext http, AppDb db, TelemetryStore store, TimeProvider clock, CancellationToken cancel) =>
            TakeAsync(http, db, store, clock, Protobuf.ReadTraces, message =>
            {
                var (spans, broken) = Reading.Spans(message);
                var recent = spans.Where(x => store.IsRecent(x.StartedAt)).ToList();
                return (recent.Count, spans.Count - recent.Count + broken, team => store.SaveAsync(team, recent, cancel));
            }, "rejectedSpans", cancel));
        intake.MapPost("/logs", (HttpContext http, AppDb db, TelemetryStore store, TimeProvider clock, CancellationToken cancel) =>
            TakeAsync(http, db, store, clock, Protobuf.ReadLogs, message =>
            {
                var (logs, broken) = Reading.Logs(message);
                var recent = logs.Where(x => store.IsRecent(x.At)).ToList();
                return (recent.Count, logs.Count - recent.Count + broken, team => store.SaveAsync(team, recent, cancel));
            }, "rejectedLogRecords", cancel));
    }

    public static string HashOf(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private delegate JsonObject Binary(ReadOnlySpan<byte> data);

    private static async Task<IResult> TakeAsync(HttpContext http, AppDb db, TelemetryStore store, TimeProvider clock, Binary binary,
        Func<JsonObject, (int Good, int Bad, Func<Guid, Task> Save)> read, string rejectedName, CancellationToken cancel)
    {
        var secret = http.Request.Headers[KeyHeader].ToString() is { Length: > 0 } own ? own : http.Request.Headers.Authorization.ToString() is ['B' or 'b', 'e', 'a', 'r', 'e', 'r', ' ', .. var rest] ? rest : "";
        var hash = HashOf(secret.Trim());
        var now = clock.GetUtcNow().UtcDateTime;
        if (secret.Length == 0 || await db.IngestKeys.AsNoTracking().FirstOrDefaultAsync(x => x.Hash == hash, cancel) is not { } key) return Results.Problem($"Send a key in the header {KeyHeader}.", statusCode: 401);

        var isJson = http.Request.HasJsonContentType();
        if (!isJson && http.Request.ContentType?.StartsWith("application/x-protobuf") != true) return Results.Problem("Use application/x-protobuf or application/json.", statusCode: 415);
        // The limit also counts for what comes out of a compressed message.
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = MostBytes;
        JsonObject message;
        try
        {
            var data = await ReadAsync(http.Request.Body, cancel);
            message = isJson ? JsonNode.Parse(data)!.AsObject() : binary(data);
        }
        catch (Exception problem) when (problem is FormatException or JsonException or InvalidOperationException or InvalidDataException or NullReferenceException or ArgumentException) { return Results.Problem("This is not a message from OpenTelemetry.", statusCode: 400); }

        var (good, bad, save) = read(message);
        string? reason = bad > 0 ? "Some entries were broken, or older than 3 days." : null;
        if (good > 0)
        {
            if (await store.TakeAsync(key.TeamId, good, cancel)) await save(key.TeamId);
            else (bad, reason) = (bad + good, $"The limit of {store.MostPerDay} spans and logs for today is used up.");
        }
        if (key.LastUsedAt is null || key.LastUsedAt < now.AddMinutes(-1)) await db.IngestKeys.Where(x => x.Id == key.Id).ExecuteUpdateAsync(x => x.SetProperty(k => k.LastUsedAt, now), cancel);

        // The standard says: answer in the same form, and say with status 200 how much was not taken, so the sender does not repeat it.
        if (isJson) return Results.Json(bad == 0 ? new JsonObject() : new JsonObject { ["partialSuccess"] = new JsonObject { [rejectedName] = bad.ToString(), ["errorMessage"] = reason } });
        return Results.Bytes(bad == 0 ? [] : Protobuf.Rejected(bad, reason!), "application/x-protobuf");
    }

    private static async Task<byte[]> ReadAsync(Stream body, CancellationToken cancel)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        for (int length; (length = await body.ReadAsync(buffer, cancel)) > 0;)
        {
            if (memory.Length + length > MostBytes) throw new BadHttpRequestException("The message is too big.", 413);
            memory.Write(buffer, 0, length);
        }
        return memory.ToArray();
    }
}
