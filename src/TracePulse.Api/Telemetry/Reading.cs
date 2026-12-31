using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TracePulse.Api.Data;

namespace TracePulse.Api.Telemetry;

public sealed record SpanInput(
    string TraceId, string SpanId, string? ParentId, string Service, string? Version, string Name, SpanKind Kind,
    DateTime StartedAt, double DurationMs, bool IsError, string? Error, string? Target, string? Attributes)
{
    /// <summary>A service was asked to do something here: another one called it, a message arrived, or the request began.</summary>
    public bool IsEntry => Kind is SpanKind.Server or SpanKind.Consumer || ParentId is null;
}

public sealed record LogInput(string? TraceId, string? SpanId, string Service, DateTime At, int Severity, string Text, string? Attributes);

/// <summary>Reads what OpenTelemetry sends in its JSON form. Values that are broken cost one span and not the whole message.</summary>
public static partial class Reading
{
    private const int MostValues = 50, MostEvents = 20;

    public static (List<SpanInput> Spans, int Broken) Spans(JsonObject message)
    {
        List<SpanInput> spans = [];
        var broken = 0;
        foreach (var (resource, item) in Items(message, "resourceSpans", "scopeSpans", "spans"))
        {
            try { spans.Add(Span(resource, item)); }
            catch (Exception problem) when (problem is FormatException or InvalidOperationException or OverflowException or ArgumentException) { broken++; }
        }
        return (spans, broken);
    }

    public static (List<LogInput> Logs, int Broken) Logs(JsonObject message)
    {
        List<LogInput> logs = [];
        var broken = 0;
        foreach (var (resource, item) in Items(message, "resourceLogs", "scopeLogs", "logRecords"))
        {
            try
            {
                var text = item["body"] is JsonObject body ? Plain(body) switch { null => "", JsonValue value => value.ToString(), var other => other.ToJsonString() } : "";
                var at = Long(item["timeUnixNano"]) is > 0 and var time ? time : Long(item["observedTimeUnixNano"]);
                logs.Add(new(Id(item["traceId"], 32), Id(item["spanId"], 16), ServiceOf(resource), Time(at), (int)Math.Clamp(Long(item["severityNumber"]), 0, 24), Clean(text, 4000), Json(Values(item["attributes"]), null)));
            }
            catch (Exception problem) when (problem is FormatException or InvalidOperationException or OverflowException or ArgumentException) { broken++; }
        }
        return (logs, broken);
    }

    private static IEnumerable<(JsonObject Resource, JsonObject Item)> Items(JsonObject message, string resources, string scopes, string items)
    {
        foreach (var resource in Objects(message[resources]))
        {
            var values = Values((resource["resource"] as JsonObject)?["attributes"]);
            foreach (var scope in Objects(resource[scopes]))
                foreach (var item in Objects(scope[items])) yield return (values, item);
        }
    }

    private static SpanInput Span(JsonObject resource, JsonObject item)
    {
        var values = Values(item["attributes"]);
        var start = Long(item["startTimeUnixNano"]);
        var kind = Long(item["kind"]) is >= 1 and <= 5 and var number ? (SpanKind)(number - 1) : SpanKind.Internal;
        var status = item["status"] as JsonObject;
        var isError = status?["code"] is JsonValue code && (code.ToString() is "2" or "STATUS_CODE_ERROR");
        var events = new JsonArray();
        string? thrown = null;
        foreach (var entry in Objects(item["events"]).Take(MostEvents))
        {
            var details = Values(entry["attributes"]);
            var name = Clean(entry["name"]?.ToString() ?? "", 100);
            if (name == "exception") thrown = Text(details, "exception.message") ?? Text(details, "exception.type") ?? thrown;
            events.Add(new JsonObject { ["name"] = name, ["afterMs"] = Math.Round((Long(entry["timeUnixNano"]) - start) / 1e6, 2), ["values"] = details });
        }
        var error = !isError ? null
            : status!["message"]?.ToString() is { Length: > 0 } message ? message
            : thrown ?? ((Text(values, "http.response.status_code") ?? Text(values, "http.status_code")) is { } http ? $"Answered with status {http}" : Text(values, "error.type") ?? "Failed");
        var title = item["name"]?.ToString() is { Length: > 0 } given ? Clean(given, 200) : "unnamed";
        return new(
            Id(item["traceId"], 32) ?? throw new FormatException(), Id(item["spanId"], 16) ?? throw new FormatException(), Id(item["parentSpanId"], 16),
            ServiceOf(resource), Text(resource, "service.version") is { } version ? Clean(version, 60) : null, title, kind, Time(start),
            Math.Clamp((Long(item["endTimeUnixNano"]) - start) / 1e6, 0, 86_400_000), isError, error is null ? null : Clean(error, 300),
            kind is SpanKind.Client or SpanKind.Producer ? TargetOf(values) : null, Json(values, events));
    }

    /// <summary>What a client step talks to, with its sort in front: "db:postgresql", "queue:kafka" or "web:api.example.com".</summary>
    private static string? TargetOf(JsonObject values)
    {
        if ((Text(values, "db.system.name") ?? Text(values, "db.system")) is { } database) return Clean($"db:{database}", 100);
        if (Text(values, "messaging.system") is { } queue) return Clean($"queue:{queue}", 100);
        var host = Text(values, "peer.service") ?? Text(values, "server.address") ?? Text(values, "net.peer.name")
            ?? (Uri.TryCreate(Text(values, "url.full") ?? Text(values, "http.url"), UriKind.Absolute, out var url) ? url.Host : null);
        return host is null ? null : Clean($"web:{host}", 100);
    }

    private static string ServiceOf(JsonObject resource) => Text(resource, "service.name") is { Length: > 0 } name ? Clean(name, 100) : "unknown_service";

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>() ?? [];

    private static string? Text(JsonObject values, string name) => values[name] is JsonValue value ? value.ToString() : null;

    /// <summary>The list of names and values as one simple object. Secrets that programs often add by accident are not kept.</summary>
    private static JsonObject Values(JsonNode? list)
    {
        var result = new JsonObject();
        foreach (var entry in Objects(list).Take(MostValues))
        {
            if (entry["key"]?.ToString() is not { Length: > 0 } key) continue;
            key = Clean(key, 100);
            var value = entry["value"] is JsonObject any ? Plain(any) : null;
            if (Secret().IsMatch(key)) value = "(hidden)";
            else if (value is JsonValue text && text.TryGetValue<string>(out var found))
                value = Clean(key is "url.full" or "http.url" or "http.target" && found.IndexOf('?') is >= 0 and var at ? found[..at] + "?(hidden)" : key == "url.query" ? "(hidden)" : found, key == "exception.stacktrace" ? 4000 : 500);
            result[key] = value;
        }
        return result;
    }

    private static JsonNode? Plain(JsonObject any)
    {
        if (any["stringValue"] is JsonValue text) return Clean(text.ToString(), 4000);
        // A big whole number travels as a text in JSON.
        if (any["intValue"] is { } whole) return Long(whole);
        if ((any["boolValue"] ?? any["doubleValue"] ?? any["bytesValue"]) is JsonValue value) return value.DeepClone();
        if (any["arrayValue"] is JsonObject list) return new JsonArray([.. Objects(list["values"]).Take(MostValues).Select(Plain)]);
        return any["kvlistValue"] is JsonObject map ? Values(map["values"]) : null;
    }

    private static string? Json(JsonObject values, JsonArray? events)
    {
        if (events is { Count: > 0 }) return new JsonObject { ["values"] = values, ["events"] = events }.ToJsonString();
        return values.Count > 0 ? new JsonObject { ["values"] = values }.ToJsonString() : null;
    }

    private static string? Id(JsonNode? node, int length)
    {
        var text = node?.ToString().ToLowerInvariant();
        if (string.IsNullOrEmpty(text) || text.All(x => x == '0')) return null;
        return text.Length == length && text.All(char.IsAsciiHexDigit) ? text : throw new FormatException();
    }

    private static long Long(JsonNode? node) => node is null ? 0 : long.Parse(node.ToString(), CultureInfo.InvariantCulture);

    private static DateTime Time(long nanoseconds) => DateTime.UnixEpoch.AddTicks(nanoseconds / 100);

    /// <summary>The database takes every character except this one.</summary>
    private static string Clean(string text, int most) => (text.Length > most ? text[..most] : text).Replace("\0", "");

    [GeneratedRegex("authorization|cookie|passw|secret|token|api[-_.]?key|credential", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();
}
