using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using TracePulse.Api.Data;
using TracePulse.Api.Telemetry;

namespace TracePulse.Tests;

/// <summary>From a message of OpenTelemetry to the service that caused an incident.</summary>
public sealed class TraceTests : IAsyncLifetime
{
    private readonly TestApp app = new();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await app.DisposeAsync();

    [Fact]
    public async Task The_real_exporter_of_OpenTelemetry_can_send_here()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        // The exporter uses the real time.
        app.Clock.Pass(DateTime.UtcNow - app.Clock.Now);
        using var source = new ActivitySource("test-shop");
        using (var provider = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).ConfigureResource(x => x.AddService("shop", serviceVersion: "1.2.0"))
            .AddOtlpExporter(options =>
            {
                (options.Protocol, options.Endpoint, options.Headers) = (OtlpExportProtocol.HttpProtobuf, new("http://localhost/v1/traces"), $"x-tracepulse-key={key}");
                options.ExportProcessorType = ExportProcessorType.Simple;
                options.HttpClientFactory = () => new HttpClient(new Bridge(app.Server.CreateHandler()));
            }).Build())
        {
            using var request = source.StartActivity("GET /basket", ActivityKind.Server);
            using (var query = source.StartActivity("SELECT basket", ActivityKind.Client))
            {
                query!.SetTag("db.system.name", "postgresql");
                query.SetTag("db.password", "do-not-save");
                query.AddException(new TimeoutException("The database is gone"));
                query.SetStatus(ActivityStatusCode.Error, "The database is gone");
            }
            request!.SetTag("url.full", "https://shop.example/basket?token=do-not-save");
        }

        var trace = (await client.ReadAsync("/api/traces"))[0];
        Assert.Equal(("GET /basket", 2, 1), (trace.GetProperty("name").GetString(), trace.GetProperty("steps").GetInt32(), trace.GetProperty("errors").GetInt32()));
        var text = await client.GetStringAsync($"/api/traces/{trace.GetProperty("traceId").GetString()}");
        Assert.Contains("db:postgresql", text);
        Assert.Contains("The database is gone", text);
        Assert.Contains("TimeoutException", text);
        Assert.DoesNotContain("do-not-save", text);
        Assert.Equal("1.2.0", (await client.ReadAsync("/api/services/shop")).GetProperty("releases")[0].GetProperty("version").GetString());
        Assert.True((await client.ReadAsync("/api/intake")).GetProperty("hasTraces").GetBoolean());
    }

    [Fact]
    public async Task A_message_needs_a_key_and_the_right_form()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("{}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("{}", "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("{}", key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("{", key)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("[]", key)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await SendAsync("{}", key, "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("\n\u007fnot protobuf", key, "application/x-protobuf")).StatusCode);

        var id = (await client.ReadAsync("/api/intake")).GetProperty("keys")[0].GetProperty("id").GetString();
        (await client.DeleteAsync($"/api/intake/keys/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("{}", key)).StatusCode);

        Task<HttpResponseMessage> SendAsync(string body, string? secret, string type = "application/json")
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/traces") { Content = new StringContent(body, Encoding.UTF8, type) };
            if (secret is not null) request.Headers.Add("x-tracepulse-key", secret);
            return client.SendAsync(request);
        }
    }

    [Fact]
    public async Task A_repeated_message_counts_once_and_old_spans_are_refused()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        Sent[] spans = [new("shop", "GET /", Now(-1), 20), new("shop", "GET /", Now(-60 * 24 * 4), 20)];
        for (var i = 0; i < 2; i++)
        {
            var answer = await client.SendSpansAsync(key, spans);
            Assert.Equal("1", answer.GetProperty("partialSuccess").GetProperty("rejectedSpans").GetString());
        }
        Assert.Equal(1, (await client.ReadAsync("/api/services")).GetProperty("services")[0].GetProperty("requests").GetInt32());
        Assert.Equal(1, await app.WithDbAsync(db => db.ServiceHours.SumAsync(x => (int)x.Requests)));
    }

    [Fact]
    public async Task A_day_has_a_limit()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        await app.WithDbAsync(db => db.Teams.ExecuteUpdateAsync(x => x.SetProperty(t => t.IntakeDay, DateOnly.FromDateTime(app.Clock.Now)).SetProperty(t => t.IntakeCount, 19_999)));
        Assert.Contains("limit", (await client.SendSpansAsync(key, Checkout(-2, broken: false))).GetProperty("partialSuccess").GetProperty("errorMessage").GetString());
        app.Clock.Pass(TimeSpan.FromDays(1));
        Assert.False((await client.SendSpansAsync(key, Checkout(-2, broken: false))).TryGetProperty("partialSuccess", out _));
    }

    [Fact]
    public async Task One_incident_opens_where_the_errors_begin_and_closes_by_itself()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        await client.SendSpansAsync(key, [.. Enumerable.Range(0, 9).SelectMany(_ => Checkout(-1, broken: true))]);
        await LookAsync();
        // Nine requests are too few to say something about a share.
        Assert.Equal(0, (await client.ReadAsync("/api/incidents")).GetArrayLength());

        await client.SendSpansAsync(key, [.. Enumerable.Range(0, 6).SelectMany(x => Checkout(-1, broken: x > 2))]);
        await LookAsync();
        await LookAsync();
        var incident = Assert.Single((await client.ReadAsync("/api/incidents")).EnumerateArray());
        Assert.Equal("payments", incident.GetProperty("subject").GetString());
        Assert.Contains("The bank gives no answer", incident.GetProperty("cause").GetString());

        var detail = await client.ReadAsync($"/api/incidents/{incident.GetProperty("id").GetString()}");
        var suspect = Assert.Single(detail.GetProperty("suspects").EnumerateArray());
        Assert.Equal((12, 12), (suspect.GetProperty("traces").GetInt32(), suspect.GetProperty("ofTraces").GetInt32()));
        Assert.Equal(["storefront", "orders", "payments"], suspect.GetProperty("path").EnumerateArray().Select(x => x.GetProperty("service").GetString()));
        Assert.Equal(["orders", "payments", "storefront"], detail.GetProperty("affected").EnumerateArray().Select(x => x.GetProperty("service").GetString()).Order());

        app.Clock.Pass(TimeSpan.FromMinutes(6));
        await client.SendSpansAsync(key, Checkout(-1, broken: false));
        await LookAsync();
        Assert.NotEqual(JsonValueKind.Null, (await client.ReadAsync("/api/incidents"))[0].GetProperty("resolvedAt").ValueKind);
    }

    [Fact]
    public async Task Planned_work_opens_no_incident()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        var monitor = await client.AddMonitorAsync();
        (await client.PostAsJsonAsync("/api/maintenance", new { title = "New database", startsAt = app.Clock.Now, endsAt = app.Clock.Now.AddHours(1), monitorIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();
        await client.SendSpansAsync(key, [.. Enumerable.Range(0, 12).SelectMany(_ => Checkout(-1, broken: true))]);
        await LookAsync();
        for (var i = 0; i < 3; i++) await app.CheckAsync(monitor, false);
        Assert.Equal(0, (await client.ReadAsync("/api/incidents")).GetArrayLength());
        Assert.True((await client.ReadAsync($"/api/monitors/{monitor}")).GetProperty("isPlanned").GetBoolean());

        app.Clock.Pass(TimeSpan.FromHours(1));
        for (var i = 0; i < 2; i++) await app.CheckAsync(monitor, false);
        Assert.Equal(1, (await client.ReadAsync("/api/incidents")).GetArrayLength());
    }

    [Fact]
    public async Task A_goal_counts_what_went_wrong()
    {
        var client = await app.SignUpAsync();
        var key = await client.MakeKeyAsync();
        await client.SendSpansAsync(key, [.. Enumerable.Range(0, 100).Select(x => new Sent("shop", "GET /", Now(-1), x < 10 ? 900 : 90, x == 99 ? "broken" : null))]);
        object Goal(string kind, double target) => new { name = "Shop", kind, service = "shop", monitorId = (Guid?)null, withinMs = kind == "Fast" ? 500 : (int?)null, target, days = 7 };
        (await client.PostAsJsonAsync("/api/goals", Goal("Available", 98))).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/goals", Goal("Fast", 95))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/goals", Goal("Fast", 100))).StatusCode);

        var goals = (await client.ReadAsync("/api/goals")).EnumerateArray().ToDictionary(x => x.GetProperty("kind").GetString()!);
        Assert.Equal((100, 1, 0.5), (goals["Available"].GetProperty("total").GetInt32(), goals["Available"].GetProperty("bad").GetInt32(), Math.Round(goals["Available"].GetProperty("budgetLeft").GetDouble(), 3)));
        // Ten slow ones and one broken one are more than the five that were allowed.
        Assert.Equal((11, -1.2), (goals["Fast"].GetProperty("bad").GetInt32(), Math.Round(goals["Fast"].GetProperty("budgetLeft").GetDouble(), 3)));
    }

    [Fact]
    public async Task Nobody_reads_the_traces_of_another_team()
    {
        var ana = await app.SignUpAsync();
        var ben = await app.SignUpAsync();
        await ana.SendSpansAsync(await ana.MakeKeyAsync(), Checkout(-1, broken: true));
        var id = (await ana.ReadAsync("/api/traces"))[0].GetProperty("traceId").GetString();
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/traces/{id}")).StatusCode);
        foreach (var path in new[] { $"/api/traces/{id}", "/api/services/payments" }) Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync(path)).StatusCode);
        foreach (var path in new[] { "/api/traces", $"/api/traces?text={id}" }) Assert.Equal(0, (await ben.ReadAsync(path)).GetArrayLength());
        Assert.Equal(0, (await ben.ReadAsync("/api/services")).GetProperty("services").GetArrayLength());
    }

    [Fact]
    public void The_origin_is_the_failed_step_with_nothing_failed_below()
    {
        Step At(string id, string? parent, double from, double ms, bool isError = false) => new("t", id, parent, id, id, Api.Data.SpanKind.Server, null, DateTime.UnixEpoch.AddMilliseconds(from), ms, isError, null);
        Step[] trace = [At("shop", null, 0, 100, true), At("orders", "shop", 10, 80, true), At("payments", "orders", 20, 30, true), At("mail", "orders", 60, 20, true), At("stock", "orders", 15, 4)];
        Assert.Equal("payments", Origin.OfError(trace)!.Service);
        Assert.Equal(["shop", "orders", "payments"], Origin.PathTo(trace[2], trace).Select(x => x.Service));
        Assert.Null(Origin.OfError([At("fine", null, 0, 5)]));

        // The page is the slowest step, but it only waits. Two steps at the same time are not counted twice.
        Step[] slow = [At("page", null, 0, 100), At("a", "page", 5, 60), At("b", "page", 5, 90)];
        Assert.Equal("b", Origin.OfSlowness(slow)!.Service);
        Assert.Equal(10, Origin.OwnTimes(slow)[slow[0]], 3);
    }

    private DateTime Now(double minutes) => app.Clock.Now.AddMinutes(minutes);

    /// <summary>storefront asks orders, and orders asks payments. When it is broken, the error begins in payments.</summary>
    private Sent[] Checkout(double minutes, bool broken)
    {
        var (trace, at) = (Guid.NewGuid().ToString("n"), Now(minutes));
        string Id() => Guid.NewGuid().ToString("n")[..16];
        var (page, order, pay) = (Id(), Id(), Id());
        return
        [
            new("storefront", "POST /checkout", at, 300, broken ? "Status 502" : null, trace, page),
            new("orders", "POST /orders", at.AddMilliseconds(10), 280, broken ? "The payment failed" : null, trace, order, page),
            new("payments", "POST /charges", at.AddMilliseconds(20), 200, broken ? "The bank gives no answer" : null, trace, pay, order),
        ];
    }

    private async Task LookAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var watch = scope.ServiceProvider.GetRequiredService<ServiceWatch>();
        foreach (var team in await watch.TeamsAsync(default)) await watch.LookAsync(team, default);
    }
}

/// <summary>The exporter waits for its answer, and the test server only knows the other way.</summary>
public sealed class Bridge(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancel) => Task.Run(() => SendAsync(request, cancel), cancel).GetAwaiter().GetResult();
}

public sealed record Sent(string Service, string Name, DateTime At, double Ms, string? Error = null, string? Trace = null, string? Id = null, string? Parent = null)
{
    public string TraceId { get; } = Trace ?? Guid.NewGuid().ToString("n");
    public string SpanId { get; } = Id ?? Guid.NewGuid().ToString("n")[..16];
}

public static class Sending
{
    public static async Task<string> MakeKeyAsync(this HttpClient client)
    {
        var answer = await client.PostAsJsonAsync("/api/intake/keys", new { name = "Test" });
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetString()!;
    }

    public static async Task<JsonElement> SendSpansAsync(this HttpClient client, string key, params Sent[] spans)
    {
        static string Nano(DateTime at) => $"{(at - DateTime.UnixEpoch).Ticks * 100}";
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/traces")
        {
            Content = JsonContent.Create(new
            {
                resourceSpans = spans.GroupBy(x => x.Service).Select(service => new
                {
                    resource = new { attributes = new[] { new { key = "service.name", value = new { stringValue = service.Key } } } },
                    scopeSpans = new[] { new { spans = service.Select(x => new { traceId = x.TraceId, spanId = x.SpanId, parentSpanId = x.Parent ?? "", name = x.Name, kind = 2, startTimeUnixNano = Nano(x.At), endTimeUnixNano = Nano(x.At.AddMilliseconds(x.Ms)), status = new { code = x.Error is null ? 0 : 2, message = x.Error ?? "" } }) } },
                }),
            }),
        };
        request.Headers.Add("Authorization", $"Bearer {key}");
        var answer = await client.SendAsync(request);
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }
}
