using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TracePulse.Api.ApiTests;

public sealed record ImportedApi(string Name, ApiEnvironment[] Environments, ApiStep[] Steps, int LeftOut);

/// <summary>
/// Makes tests out of an OpenAPI description: one request for each operation, with example values and the status it
/// promises. Reading comes first and deleting last, and values for the path become variables.
/// </summary>
public static partial class OpenApiImport
{
    public const int Most = 40;
    private static readonly string[] Methods = ["get", "head", "post", "put", "patch", "delete"];

    public static ImportedApi Read(string text, string? source)
    {
        JsonObject root;
        try { root = JsonNode.Parse(text) as JsonObject ?? throw new FormatException(); }
        catch (JsonException) { throw new FormatException("This is not JSON."); }
        if (root["openapi"] is null && root["swagger"] is null || root["paths"] is not JsonObject paths) throw new FormatException("This is not an OpenAPI description. It needs the parts \"openapi\" and \"paths\".");

        var variables = new Dictionary<string, string>();
        List<ApiStep> steps = [];
        foreach (var (path, node) in paths)
        {
            if (node is not JsonObject operations) continue;
            foreach (var method in Methods)
            {
                if (operations[method] is not JsonObject operation) continue;
                List<string> query = [];
                List<ApiHeader> headers = [];
                foreach (var parameter in Parameters(root, operations["parameters"]).Concat(Parameters(root, operation["parameters"])).DistinctBy(x => (x["name"]?.ToString(), x["in"]?.ToString())))
                {
                    var name = parameter["name"]?.ToString() ?? "";
                    var value = Plain(parameter["example"] ?? Example(root, parameter["schema"] ?? parameter, 0));
                    var isRequired = parameter["required"]?.ToString() == "true";
                    switch (parameter["in"]?.ToString())
                    {
                        case "path": variables.TryAdd(VariableName(name), value); break;
                        case "query" when isRequired: query.Add($"{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}"); break;
                        case "header" when isRequired && headers.Count < 20: headers.Add(new(name, value)); break;
                    }
                }
                var filled = PathValue().Replace(path, x => $"{{{{{VariableName(x.Groups[1].Value)}}}}}") + (query.Count > 0 ? $"?{string.Join('&', query)}" : "");
                var body = Resolve(root, operation["requestBody"])?["content"] is JsonObject content && content.FirstOrDefault(x => x.Key.Contains("json")).Value is JsonObject json
                    ? (json["example"] ?? Example(root, json["schema"], 0))?.ToJsonString(Pretty) : null;
                var status = (operation["responses"] as JsonObject)?.Select(x => x.Key).FirstOrDefault(x => x.Length == 3 && x[0] == '2' && x.All(char.IsAsciiDigit)) ?? "200";
                var title = operation["summary"]?.ToString() is { Length: > 0 } summary ? summary : operation["operationId"]?.ToString() is { Length: > 0 } id ? id : $"{method.ToUpperInvariant()} {path}";
                steps.Add(new(title.Length > 120 ? title[..120] : title, method.ToUpperInvariant(), filled, [.. headers], body, [new("status", null, "is", status), new("time", null, "below", "2000")], []));
            }
        }
        if (steps.Count == 0) throw new FormatException("There are no operations in this description.");

        // Reading is safe, deleting is not, so it comes last.
        ApiStep[] ordered = [.. steps.OrderBy(x => x.Method switch { "GET" or "HEAD" => 0, "DELETE" => 2, _ => 1 })];
        ApiVariable[] values = [.. variables.Take(20).Select(x => new ApiVariable(x.Key, x.Value, false))];
        var servers = Servers(root, source).Take(5).ToList();
        var name_ = (root["info"] as JsonObject)?["title"]?.ToString() is { Length: > 0 } given ? given : "Imported API";
        return new(name_.Length > 80 ? name_[..80] : name_, [.. servers.Select((x, index) => new ApiEnvironment(x.Name ?? (index == 0 ? "Default" : $"Server {index + 1}"), x.Url, values))], [.. ordered.Take(Most)], Math.Max(0, ordered.Length - Most));
    }

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private static IEnumerable<(string? Name, string Url)> Servers(JsonObject root, string? source)
    {
        var found = 0;
        foreach (var server in (root["servers"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            var url = server["url"]?.ToString() ?? "";
            foreach (var (name, value) in server["variables"] as JsonObject ?? []) url = url.Replace($"{{{name}}}", (value as JsonObject)?["default"]?.ToString());
            if (source is not null && Uri.TryCreate(new Uri(source), url, out var full)) url = full.ToString();
            if (!url.StartsWith("http")) continue;
            found++;
            yield return (server["description"]?.ToString() is { Length: > 0 and <= 40 } text ? text : null, url.TrimEnd('/'));
        }
        // The old version of the standard writes the parts one by one.
        if (found == 0 && root["host"] is { } host) { found++; yield return (null, $"{((root["schemes"] as JsonArray)?.Any(x => x?.ToString() == "https") != false ? "https" : "http")}://{host}{root["basePath"]}".TrimEnd('/')); }
        if (found == 0) yield return (null, source is null ? "https://api.example.com" : new Uri(source).GetLeftPart(UriPartial.Authority));
    }

    private static IEnumerable<JsonObject> Parameters(JsonObject root, JsonNode? list) => (list as JsonArray)?.Select(x => Resolve(root, x)).OfType<JsonObject>() ?? [];

    /// <summary>Follows a reference inside the document. Others are left out.</summary>
    private static JsonObject? Resolve(JsonObject root, JsonNode? node)
    {
        for (var hops = 0; hops < 10 && node is JsonObject item; hops++)
        {
            if (item["$ref"]?.ToString() is not { } reference) return item;
            if (!reference.StartsWith("#/")) return null;
            node = root;
            foreach (var part in reference[2..].Split('/')) node = (node as JsonObject)?[part.Replace("~1", "/").Replace("~0", "~")];
        }
        return null;
    }

    private static JsonNode? Example(JsonObject root, JsonNode? node, int depth)
    {
        if (depth > 6 || Resolve(root, node) is not { } schema) return null;
        if ((schema["example"] ?? schema["default"] ?? (schema["examples"] as JsonArray)?.FirstOrDefault() ?? (schema["enum"] as JsonArray)?.FirstOrDefault()) is { } given) return given.DeepClone();
        if ((schema["allOf"] as JsonArray) is { Count: > 0 } all)
        {
            var together = new JsonObject();
            foreach (var part in all.Append(schema["properties"] is null ? null : new JsonObject { ["properties"] = schema["properties"]!.DeepClone() }))
                if (Example(root, part, depth + 1) is JsonObject values) foreach (var (name, value) in values) together[name] = value?.DeepClone();
            return together;
        }
        if ((schema["oneOf"] ?? schema["anyOf"]) is JsonArray { Count: > 0 } one) return Example(root, one[0], depth + 1);
        // Newer descriptions can name several types, like "string" or "null".
        var type = schema["type"] is JsonArray types ? types.Select(x => x?.ToString()).FirstOrDefault(x => x != "null") : schema["type"]?.ToString();
        if (type == "object" || type is null && schema["properties"] is not null)
        {
            var result = new JsonObject();
            foreach (var (name, value) in schema["properties"] as JsonObject ?? []) if (Resolve(root, value)?["readOnly"]?.ToString() != "true") result[name] = Example(root, value, depth + 1);
            return result;
        }
        return type switch
        {
            "array" => Example(root, schema["items"], depth + 1) is { } item ? new JsonArray(item) : new JsonArray(),
            "integer" or "number" => schema["minimum"]?.DeepClone() ?? 1,
            "boolean" => true,
            "string" => schema["format"]?.ToString() switch { "date-time" => "2026-01-01T12:00:00Z", "date" => "2026-01-01", "email" => "ana@example.com", "uuid" => "00000000-0000-4000-8000-000000000001", "uri" or "url" => "https://example.com", _ => "text" },
            _ => null,
        };
    }

    private static string Plain(JsonNode? value) => value is JsonValue single ? single.ToString() : "1";

    private static string VariableName(string name) => NotForNames().Replace(name, "_") is var clean && clean.Length > 0 && char.IsAsciiLetter(clean[0]) ? clean[..Math.Min(40, clean.Length)] : "v" + clean[..Math.Min(39, clean.Length)];

    [GeneratedRegex(@"\{([^{}]+)\}")]
    private static partial Regex PathValue();
    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotForNames();
}
