using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TracePulse.Api.Alerts;
using TracePulse.Api.Features;
using TracePulse.Api.Monitoring;
using TracePulse.Api.Telemetry;

namespace TracePulse.Tests;

public sealed class ApiTests : IAsyncLifetime
{
    private readonly TestApp app = new();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await app.DisposeAsync();

    [Fact]
    public async Task People_sign_up_sign_in_and_sign_out()
    {
        var client = await app.SignUpAsync("ana@example.com");
        Assert.Equal("ana@example.com", (await client.ReadAsync("/api/account")).GetProperty("email").GetString());
        await client.PostAsync("/api/account/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("ana@example.com", "wrong-password")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync("nobody@example.com", "a-long-password")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(" ANA@example.com ", "a-long-password")).StatusCode);
        var second = await client.PostAsJsonAsync("/api/auth/register", new { name = "Ana", email = "Ana@example.com", password = "a-long-password" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var weak = await client.PostAsJsonAsync("/api/auth/register", new { name = "Ana", email = "other@example.com", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        Task<HttpResponseMessage> LoginAsync(string email, string password) => client.PostAsJsonAsync("/api/auth/login", new { email, password });
    }

    [Fact]
    public async Task A_new_password_ends_other_sessions_and_its_link_works_once()
    {
        var client = await app.SignUpAsync("ben@example.com");
        var user = await app.WithDbAsync(db => db.Users.AsNoTracking().FirstAsync());
        var token = app.Services.GetRequiredService<Links>().Reset(user).Split('#')[1];

        var other = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await ResetAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/monitors")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/monitors")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync()).StatusCode);

        Task<HttpResponseMessage> ResetAsync() => other.PostAsJsonAsync("/api/auth/reset", new { token, password = "another-password" });
    }

    [Fact]
    public async Task Nobody_reaches_the_monitors_of_somebody_else()
    {
        var ana = await app.SignUpAsync();
        var ben = await app.SignUpAsync();
        var id = await ana.AddMonitorAsync();
        await app.CheckAsync(id, false);
        await app.CheckAsync(id, false);

        foreach (var path in new[] { "", "/series" }) Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/monitors/{id}{path}")).StatusCode);
        foreach (var path in new[] { "/pause", "/resume", "/check" }) Assert.Equal(HttpStatusCode.NotFound, (await ben.PostAsync($"/api/monitors/{id}{path}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.PutAsJsonAsync($"/api/monitors/{id}", Http.Monitor())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.DeleteAsync($"/api/monitors/{id}")).StatusCode);
        foreach (var path in new[] { "/api/monitors", $"/api/monitors/{id}/checks", "/api/incidents", $"/api/incidents?monitorId={id}" }) Assert.Equal(0, (await ben.ReadAsync(path)).GetArrayLength());
        var page = await ben.PostAsJsonAsync("/api/status-pages", new { title = "Mine", slug = "not-mine", monitorIds = new[] { id } });
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.Equal(1, (await ana.ReadAsync("/api/incidents")).GetArrayLength());
    }

    [Fact]
    public async Task Wrong_input_is_refused_with_the_name_of_the_field()
    {
        var client = await app.SignUpAsync();
        foreach (var (body, field) in new (object, string)[]
        {
            (Http.Monitor(url: "ftp://example.com"), "url"), (Http.Monitor(url: "https://name:secret@example.com"), "url"), (Http.Monitor(url: "shop"), "url"),
            (Http.Monitor(interval: 5), "IntervalSeconds"), (Http.Monitor(name: ""), "Name"), (Http.Monitor(method: "HEAD", keyword: "Hello"), "keyword"), (Http.Monitor(method: "DELETE"), "Method"),
        })
        {
            var answer = await client.PostAsJsonAsync("/api/monitors", body);
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
            var errors = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
            Assert.Contains(errors.EnumerateObject(), x => x.Name.Equals(field, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task An_account_has_a_limit_of_monitors_also_for_requests_at_the_same_time()
    {
        var client = await app.SignUpAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => client.PostAsJsonAsync("/api/monitors", Http.Monitor())));
        Assert.Equal(20, answers.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, answers.Count(x => x.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task A_monitor_goes_down_alerts_once_and_recovers()
    {
        await using var receiver = await Receiver.StartAsync();
        var client = await app.SignUpAsync();
        (await client.PutAsJsonAsync("/api/account/alerts", new { emailAlerts = false, webhookUrl = receiver.Url })).EnsureSuccessStatusCode();
        var id = await client.AddMonitorAsync();

        await app.CheckAsync(id, false);
        Assert.Equal(0, (await client.ReadAsync("/api/incidents")).GetArrayLength());
        app.Clock.Pass(TimeSpan.FromSeconds(30));
        await app.CheckAsync(id, false);
        app.Clock.Pass(TimeSpan.FromMinutes(5));
        await app.CheckAsync(id, false);
        Assert.Equal("Down", (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("state").GetString());

        // The receiver fails at first, so the alert is tried again after a minute.
        receiver.Status = 500;
        await SendAlertsAsync();
        Assert.Single(receiver.Bodies);
        await SendAlertsAsync();
        Assert.Single(receiver.Bodies);
        receiver.Status = 200;
        app.Clock.Pass(TimeSpan.FromMinutes(1));
        await SendAlertsAsync();
        Assert.Equal(["monitor.down", "monitor.down"], receiver.Events);

        await app.CheckAsync(id, true);
        await SendAlertsAsync();
        Assert.Equal("monitor.recovered", receiver.Events.Last());
        Assert.Equal(3, receiver.Bodies.Count);
        var incident = (await client.ReadAsync("/api/incidents"))[0];
        Assert.Equal(TimeSpan.FromSeconds(390), incident.GetProperty("resolvedAt").GetDateTime() - incident.GetProperty("startedAt").GetDateTime());
        var day = (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("days")[0];
        Assert.Equal((4, 3), (day.GetProperty("checks").GetInt32(), day.GetProperty("failed").GetInt32()));

        async Task SendAlertsAsync()
        {
            await using var scope = app.Services.CreateAsyncScope();
            while (await scope.ServiceProvider.GetRequiredService<AlertSender>().SendNextAsync(default)) { }
        }
    }

    [Fact]
    public async Task Checks_at_the_same_moment_open_one_incident()
    {
        var client = await app.SignUpAsync();
        var id = await client.AddMonitorAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => app.CheckAsync(id, false)));
        Assert.Equal(1, (await client.ReadAsync("/api/incidents")).GetArrayLength());
        Assert.Equal(8, (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("days")[0].GetProperty("checks").GetInt32());
    }

    [Fact]
    public async Task A_paused_monitor_ends_its_incident_and_takes_no_results()
    {
        var client = await app.SignUpAsync();
        var id = await client.AddMonitorAsync();
        await app.CheckAsync(id, false);
        await app.CheckAsync(id, false);
        (await client.PostAsync($"/api/monitors/{id}/pause", null)).EnsureSuccessStatusCode();
        await app.CheckAsync(id, false);
        Assert.NotEqual(JsonValueKind.Null, (await client.ReadAsync("/api/incidents"))[0].GetProperty("resolvedAt").ValueKind);
        Assert.Equal(2, (await client.ReadAsync($"/api/monitors/{id}/checks")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/monitors/{id}/check", null)).StatusCode);
        (await client.PostAsync($"/api/monitors/{id}/resume", null)).EnsureSuccessStatusCode();
        app.Clock.Pass(TimeSpan.FromMinutes(1));
        (await client.PostAsync($"/api/monitors/{id}/check", null)).EnsureSuccessStatusCode();
        Assert.Equal("Up", (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync($"/api/monitors/{id}/check", null)).StatusCode);
    }

    [Fact]
    public async Task The_chart_has_averages_and_no_time_for_failed_checks()
    {
        var client = await app.SignUpAsync();
        var id = await client.AddMonitorAsync();
        await app.CheckAsync(id, true);
        await app.CheckAsync(id, false);
        app.Clock.Pass(TimeSpan.FromHours(1));
        await app.CheckAsync(id, false);
        var series = await client.ReadAsync($"/api/monitors/{id}/series?range=24h");
        Assert.Equal((3, 2, 100.0), (series.GetProperty("checks").GetInt32(), series.GetProperty("failed").GetInt32(), series.GetProperty("p95Ms").GetDouble()));
        var points = series.GetProperty("points");
        Assert.Equal(2, points.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, points[1].GetProperty("averageMs").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/monitors/{id}/series?range=1y")).StatusCode);
    }

    [Fact]
    public async Task A_status_page_is_public_and_shows_no_addresses_or_causes()
    {
        var client = await app.SignUpAsync();
        var id = await client.AddMonitorAsync("Checkout", "https://internal-name.example/health");
        await client.AddMonitorAsync("Not on the page");
        await app.CheckAsync(id, false, "secret cause");
        await app.CheckAsync(id, false, "secret cause");
        (await client.PostAsJsonAsync("/api/status-pages", new { title = "My shop", slug = "my-shop", monitorIds = new[] { id } })).EnsureSuccessStatusCode();

        var text = await app.CreateClient().GetStringAsync("/api/public/status/my-shop");
        Assert.Contains("Checkout", text);
        Assert.DoesNotContain("internal-name", text);
        Assert.DoesNotContain("secret cause", text);
        Assert.DoesNotContain("Not on the page", text);
        var status = JsonDocument.Parse(text).RootElement;
        Assert.Equal(1, status.GetProperty("incidents").GetArrayLength());

        var ben = await app.SignUpAsync();
        var own = await ben.AddMonitorAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await ben.PostAsJsonAsync("/api/status-pages", new { title = "Other", slug = "my-shop", monitorIds = new[] { own } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync("/api/public/status/unknown")).StatusCode);
        (await client.DeleteAsync($"/api/monitors/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await ben.ReadAsync("/api/public/status/my-shop")).GetProperty("monitors").GetArrayLength());
    }

    [Fact]
    public async Task The_demo_has_example_history_sends_no_alerts_and_disappears_after_a_day()
    {
        var client = app.CreateClient();
        var me = await (await client.PostAsync("/api/auth/demo", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(me.GetProperty("isDemo").GetBoolean());
        var monitors = (await client.ReadAsync("/api/monitors")).EnumerateArray().ToList();
        Assert.Equal(6, monitors.Count);
        Assert.All(monitors, x => Assert.InRange(x.GetProperty("days").GetArrayLength(), 89, 90));
        Assert.Single(monitors, x => x.GetProperty("state").GetString() == "Down");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/account/alerts", new { emailAlerts = true, webhookUrl = "https://example.com" })).StatusCode);

        await app.WithDbAsync(async db => { await CleanupWorker.CleanAsync(db, app.Clock.Now.AddHours(25), default); return 0; });
        Assert.Equal(0, await app.WithDbAsync(db => db.Users.CountAsync()));
        Assert.Equal((0, 0, 0), await app.WithDbAsync(async db => (await db.CheckResults.CountAsync(), await db.Teams.CountAsync(), await db.Spans.CountAsync())));
    }

    [Fact]
    public async Task The_example_shop_can_be_repaired_and_broken_again()
    {
        var client = app.CreateClient();
        (await client.PostAsync("/api/auth/demo", null)).EnsureSuccessStatusCode();
        Assert.Equal((string?[])["payments"], Open(await client.ReadAsync("/api/incidents")));
        // Every page of the demo has something to show.
        foreach (var path in new[] { "/api/services?range=24h", "/api/services/payments", "/api/traces", "/api/logs", "/api/goals", "/api/collections", "/api/team", "/api/maintenance", "/api/intake" })
            Assert.True((await client.GetAsync(path)).IsSuccessStatusCode, path);

        // The watcher leaves the story alone, until somebody sends new requests.
        await using (var scope = app.Services.CreateAsyncScope()) Assert.Empty(await scope.ServiceProvider.GetRequiredService<ServiceWatch>().TeamsAsync(default));

        (await client.PostAsJsonAsync("/api/demo/traffic", new { bankIsSlow = false })).EnsureSuccessStatusCode();
        Assert.Empty(Open(await client.ReadAsync("/api/incidents")));
        app.Clock.Pass(TimeSpan.FromMinutes(6));
        (await client.PostAsJsonAsync("/api/demo/traffic", new { bankIsSlow = true })).EnsureSuccessStatusCode();
        Assert.Equal((string?[])["payments"], Open(await client.ReadAsync("/api/incidents")));

        static string?[] Open(JsonElement incidents) => [.. incidents.EnumerateArray().Where(x => x.GetProperty("resolvedAt").ValueKind == JsonValueKind.Null && x.GetProperty("monitorId").ValueKind == JsonValueKind.Null).Select(x => x.GetProperty("service").GetString())];
    }

    [Fact]
    public async Task An_account_is_deleted_with_everything_in_it()
    {
        var client = await app.SignUpAsync();
        await app.CheckAsync(await client.AddMonitorAsync(), true);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/account/delete", new { password = "wrong" })).StatusCode);
        (await client.PostAsJsonAsync("/api/account/delete", new { password = "a-long-password" })).EnsureSuccessStatusCode();
        Assert.Equal((0, 0), await app.WithDbAsync(async db => (await db.Users.CountAsync(), await db.CheckResults.CountAsync())));
    }

    [Fact]
    public async Task Pages_the_api_does_not_know_are_not_found() => Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/nothing")).StatusCode);

    /// <summary>Takes webhooks like the server of a customer.</summary>
    private sealed class Receiver(WebApplication server) : IAsyncDisposable
    {
        public int Status { get; set; } = 200;
        public List<string> Bodies { get; } = [];
        public string Url => $"{server.Urls.First()}/hook";
        public string[] Events => [.. Bodies.Select(x => JsonDocument.Parse(x).RootElement.GetProperty("event").GetString()!)];

        public static async Task<Receiver> StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            var server = builder.Build();
            server.Urls.Add("http://127.0.0.1:0");
            var receiver = new Receiver(server);
            server.MapPost("/hook", async (HttpRequest request) => { receiver.Bodies.Add(await new StreamReader(request.Body).ReadToEndAsync()); return Results.StatusCode(receiver.Status); });
            await server.StartAsync();
            return receiver;
        }

        public ValueTask DisposeAsync() => server.DisposeAsync();
    }
}
