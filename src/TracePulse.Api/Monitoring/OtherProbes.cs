using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using DnsClient;
using DnsClient.Protocol;
using Monitor = TracePulse.Api.Data.Monitor;

namespace TracePulse.Api.Monitoring;

/// <summary>Asks for the entries of a name, and looks for the expected one when there is one.</summary>
public sealed class DnsProbe(IConfiguration configuration)
{
    public static readonly string[] Types = ["A", "AAAA", "CNAME", "MX", "NS", "TXT"];

    public async Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var time = TimeSpan.FromSeconds(monitor.TimeoutSeconds);
            var options = configuration["Monitoring:DnsServer"] is { Length: > 0 } server ? new LookupClientOptions(IPEndPoint.Parse(server)) : new LookupClientOptions();
            (options.Timeout, options.Retries, options.UseCache) = (time, 0, false);
            var answer = await new LookupClient(options).QueryAsync(monitor.Url, Enum.Parse<QueryType>(monitor.RecordType ?? "A"), cancellationToken: cancel);
            var found = answer.Answers.Select(Text).OfType<string>().ToList();
            var error = answer.HasError ? $"The name server says: {answer.ErrorMessage}"
                : found.Count == 0 ? $"There is no {monitor.RecordType} entry"
                : monitor.Keyword is { Length: > 0 } expected && !found.Any(x => x.Contains(expected, StringComparison.OrdinalIgnoreCase)) ? $"Expected \"{expected}\", but found {string.Join(", ", found)}"
                : null;
            return new(error is null, null, (int)watch.ElapsedMilliseconds, error);
        }
        catch (DnsResponseException) { return new(false, null, (int)watch.ElapsedMilliseconds, "The name server gave no answer"); }

        string? Text(DnsResourceRecord entry) => (monitor.RecordType, entry) switch
        {
            ("A", ARecord x) => x.Address.ToString(),
            ("AAAA", AaaaRecord x) => x.Address.ToString(),
            ("CNAME", CNameRecord x) => x.CanonicalName.Value.TrimEnd('.'),
            ("MX", MxRecord x) => x.Exchange.Value.TrimEnd('.'),
            ("NS", NsRecord x) => x.NSDName.Value.TrimEnd('.'),
            ("TXT", TxtRecord x) => string.Concat(x.Text),
            _ => null,
        };
    }
}

/// <summary>Looks at a certificate before it becomes a problem.</summary>
public sealed class CertificateProbe(AddressGuard guard, TimeProvider clock)
{
    public async Task<ProbeResult> RunAsync(Monitor monitor, CancellationToken cancel)
    {
        var url = new Uri($"https://{monitor.Url}");
        var watch = Stopwatch.StartNew();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(monitor.TimeoutSeconds));
        DateTime? found = null;
        var problems = SslPolicyErrors.None;
        try
        {
            await using var connection = await guard.ConnectAsync(new DnsEndPoint(url.Host, url.Port), null, limit.Token);
            // Every certificate is let through here, because this check wants to say what is wrong with it. Nothing is sent over the connection.
            await using var secure = new SslStream(connection, false, (_, certificate, _, wrong) => { (found, problems) = ((certificate as X509Certificate2)?.NotAfter.ToUniversalTime(), wrong); return true; });
            await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = url.Host }, limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return Result($"No answer within {monitor.TimeoutSeconds} seconds"); }
        catch (Exception problem) when (problem is IOException or SocketException or AuthenticationException) { return Result(problem is AuthenticationException ? "No secure connection is possible" : HttpProbe.Explain(problem)); }
        if (found is not { } ends) return Result("There is no certificate");

        var days = (int)Math.Floor((ends - clock.GetUtcNow().UtcDateTime).TotalDays);
        return Result(days < 0 ? "The certificate has ended"
            : problems.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? "The certificate belongs to another name"
            : problems != SslPolicyErrors.None ? "The certificate is not from a trusted source"
            : days < monitor.WarnDays ? $"The certificate ends in {days} days" : null, ends);

        ProbeResult Result(string? error, DateTime? until = null) => new(error is null, null, (int)watch.ElapsedMilliseconds, error, until);
    }
}

/// <summary>How the time of one request was spent, in milliseconds. A part is null when it did not happen.</summary>
public sealed record Measured(string Url, int? Status, string? Error, double? NameMs, double? ConnectMs, double? SecureMs, double? WaitMs, double? LoadMs, double TotalMs, int? Bytes, string? RedirectsTo, DateTime? CertificateExpiresAt);

/// <summary>One look at an address without an account, for the start page.</summary>
public sealed class OneLook(AddressGuard guard)
{
    private const int MostBytes = 1024 * 1024;

    public async Task<Measured> RunAsync(Uri url, CancellationToken cancel)
    {
        var watch = Stopwatch.StartNew();
        double? name = null, connected = null, secured = null, answered = null;
        DateTime? expires = null;
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.All,
            ConnectCallback = async (context, stop) =>
            {
                var stream = await guard.ConnectAsync(context.DnsEndPoint, () => name = watch.Elapsed.TotalMilliseconds, stop);
                connected = watch.Elapsed.TotalMilliseconds;
                return stream;
            },
            SslOptions = new()
            {
                RemoteCertificateValidationCallback = (_, certificate, _, problems) =>
                {
                    secured = watch.Elapsed.TotalMilliseconds;
                    if (certificate is X509Certificate2 found) expires = found.NotAfter.ToUniversalTime();
                    return problems == SslPolicyErrors.None;
                },
            },
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TracePulse/1.0");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            answered = watch.Elapsed.TotalMilliseconds;
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[81920];
            var bytes = 0;
            for (int length; bytes < MostBytes && (length = await stream.ReadAsync(buffer, limit.Token)) > 0;) bytes += length;
            return Result((int)response.StatusCode, null, bytes, response.Headers.Location is { } next ? new Uri(url, next).ToString() : null);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return Result(null, "No answer within 10 seconds"); }
        catch (Exception problem) when (problem is HttpRequestException or IOException) { return Result(null, HttpProbe.Explain(problem)); }

        Measured Result(int? status, string? error, int? bytes = null, string? next = null)
        {
            var total = watch.Elapsed.TotalMilliseconds;
            return new(url.ToString(), status, error, name, connected - name, secured - connected, answered - (secured ?? connected), answered is null ? null : total - answered, total, bytes, next, expires);
        }
    }
}
