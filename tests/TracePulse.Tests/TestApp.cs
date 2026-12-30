using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TracePulse.Api.Data;
using TracePulse.Api.Monitoring;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Tests;

/// <summary>A clock that only moves when a test says so.</summary>
public sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public DateTime Now => now.UtcDateTime;
    public void Pass(TimeSpan time) => now += time;
}

/// <summary>Answers instead of the internet.</summary>
public sealed class FakeProbe : IProbe
{
    public ConcurrentDictionary<string, ProbeResult> Answers { get; } = new();
    public Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel) => Task.FromResult(Answers.GetValueOrDefault(monitor.Url) ?? new(true, 200, 120, null));
}

/// <summary>The whole app with its own database, which is deleted afterwards. The workers are off, so tests decide when something is checked.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    private static readonly string Host = Environment.GetEnvironmentVariable("TEST_DATABASE") ?? "Host=localhost;Username=tracepulse;Password=tracepulse";
    private readonly string name = $"tracepulse_test_{Guid.NewGuid():n}";
    public TestClock Clock { get; } = new();
    public FakeProbe Probe { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder web)
    {
        web.UseSetting("ConnectionStrings:Database", $"{Host};Database={name};Pooling=false");
        web.UseSetting("Monitoring:Enabled", "false");
        web.UseSetting("Monitoring:AllowPrivateAddresses", "true");
        web.UseSetting("RateLimit:AuthPerMinute", "1000");
        web.UseSetting("Logging:LogLevel:Default", "Warning");
        web.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IProbe>(Probe);
        });
    }

    public async Task<HttpClient> SignUpAsync(string? email = null)
    {
        var client = CreateClient();
        var answer = await client.PostAsJsonAsync("/api/auth/register", new { name = "Ana", email = email ?? $"{Guid.NewGuid():n}@example.com", password = "a-long-password" });
        answer.EnsureSuccessStatusCode();
        return client;
    }

    public async Task<T> WithDbAsync<T>(Func<AppDb, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDb>());
    }

    public async Task CheckAsync(Guid monitorId, bool isUp, string? error = "Answered with status 500")
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CheckService>().SaveAsync(monitorId, new(isUp, isUp ? 200 : 500, 100, isUp ? null : error), default);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await using var connection = new NpgsqlConnection($"{Host};Database=postgres;Pooling=false");
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"drop database if exists {name} with (force)", connection);
        await drop.ExecuteNonQueryAsync();
    }
}

public static class Http
{
    public static object Monitor(string name = "Shop", string url = "https://shop.example/", int interval = 300, string? keyword = null, string method = "GET") =>
        new { name, url, method, intervalSeconds = interval, timeoutSeconds = 10, expectedStatus = (int?)null, keyword };

    public static async Task<Guid> AddMonitorAsync(this HttpClient client, string name = "Shop", string url = "https://shop.example/")
    {
        var answer = await client.PostAsJsonAsync("/api/monitors", Monitor(name, url));
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public static Task<JsonElement> ReadAsync(this HttpClient client, string path) => client.GetFromJsonAsync<JsonElement>(path);
}
