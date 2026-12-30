using Npgsql;

namespace TracePulse.Api.Data;

/// <summary>Database providers show an address like "postgresql://user:password@host/name", but Npgsql wants "Host=…;Password=…". Both work here.</summary>
public static class DatabaseAddress
{
    public static string? Read(string? text)
    {
        var address = text?.Trim().Trim('"', '\'').Trim();
        if (address is null || !(address.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))) return address;
        // The message doesn't repeat the address, because it would write the password into the log.
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Split(':', 2) is not [var user, var password] || uri.AbsolutePath.Length < 2)
            throw new InvalidOperationException("The address of the database is not complete. It looks like postgresql://user:password@host/name.");
        var result = new NpgsqlConnectionStringBuilder
        {
            // The app keeps its own connections open, so it doesn't need the pooler of Neon, which can't keep locks.
            Host = uri.Host.Replace("-pooler.", ".", StringComparison.Ordinal),
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath[1..]),
            Username = Uri.UnescapeDataString(user),
            Password = Uri.UnescapeDataString(password),
        };
        if (uri.Query.Contains("sslmode=require", StringComparison.OrdinalIgnoreCase)) result.SslMode = SslMode.Require;
        if (uri.Query.Contains("sslmode=verify-full", StringComparison.OrdinalIgnoreCase)) result.SslMode = SslMode.VerifyFull;
        return result.ConnectionString;
    }
}
