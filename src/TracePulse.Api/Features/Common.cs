using Microsoft.EntityFrameworkCore;
using Npgsql;
using TracePulse.Api.Monitoring;

namespace TracePulse.Api.Features;

public static class Problems
{
    public static bool IsDuplicate(this DbUpdateException problem) => problem.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
    public static IResult Field(string name, string message) => Results.ValidationProblem(new Dictionary<string, string[]> { [name] = [message] });
}

public static class Addresses
{
    public static bool IsUsable(string text, AddressGuard guard) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" && url is { Host.Length: > 0, UserInfo: "" } && guard.LooksAllowed(url);
}
