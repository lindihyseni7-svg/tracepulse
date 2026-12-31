using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace TracePulse.Api.Telemetry;

/// <summary>
/// Turns the binary form of OpenTelemetry into its JSON form, so the rest of the app only has to know one of them.
/// It reads the few messages that are needed and skips every field it does not know, as protobuf intends.
/// The numbers come from https://github.com/open-telemetry/opentelemetry-proto.
/// </summary>
public static class Protobuf
{
    private enum Kind { Text, Hex, Number, Fixed, Double, Bool, Message }
    private sealed record Field(string Name, Kind Kind, Func<Dictionary<int, Field>>? Inner = null, bool Many = false);

    private static readonly Dictionary<int, Field> AnyValue = new()
    {
        [1] = new("stringValue", Kind.Text), [2] = new("boolValue", Kind.Bool), [3] = new("intValue", Kind.Number), [4] = new("doubleValue", Kind.Double),
        [5] = new("arrayValue", Kind.Message, () => ArrayValue!), [6] = new("kvlistValue", Kind.Message, () => ListValue!), [7] = new("bytesValue", Kind.Hex),
    };
    private static readonly Dictionary<int, Field> KeyValue = new() { [1] = new("key", Kind.Text), [2] = new("value", Kind.Message, () => AnyValue) };
    private static readonly Dictionary<int, Field> ArrayValue = new() { [1] = new("values", Kind.Message, () => AnyValue, Many: true) };
    private static readonly Dictionary<int, Field> ListValue = new() { [1] = new("values", Kind.Message, () => KeyValue, Many: true) };
    private static readonly Dictionary<int, Field> Resource = new() { [1] = new("attributes", Kind.Message, () => KeyValue, Many: true) };
    private static readonly Dictionary<int, Field> Event = new() { [1] = new("timeUnixNano", Kind.Fixed), [2] = new("name", Kind.Text), [3] = new("attributes", Kind.Message, () => KeyValue, Many: true) };
    private static readonly Dictionary<int, Field> Status = new() { [2] = new("message", Kind.Text), [3] = new("code", Kind.Number) };
    private static readonly Dictionary<int, Field> Span = new()
    {
        [1] = new("traceId", Kind.Hex), [2] = new("spanId", Kind.Hex), [4] = new("parentSpanId", Kind.Hex), [5] = new("name", Kind.Text), [6] = new("kind", Kind.Number),
        [7] = new("startTimeUnixNano", Kind.Fixed), [8] = new("endTimeUnixNano", Kind.Fixed), [9] = new("attributes", Kind.Message, () => KeyValue, Many: true),
        [11] = new("events", Kind.Message, () => Event, Many: true), [15] = new("status", Kind.Message, () => Status),
    };
    private static readonly Dictionary<int, Field> LogRecord = new()
    {
        [1] = new("timeUnixNano", Kind.Fixed), [2] = new("severityNumber", Kind.Number), [5] = new("body", Kind.Message, () => AnyValue),
        [6] = new("attributes", Kind.Message, () => KeyValue, Many: true), [9] = new("traceId", Kind.Hex), [10] = new("spanId", Kind.Hex), [11] = new("observedTimeUnixNano", Kind.Fixed),
    };
    private static readonly Dictionary<int, Field> Traces = Batch("resourceSpans", "scopeSpans", "spans", Span);
    private static readonly Dictionary<int, Field> Logs = Batch("resourceLogs", "scopeLogs", "logRecords", LogRecord);

    private static Dictionary<int, Field> Batch(string resources, string scopes, string items, Dictionary<int, Field> item)
    {
        var scope = new Dictionary<int, Field> { [2] = new(items, Kind.Message, () => item, Many: true) };
        var resource = new Dictionary<int, Field> { [1] = new("resource", Kind.Message, () => Resource), [2] = new(scopes, Kind.Message, () => scope, Many: true) };
        return new() { [1] = new(resources, Kind.Message, () => resource, Many: true) };
    }

    public static JsonObject ReadTraces(ReadOnlySpan<byte> data) => ReadMessage(data, Traces, 0);
    public static JsonObject ReadLogs(ReadOnlySpan<byte> data) => ReadMessage(data, Logs, 0);

    /// <summary>The answer to a sender whose data was not taken: how many, and why.</summary>
    public static byte[] Rejected(int count, string reason)
    {
        var text = Encoding.UTF8.GetBytes(reason);
        List<byte> inner = [0x08, .. Varint((ulong)count), 0x12, .. Varint((ulong)text.Length), .. text];
        return [0x0A, .. Varint((ulong)inner.Count), .. inner];
    }

    private static JsonObject ReadMessage(ReadOnlySpan<byte> data, Dictionary<int, Field> fields, int depth)
    {
        // A value can hold other values. Without a limit, a small message could be so deep that it ends the program.
        if (depth > 30) throw new FormatException("The message is nested too deep.");
        var result = new JsonObject();
        while (data.Length > 0)
        {
            var tag = ReadVarint(ref data);
            var wire = (int)(tag & 7);
            ReadOnlySpan<byte> bytes = default;
            ulong number = 0;
            switch (wire)
            {
                case 0: number = ReadVarint(ref data); break;
                case 1: bytes = Take(ref data, 8); number = BinaryPrimitives.ReadUInt64LittleEndian(bytes); break;
                case 2: bytes = Take(ref data, ReadVarint(ref data)); break;
                case 5: bytes = Take(ref data, 4); break;
                default: throw new FormatException("This is not protobuf.");
            }
            if (!fields.TryGetValue((int)(tag >> 3), out var field) || !Fits(field.Kind, wire)) continue;
            JsonNode? value = field.Kind switch
            {
                Kind.Text => Encoding.UTF8.GetString(bytes),
                Kind.Hex => Convert.ToHexStringLower(bytes),
                Kind.Number => (long)number,
                Kind.Fixed => number.ToString(),
                Kind.Double => double.IsFinite(BitConverter.UInt64BitsToDouble(number)) ? BitConverter.UInt64BitsToDouble(number) : null,
                Kind.Bool => number != 0,
                _ => ReadMessage(bytes, field.Inner!(), depth + 1),
            };
            if (!field.Many) result[field.Name] = value;
            else if (result[field.Name] is JsonArray list) list.Add(value);
            else result[field.Name] = new JsonArray(value);
        }
        return result;
    }

    private static bool Fits(Kind kind, int wire) => wire == kind switch { Kind.Number or Kind.Bool => 0, Kind.Fixed or Kind.Double => 1, _ => 2 };

    private static ReadOnlySpan<byte> Take(scoped ref ReadOnlySpan<byte> data, ulong length)
    {
        if (length > (ulong)data.Length) throw new FormatException("The message ends too early.");
        var part = data[..(int)length];
        data = data[(int)length..];
        return part;
    }

    private static ulong ReadVarint(scoped ref ReadOnlySpan<byte> data)
    {
        ulong value = 0;
        for (var index = 0; index < 10 && index < data.Length; index++)
        {
            value |= (ulong)(data[index] & 0x7F) << (7 * index);
            if (data[index] < 0x80) { data = data[(index + 1)..]; return value; }
        }
        throw new FormatException("The message ends too early.");
    }

    private static List<byte> Varint(ulong value)
    {
        List<byte> bytes = [];
        for (; value >= 0x80; value >>= 7) bytes.Add((byte)(value | 0x80));
        bytes.Add((byte)value);
        return bytes;
    }
}
