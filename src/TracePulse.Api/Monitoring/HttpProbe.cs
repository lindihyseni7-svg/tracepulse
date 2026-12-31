using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using TracePulse.Api.Data;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Monitoring;

public sealed record ProbeResult(bool IsUp, int? StatusCode, int ResponseMs, string? Error, DateTime? CertificateExpiresAt = null, string? TraceId = null);

public interface IProbe
{
    Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel);
}

/// <summary>Chooses how a monitor is checked.</summary>
public sealed class Probe(HttpProbe http, DnsProbe dns, CertificateProbe certificate) : IProbe
{
    public Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel) => monitor.Kind switch
    {
        MonitorKind.Dns => dns.RunAsync(monitor, cancel),
        MonitorKind.Certificate => certificate.RunAsync(monitor, cancel),
        _ => http.RunAsync(monitor, cancel),
    };
}

/// <summary>
/// The header of the W3C standard for traces. A service that sends its traces here continues this one, so a failed check
/// leads to what happened inside.
/// </summary>
public static class TraceLink
{
    public static string Add(HttpRequestMessage request)
    {
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        request.Headers.TryAddWithoutValidation("traceparent", $"00-{id}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}-01");
        return id;
    }
}

/// <summary>Calls the address once, on a new connection, and says whether the answer is what the monitor expects.</summary>
public sealed class HttpProbe(AddressGuard guard)
{
    private const int MostBytes = 1024 * 1024;

    public async Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel)
    {
        DateTime? expires = null;
        using var handler = new SocketsHttpHandler
        {
            ConnectCallback = guard.ConnectAsync,
            MaxAutomaticRedirections = 5,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, problems) =>
                {
                    if (certificate is X509Certificate2 found) expires = found.NotAfter.ToUniversalTime();
                    return problems == SslPolicyErrors.None;
                },
            },
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TracePulse/1.0");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(monitor.TimeoutSeconds));
        using var request = new HttpRequestMessage(new HttpMethod(monitor.Method), monitor.Url);
        var trace = TraceLink.Add(request);
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)response.StatusCode;
            var error = IsExpected(monitor, status) ? null : $"Answered with status {status}";
            if (error is null && monitor.Keyword is { Length: > 0 } keyword)
            {
                var body = await ReadStartAsync(response, limit.Token);
                if (!body.Contains(keyword, StringComparison.OrdinalIgnoreCase)) error = $"The answer does not contain \"{keyword}\"";
            }
            return new(error is null, status, (int)watch.ElapsedMilliseconds, error, expires, trace);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new(false, null, (int)watch.ElapsedMilliseconds, $"No answer within {monitor.TimeoutSeconds} seconds", expires, trace);
        }
        catch (Exception problem) when (problem is HttpRequestException or IOException)
        {
            return new(false, null, (int)watch.ElapsedMilliseconds, Explain(problem), expires, trace);
        }
    }

    public static bool IsExpected(Monitor monitor, int status) => monitor.ExpectedStatus is { } expected ? status == expected : status is >= 200 and < 400;

    private static async Task<string> ReadStartAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[MostBytes];
        var length = await stream.ReadAtLeastAsync(buffer, MostBytes, throwOnEndOfStream: false, cancel);
        return Encoding.UTF8.GetString(buffer, 0, length);
    }

    /// <summary>Turns the technical reason into a sentence that helps.</summary>
    public static string Explain(Exception problem)
    {
        for (var inner = problem; inner is not null; inner = inner.InnerException)
        {
            switch (inner)
            {
                case AddressRefusedException: return AddressGuard.Refused;
                case AuthenticationException: return "The certificate is not valid";
                case SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain }: return "The name of the server was not found";
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused }: return "The server refused the connection";
            }
        }
        return "The connection failed";
    }
}
