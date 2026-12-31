using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.ApiTests;

/// <summary>Reads and writes a collection. Its variables can hold keys, so they are encrypted in the database.</summary>
public sealed class CollectionBox(IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("api-environments");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Close(ApiEnvironment[] environments) => protector.Protect(JsonSerializer.Serialize(environments, Json));
    public ApiEnvironment[] Open(ApiCollection collection) => JsonSerializer.Deserialize<ApiEnvironment[]>(protector.Unprotect(collection.Environments), Json)!;
    public static ApiStep[] Steps(ApiCollection collection) => JsonSerializer.Deserialize<ApiStep[]>(collection.Requests, Json)!;
}

/// <summary>Runs the requests of a collection one after the other. A failed one does not stop the others.</summary>
public sealed class ApiRunner(AppDb db, CollectionBox box, AddressGuard guard, TimeProvider clock)
{
    private const int MostBytes = 512 * 1024;
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(10), MostTotal = TimeSpan.FromSeconds(60);

    /// <summary>The same as a run by hand, but for a monitor.</summary>
    public async Task<ProbeResult?> CheckAsync(Guid collectionId, CancellationToken cancel)
    {
        if (await db.ApiCollections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == collectionId, cancel) is not { } collection) return null;
        var run = await RunAsync(collection, null, cancel);
        var bad = JsonSerializer.Deserialize<StepResult[]>(run.Results, CollectionBox.Json)!.FirstOrDefault(x => !x.Ok);
        return new(run.Failed == 0, null, run.DurationMs, bad is null ? null : $"{bad.Name}: {bad.Error ?? bad.Checks.Where(x => !x.Ok).Select(x => $"{x.Text}, but found {x.Found}").FirstOrDefault()}", TraceId: bad?.TraceId);
    }

    public async Task<ApiRun> RunAsync(ApiCollection collection, string? environmentName, CancellationToken cancel)
    {
        var environments = box.Open(collection);
        var environment = environments.FirstOrDefault(x => x.Name == environmentName) ?? environments[0];
        var values = environment.Variables.ToDictionary(x => x.Name, x => x.Value ?? "");
        string[] secrets = [.. environment.Variables.Where(x => x is { IsSecret: true, Value.Length: > 3 }).Select(x => x.Value!)];
        var started = clock.GetUtcNow().UtcDateTime;
        var watch = Stopwatch.StartNew();
        using var handler = new SocketsHttpHandler { ConnectCallback = guard.ConnectAsync, AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.All };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TracePulse/1.0");

        List<StepResult> results = [];
        foreach (var step in CollectionBox.Steps(collection))
        {
            var result = watch.Elapsed > MostTotal ? new(step.Name, step.Method, step.Path, null, 0, false, "Left out, because the run took more than a minute", [], null, "") : await RunAsync(client, environment, step, values, cancel);
            results.Add(result with { Url = Hide(result.Url)!, Body = Hide(result.Body), Error = Hide(result.Error), Checks = [.. result.Checks.Select(x => x with { Text = Hide(x.Text)!, Found = Hide(x.Found) })] });
        }
        var run = new ApiRun
        {
            CollectionId = collection.Id, StartedAt = started, Environment = environment.Name, DurationMs = (int)watch.ElapsedMilliseconds,
            Passed = results.Count(x => x.Ok), Failed = results.Count(x => !x.Ok), Results = JsonSerializer.Serialize(results, CollectionBox.Json).Replace("\\u0000", ""),
        };
        db.ApiRuns.Add(run);
        await db.SaveChangesAsync(cancel);
        return run;

        string? Hide(string? text) => secrets.Aggregate(text, (now, secret) => now?.Replace(secret, "•••"));
    }

    private static async Task<StepResult> RunAsync(HttpClient client, ApiEnvironment environment, ApiStep step, Dictionary<string, string> values, CancellationToken cancel)
    {
        string? trace = null;
        Stopwatch? watch = null;
        var path = Template.Fill(step.Path, values);
        var url = path.StartsWith("http://") || path.StartsWith("https://") ? path : $"{Template.Fill(environment.BaseUrl, values).TrimEnd('/')}/{path.TrimStart('/')}";
        var body = step.Body is { Length: > 0 } ? Template.Fill(step.Body, values) : null;
        var headers = step.Headers.Select(x => (x.Name, Value: Template.Fill(x.Value, values))).ToList();
        if ((Template.Missing(url) ?? (body is null ? null : Template.Missing(body)) ?? headers.Select(x => Template.Missing(x.Value)).FirstOrDefault(x => x is not null)) is { } missing) return Failed($"There is no value for {missing}");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https")) return Failed("This is not an address");

        using var request = new HttpRequestMessage(new HttpMethod(step.Method), target);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        foreach (var (name, value) in headers)
        {
            if (name.Equals("content-type", StringComparison.OrdinalIgnoreCase)) { if (request.Content is not null) { request.Content.Headers.Remove(name); request.Content.Headers.TryAddWithoutValidation(name, value); } }
            else request.Headers.TryAddWithoutValidation(name, value);
        }
        trace = TraceLink.Add(request);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(MostTime);
        watch = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[MostBytes];
            var length = await stream.ReadAtLeastAsync(buffer, MostBytes, throwOnEndOfStream: false, limit.Token);
            var ms = (int)watch.ElapsedMilliseconds;
            var text = Encoding.UTF8.GetString(buffer, 0, length).Replace("\0", "");
            JsonElement? json = null;
            try { json = JsonDocument.Parse(text).RootElement; } catch (JsonException) { }
            var status = (int)response.StatusCode;
            List<CheckedValue> checks = [.. step.Expect.Select(x => Expectation.Check(x with { Value = x.Value is null ? null : Template.Fill(x.Value, values) }, status, ms,
                name => response.Headers.TryGetValues(name, out var found) || response.Content.Headers.TryGetValues(name, out found) ? string.Join(", ", found) : null, text, json))];
            foreach (var keep in step.Keep)
            {
                if (json is { } root && JsonPath.Find(root, keep.Path) is { } value) values[keep.Name] = JsonPath.Text(value);
                else checks.Add(new($"{keep.Path} is kept as {keep.Name}", false, "nothing"));
            }
            // Without any expectation, an error status is still an error.
            if (step.Expect.Length == 0 && status >= 400) checks.Add(new("Status is below 400", false, status.ToString()));
            return new(step.Name, step.Method, url, status, ms, checks.All(x => x.Ok), null, checks, text.Length > 2000 ? text[..2000] + "…" : text, trace);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return Failed("No answer within 10 seconds"); }
        catch (Exception problem) when (problem is HttpRequestException or IOException) { return Failed(HttpProbe.Explain(problem)); }

        StepResult Failed(string error) => new(step.Name, step.Method, url, null, (int)(watch?.ElapsedMilliseconds ?? 0), false, error, [], null, trace ?? "");
    }
}
