using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TracePulse.Api.ApiTests;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Tests;

/// <summary>Teams and their rights, incidents by hand, jobs, API tests, names and certificates.</summary>
public sealed class TeamTests : IAsyncLifetime
{
    private readonly TestApp app = new();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await app.DisposeAsync();

    private async Task<HttpClient> JoinAsync(HttpClient owner, string role)
    {
        var path = (await (await owner.PostAsJsonAsync("/api/team/invites", new { role })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("path").GetString()!;
        var client = app.CreateClient();
        var invite = path.Split('#')[1];
        Assert.Equal(role, (await client.ReadAsync($"/api/auth/invite/{invite}")).GetProperty("role").GetString());
        object Body() => new { name = role, email = $"{Guid.NewGuid():n}@example.com", password = "a-long-password", invite };
        (await client.PostAsJsonAsync("/api/auth/register", Body())).EnsureSuccessStatusCode();
        // An invitation works once.
        Assert.Equal(HttpStatusCode.BadRequest, (await app.CreateClient().PostAsJsonAsync("/api/auth/register", Body())).StatusCode);
        return client;
    }

    [Fact]
    public async Task Everybody_in_a_team_can_do_what_the_role_allows()
    {
        var owner = await app.SignUpAsync();
        var id = await owner.AddMonitorAsync();
        var viewer = await JoinAsync(owner, "Viewer");
        var responder = await JoinAsync(owner, "Responder");

        Assert.Equal(1, (await viewer.ReadAsync("/api/monitors")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/monitors/{id}/pause", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await responder.PostAsync($"/api/monitors/{id}/pause", null)).StatusCode);
        foreach (var client in new[] { viewer, responder })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/intake/keys", new { name = "Mine" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/team/invites", new { role = "Owner" })).StatusCode);
        }

        var members = (await owner.ReadAsync("/api/team")).GetProperty("members").EnumerateArray().ToDictionary(x => x.GetProperty("role").GetString()!, x => x.GetProperty("id").GetString());
        // A new role counts with the next request, and a removed person is out.
        (await owner.PutAsJsonAsync($"/api/team/members/{members["Responder"]}", new { role = "Viewer" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await responder.PostAsync($"/api/monitors/{id}/resume", null)).StatusCode);
        (await owner.DeleteAsync($"/api/team/members/{members["Viewer"]}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewer.GetAsync("/api/monitors")).StatusCode);
        Assert.False((await owner.PutAsJsonAsync($"/api/team/members/{members["Owner"]}", new { role = "Viewer" })).IsSuccessStatusCode);

        var audit = (await owner.ReadAsync("/api/team")).GetProperty("audit").EnumerateArray().Select(x => $"{x.GetProperty("who").GetString()}: {x.GetProperty("text").GetString()}").ToList();
        Assert.Contains("Responder: Paused the monitor Shop", audit);
        Assert.Contains("Ana: Created the team", audit);
    }

    [Fact]
    public async Task An_incident_is_taken_given_to_somebody_and_closed_by_hand()
    {
        var owner = await app.SignUpAsync();
        var stranger = await app.SignUpAsync();
        var monitor = await owner.AddMonitorAsync();
        for (var i = 0; i < 2; i++) await app.CheckAsync(monitor, false);
        var path = $"/api/incidents/{(await owner.ReadAsync("/api/incidents"))[0].GetProperty("id").GetString()}";
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"{path}/acknowledge", null)).StatusCode);

        (await owner.PostAsync($"{path}/acknowledge", null)).EnsureSuccessStatusCode();
        var other = (await stranger.ReadAsync("/api/account")).GetProperty("id").GetString();
        Assert.False((await owner.PostAsJsonAsync($"{path}/assign", new { userId = other })).IsSuccessStatusCode);
        (await owner.PostAsJsonAsync($"{path}/notes", new { text = "The disk is full" })).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync($"{path}/resolve", new { text = "Deleted old files" })).EnsureSuccessStatusCode();
        var detail = await owner.ReadAsync(path);
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("incident").GetProperty("resolvedAt").ValueKind);
        Assert.Equal(["Opened", "Acknowledged", "Note", "Resolved"], detail.GetProperty("steps").EnumerateArray().Select(x => x.GetProperty("step").GetString()).Where(x => x != "Assigned"));
    }

    [Fact]
    public async Task A_job_that_does_not_report_is_late()
    {
        var client = await app.SignUpAsync();
        var answer = await client.PostAsJsonAsync("/api/monitors", new { name = "Backup", kind = "Heartbeat", method = "GET", intervalSeconds = 3600, timeoutSeconds = 10, graceSeconds = 300 });
        var id = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var beat = (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("beatPath").GetString();
        async Task<string?> StateAsync() => (await client.ReadAsync($"/api/monitors/{id}")).GetProperty("state").GetString();
        async Task RunAsync() { await using var scope = app.Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<CheckService>().RunAsync(id, default); }

        await RunAsync();
        Assert.Equal("Pending", await StateAsync());
        Assert.Equal("ok", await app.CreateClient().GetStringAsync(beat));
        app.Clock.Pass(TimeSpan.FromMinutes(64));
        await RunAsync();
        Assert.Equal("Up", await StateAsync());
        app.Clock.Pass(TimeSpan.FromMinutes(1));
        await RunAsync();
        Assert.Equal("Down", await StateAsync());
        await app.CreateClient().GetStringAsync(beat);
        Assert.Equal("Up", await StateAsync());
        await app.CreateClient().PostAsync($"{beat}/fail", null);
        Assert.Equal("Down", await StateAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/beat/unknown")).StatusCode);
    }

    [Fact]
    public async Task API_tests_pass_values_on_and_never_show_a_secret()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        await using var server = builder.Build();
        server.Urls.Add("http://127.0.0.1:0");
        server.MapPost("/orders", (HttpRequest request) => request.Headers.Authorization == "Bearer top-secret" ? Results.Json(new { id = 42, seen = "top-secret" }, statusCode: 201) : Results.Unauthorized());
        server.MapGet("/orders/{id}", (int id) => new { id, items = new[] { new { name = "Tea" } } });
        await server.StartAsync();

        var client = await app.SignUpAsync();
        object Body(string? secret) => new
        {
            name = "Orders",
            environments = new[] { new { name = "Test", baseUrl = server.Urls.First(), variables = new[] { new { name = "token", value = secret, isSecret = true } } } },
            steps = new object[]
            {
                new { name = "Create", method = "POST", path = "/orders", headers = new[] { new { name = "Authorization", value = "Bearer {{token}}" } }, body = "{}", expect = new[] { new { what = "status", path = (string?)null, how = "is", value = "201" } }, keep = new[] { new { name = "order", path = "id" } } },
                new { name = "Read", method = "GET", path = "/orders/{{order}}", headers = Array.Empty<object>(), body = (string?)null, expect = new[] { new { what = "json", path = (string?)"id", how = "is", value = "42" }, new { what = "json", path = (string?)"items[0].name", how = "contains", value = "coffee" } }, keep = Array.Empty<object>() },
            },
        };
        var id = (await (await client.PostAsJsonAsync("/api/collections", Body("top-secret"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        Assert.DoesNotContain("top-secret", await client.GetStringAsync($"/api/collections/{id}"));
        Assert.DoesNotContain("top-secret", await app.WithDbAsync(db => db.ApiCollections.Select(x => x.Environments).FirstAsync()));
        // Saving without the secret keeps the one that is there.
        (await client.PutAsJsonAsync($"/api/collections/{id}", Body(null))).EnsureSuccessStatusCode();

        var text = await (await client.PostAsJsonAsync($"/api/collections/{id}/run", new { environment = (string?)null })).Content.ReadAsStringAsync();
        Assert.DoesNotContain("top-secret", text);
        var results = JsonDocument.Parse(text).RootElement.GetProperty("results");
        Assert.True(results[0].GetProperty("ok").GetBoolean());
        Assert.Equal([true, false], results[1].GetProperty("checks").EnumerateArray().Select(x => x.GetProperty("ok").GetBoolean()));
        Assert.Equal("Tea", results[1].GetProperty("checks")[1].GetProperty("found").GetString());
        var stranger = await app.SignUpAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync($"/api/collections/{id}/run", new { })).StatusCode);
    }

    [Fact]
    public void Tests_are_made_out_of_an_OpenAPI_description()
    {
        var api = OpenApiImport.Read("""
            { "openapi": "3.0.0", "info": { "title": "Shop" }, "servers": [{ "url": "https://api.shop.example/v1" }], "paths": {
              "/orders/{order-id}": { "delete": { "responses": { "204": {} } }, "get": { "summary": "Read an order", "parameters": [{ "name": "order-id", "in": "path", "required": true, "schema": { "type": "integer", "example": 7 } }], "responses": { "200": {} } } },
              "/orders": { "post": { "requestBody": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Order" } } } }, "responses": { "201": {} } } } },
              "components": { "schemas": { "Order": { "type": "object", "properties": { "name": { "type": "string", "example": "Tea" }, "parent": { "$ref": "#/components/schemas/Order" } } } } } }
            """, null);
        Assert.Equal(["GET", "POST", "DELETE"], api.Steps.Select(x => x.Method));
        Assert.Equal("https://api.shop.example/v1", api.Environments[0].BaseUrl);
        var variable = Assert.Single(api.Environments[0].Variables);
        Assert.Equal(("7", $"/orders/{{{{{variable.Name}}}}}"), (variable.Value, api.Steps[0].Path));
        Assert.Equal("Tea", JsonDocument.Parse(api.Steps[1].Body!).RootElement.GetProperty("name").GetString());
        Assert.Equal("201", api.Steps[1].Expect[0].Value);
        Assert.Throws<FormatException>(() => OpenApiImport.Read("""{ "name": "something else" }""", null));
    }

    [Fact]
    public async Task A_name_has_to_lead_to_the_expected_address()
    {
        // A name server that answers every question with 203.0.113.7.
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var answering = Task.Run(async () =>
        {
            while (true)
            {
                var question = await udp.ReceiveAsync();
                var end = 12;
                while (question.Buffer[end] != 0) end += question.Buffer[end] + 1;
                byte[] answer = [.. question.Buffer[..2], 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0, .. question.Buffer[12..(end + 5)], 0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 203, 0, 113, 7];
                await udp.SendAsync(answer, question.RemoteEndPoint);
            }
        });
        var probe = new DnsProbe(new ConfigurationBuilder().AddInMemoryCollection([new("Monitoring:DnsServer", udp.Client.LocalEndPoint!.ToString())]).Build());
        Task<ProbeResult> AskAsync(string? expected) => probe.RunAsync(new Monitor { Name = "Shop", Url = "shop.example", RecordType = "A", Keyword = expected, TimeoutSeconds = 5 }, default);
        Assert.Null((await AskAsync(null)).Error);
        Assert.Null((await AskAsync("203.0.113.7")).Error);
        Assert.Equal("Expected \"198.51.100.1\", but found 203.0.113.7", (await AskAsync("198.51.100.1")).Error);
    }

    [Fact]
    public async Task A_certificate_nobody_trusts_is_a_problem()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(async () =>
        {
            using var connection = await listener.AcceptTcpClientAsync();
            await using var secure = new SslStream(connection.GetStream());
            await secure.AuthenticateAsServerAsync(certificate);
            _ = await secure.ReadAsync(new byte[1]);
        });
        var guard = new AddressGuard(new ConfigurationBuilder().AddInMemoryCollection([new("Monitoring:AllowPrivateAddresses", "true")]).Build());
        var result = await new CertificateProbe(guard, TimeProvider.System).RunAsync(new Monitor { Name = "Shop", Url = $"localhost:{((IPEndPoint)listener.LocalEndpoint).Port}", TimeoutSeconds = 5, WarnDays = 14 }, default);
        listener.Stop();
        Assert.Equal("The certificate is not from a trusted source", result.Error);
        Assert.Equal(certificate.NotAfter.ToUniversalTime(), result.CertificateExpiresAt);
    }
}
