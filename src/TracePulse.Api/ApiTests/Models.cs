using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TracePulse.Api.ApiTests;

public sealed record ApiVariable([Required, RegularExpression("^[A-Za-z][A-Za-z0-9_]{0,39}$", ErrorMessage = "Use letters, numbers and _ for the name of a variable.")] string Name, [StringLength(2000)] string? Value, bool IsSecret);
public sealed record ApiEnvironment([Required, StringLength(40, MinimumLength = 1)] string Name, [Required, StringLength(500)] string BaseUrl, [Required, MaxLength(20)] ApiVariable[] Variables);
public sealed record ApiHeader([Required, StringLength(100, MinimumLength = 1)] string Name, [Required(AllowEmptyStrings = true), StringLength(2000)] string Value);

/// <summary>What: status, time, header, text or json. How: is, contains, exists or below.</summary>
public sealed record ApiExpect(
    [AllowedValues("status", "time", "header", "text", "json")] string What, [StringLength(200)] string? Path,
    [AllowedValues("is", "contains", "exists", "below")] string How, [StringLength(500)] string? Value);

/// <summary>Takes a value out of the answer, so the next requests can use it as {{name}}.</summary>
public sealed record ApiKeep([Required, RegularExpression("^[A-Za-z][A-Za-z0-9_]{0,39}$", ErrorMessage = "Use letters, numbers and _ for the name of a variable.")] string Name, [Required, StringLength(200, MinimumLength = 1)] string Path);

public sealed record ApiStep(
    [Required, StringLength(120, MinimumLength = 1)] string Name, [AllowedValues("GET", "POST", "PUT", "PATCH", "DELETE", "HEAD")] string Method,
    [Required(AllowEmptyStrings = true), StringLength(2000)] string Path, [Required, MaxLength(20)] ApiHeader[] Headers, [StringLength(20_000)] string? Body,
    [Required, MaxLength(20)] ApiExpect[] Expect, [Required, MaxLength(10)] ApiKeep[] Keep);

public sealed record CheckedValue(string Text, bool Ok, string? Found);
public sealed record StepResult(string Name, string Method, string Url, int? Status, int Ms, bool Ok, string? Error, IReadOnlyList<CheckedValue> Checks, string? Body, string TraceId);

public static partial class Template
{
    /// <summary>Puts the values in. A name without a value stays visible, so the mistake can be seen.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values) => Placeholder().Replace(text, x => values.GetValueOrDefault(x.Groups[1].Value) ?? x.Value);

    public static string? Missing(string text) => Placeholder().Match(text) is { Success: true } found ? found.Groups[1].Value : null;

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}")]
    private static partial Regex Placeholder();
}

/// <summary>Reads "items[0].name" out of an answer.</summary>
public static partial class JsonPath
{
    public static JsonElement? Find(JsonElement root, string path)
    {
        var at = root;
        foreach (Match part in Part().Matches(path.TrimStart('$').TrimStart('.')))
        {
            if (part.Groups[1].Success)
            {
                var index = int.Parse(part.Groups[1].Value, CultureInfo.InvariantCulture);
                if (at.ValueKind != JsonValueKind.Array || index >= at.GetArrayLength()) return null;
                at = at[index];
            }
            else if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part.Value, out at)) return null;
        }
        return at;
    }

    public static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    [GeneratedRegex(@"\[(\d{1,6})\]|[^.\[\]]+")]
    private static partial Regex Part();
}

public static class Expectation
{
    public static CheckedValue Check(ApiExpect expect, int status, int ms, Func<string, string?> header, string body, JsonElement? json)
    {
        var name = expect.What switch { "status" => "Status", "time" => "Time", "header" => $"Header {expect.Path}", "text" => "Text", _ => expect.Path is { Length: > 0 } path ? path : "JSON" };
        var found = expect.What switch
        {
            "status" => status.ToString(CultureInfo.InvariantCulture),
            "time" => ms.ToString(CultureInfo.InvariantCulture),
            "header" => header(expect.Path ?? ""),
            "text" => body,
            _ => json is { } root && JsonPath.Find(root, expect.Path ?? "") is { } value ? JsonPath.Text(value) : null,
        };
        var ok = found is not null && expect.How switch
        {
            "exists" => true,
            "contains" => found.Contains(expect.Value ?? "", StringComparison.OrdinalIgnoreCase),
            "below" => double.TryParse(found, CultureInfo.InvariantCulture, out var number) && double.TryParse(expect.Value, CultureInfo.InvariantCulture, out var most) && number < most,
            _ => found == expect.Value,
        };
        var text = expect.How == "exists" ? $"{name} exists" : $"{name} {(expect.How == "is" ? "is" : expect.How == "below" ? "is below" : "contains")} {expect.Value}{(expect.What == "time" ? " ms" : "")}";
        return new(text, ok, ok ? null : found is null ? "nothing" : found.Length > 200 ? found[..200] + "…" : found);
    }
}
