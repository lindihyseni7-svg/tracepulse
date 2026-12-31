using System.Text.Json;
using TracePulse.Api.Data;

namespace TracePulse.Api.Telemetry;

/// <summary>
/// Makes up the traces of a small shop for the demo. The shop has six services, and its story is that a new version of
/// "payments" waits too long for the bank, so every service above it fails too.
/// </summary>
public sealed class ExampleShop(Random random)
{
    public static readonly string[] Services = ["storefront", "catalog", "orders", "payments", "stock", "mailer"];
    public enum Visit { Products, Product, Orders, Checkout }

    private sealed record Node(string Service, string Name, SpanKind Kind, double OwnMs, Node[] Below, string? Target = null, string? Error = null, Dictionary<string, object>? Values = null);

    private readonly List<SpanInput> spans = [];
    private readonly List<LogInput> logs = [];
    private string paymentsVersion = "2.4.0";

    public Visit AnyVisit() => random.Next(100) switch { < 45 => Visit.Products, < 68 => Visit.Product, < 73 => Visit.Orders, _ => Visit.Checkout };

    public void Add(DateTime at, Visit visit, string payments, bool bankIsSlow)
    {
        paymentsVersion = payments;
        var trace = Id(16);
        var fails = bankIsSlow && visit == Visit.Checkout && random.Next(100) < 65;
        Place(trace, null, visit switch { Visit.Products => Products(), Visit.Product => Product(), Visit.Orders => Orders(), _ => Checkout(fails) }, at);
        if (visit != Visit.Checkout) { if (random.Next(6) == 0) Log(trace, "catalog", at.AddMilliseconds(12), 9, "Product list served from the cache"); return; }
        var number = random.Next(20_000, 90_000);
        Log(trace, "orders", at.AddMilliseconds(14), 9, $"Order {number} received");
        Log(trace, "payments", at.AddMilliseconds(40), 9, $"Charging the card for order {number}");
        if (fails)
        {
            Log(trace, "payments", at.AddMilliseconds(1050), 13, "The bank has not answered yet, trying again");
            Log(trace, "payments", at.AddMilliseconds(3060), 17, $"Order {number} was not paid: no answer from the bank within 3000 ms");
            Log(trace, "orders", at.AddMilliseconds(3080), 17, $"Order {number} was cancelled, because payments answered with status 502");
        }
        else Log(trace, "mailer", at.AddMilliseconds(330), 9, $"Confirmation of order {number} sent");
    }

    public (List<SpanInput> Spans, List<LogInput> Logs) Take() => (spans, logs);

    private Node Products() => Page("GET /products", "/products", 200, 9, Call("storefront", "catalog", "GET", "/products", 200, 6,
        random.Next(100) < 72 ? [Cache("GET products")] : [Cache("GET products"), Sql("catalog", "SELECT products", 38), Cache("SET products")]));

    private Node Product() => Page("GET /products/{id}", "/products/{id}", 200, 8,
        Call("storefront", "catalog", "GET", "/products/{id}", 200, 5, [Cache("GET product")]), Call("storefront", "stock", "GET", "/stock/{id}", 200, 4, [Sql("stock", "SELECT stock", 9)]));

    /// <summary>Asks the database again for every order. The trace shows this common mistake at a glance.</summary>
    private Node Orders() => Page("GET /account/orders", "/account/orders", 200, 10,
        Call("storefront", "orders", "GET", "/orders", 200, 7, [Sql("orders", "SELECT orders", 14), .. Enumerable.Range(0, random.Next(8, 13)).Select(_ => Sql("orders", "SELECT order_items", 11))]));

    private Node Checkout(bool fails)
    {
        const string late = "No answer from the bank within 3000 ms";
        var bank = new Node("payments", "POST /charge", SpanKind.Client, fails ? 3000 : Around(120), [], "web:api.bank.example", fails ? late : null,
            new() { ["http.request.method"] = "POST", ["server.address"] = "api.bank.example", ["url.full"] = "https://api.bank.example/charge" });
        var charge = Call("orders", "payments", "POST", "/charges", fails ? 502 : 201, 8, [Sql("payments", "INSERT payments", 7), bank], fails ? "The payment failed" : null);
        List<Node> steps = [Sql("orders", "INSERT orders", 9), Call("orders", "stock", "POST", "/reservations", 201, 5, [Sql("stock", "UPDATE stock", 12)]), charge];
        if (!fails)
        {
            var mail = new Node("mailer", "orders.paid process", SpanKind.Consumer, Around(45), [], null, null, new() { ["messaging.system"] = "rabbitmq", ["messaging.destination.name"] = "orders.paid" });
            steps.Add(new("orders", "orders.paid publish", SpanKind.Producer, Around(3), [mail], "queue:rabbitmq", null, new() { ["messaging.system"] = "rabbitmq" }));
        }
        return Page("POST /checkout", "/checkout", fails ? 502 : 200, 12, Call("storefront", "orders", "POST", "/orders", fails ? 502 : 201, 9, [.. steps], fails ? "The order could not be paid" : null)) with { Error = fails ? "Answered with status 502" : null };
    }

    private Node Page(string name, string route, int status, double ms, params Node[] below) => new("storefront", name, SpanKind.Server, Around(ms), below, null, null,
        new() { ["http.request.method"] = name.Split(' ')[0], ["http.route"] = route, ["http.response.status_code"] = status, ["user_agent.original"] = "Example browser" });

    private Node Call(string from, string to, string method, string route, int status, double ms, Node[] below, string? error = null)
    {
        var values = new Dictionary<string, object> { ["http.request.method"] = method, ["http.route"] = route, ["http.response.status_code"] = status };
        var inner = new Node(to, $"{method} {route}", SpanKind.Server, Around(ms), below, null, error, values);
        return new(from, $"{method} {route}", SpanKind.Client, Around(2.5), [inner], $"web:{to}", error is null ? null : $"Answered with status {status}", new(values) { ["server.address"] = to });
    }

    private Node Sql(string service, string name, double ms) => new(service, name, SpanKind.Client, Around(ms), [], "db:postgresql", null, new() { ["db.system.name"] = "postgresql", ["db.operation.name"] = name.Split(' ')[0], ["db.collection.name"] = name.Split(' ')[1] });
    private Node Cache(string name) => new("catalog", name, SpanKind.Client, Around(1.2), [], "db:redis", null, new() { ["db.system.name"] = "redis" });

    /// <summary>Mostly near the usual value, and sometimes much slower, like real programs.</summary>
    private double Around(double ms) => ms * (0.7 + random.NextDouble() * 0.7) * (random.Next(40) == 0 ? 3.5 : 1);

    private double Place(string trace, string? parent, Node node, DateTime at)
    {
        var id = Id(8);
        var time = node.OwnMs * 0.4;
        foreach (var below in node.Below) time += Place(trace, id, below, at.AddMilliseconds(time)) + node.OwnMs * 0.1;
        // A message is handled after the sender has gone on.
        var duration = node.Kind == SpanKind.Producer || node.Below.Length == 0 ? node.OwnMs : time + node.OwnMs * 0.4;
        var version = node.Service switch { "payments" => paymentsVersion, "storefront" => "5.1.0", "orders" => "3.0.2", _ => "1.8.1" };
        var values = new Dictionary<string, object>(node.Values ?? []) { ["service.version"] = version };
        spans.Add(new(trace, id, parent, node.Service, version, node.Name, node.Kind, at, Math.Round(duration, 3), node.Error is not null, node.Error, node.Target, JsonSerializer.Serialize(new { values })));
        return duration;
    }

    private void Log(string trace, string service, DateTime at, int severity, string text) =>
        logs.Add(new(trace, spans.LastOrDefault(x => x.TraceId == trace && x.Service == service && x.IsEntry)?.SpanId, service, at, severity, text, null));

    private string Id(int bytes)
    {
        var data = new byte[bytes];
        random.NextBytes(data);
        return Convert.ToHexStringLower(data);
    }
}
