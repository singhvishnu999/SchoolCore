using Npgsql;

namespace SchoolFeeBackend.Infrastructure;

/// <summary>
/// Hosted PostgreSQL providers (Neon, Render, Supabase, ...) hand out connection strings as URLs such as
/// <c>postgresql://user:pass@host/db?sslmode=require</c>, which Npgsql does not accept. This converts such a URL to the
/// key=value form; any other value is returned unchanged.
/// </summary>
public static class DatabaseUrl
{
    public static string ToNpgsqlConnectionString(string value)
    {
        var trimmed = value.Trim();
        if (!trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var uri = new Uri(trimmed);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        };

        var userInfo = uri.UserInfo.Split(':', 2);
        if (userInfo.Length > 0 && userInfo[0].Length > 0)
        {
            builder.Username = Uri.UnescapeDataString(userInfo[0]);
        }

        if (userInfo.Length > 1)
        {
            builder.Password = Uri.UnescapeDataString(userInfo[1]);
        }

        // Hosted databases are reached over the internet: encrypt unless the URL explicitly says otherwise.
        builder.SslMode = SslMode.Require;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]).ToLowerInvariant();
            var val = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            if (key == "sslmode")
            {
                builder.SslMode = val.ToLowerInvariant() switch
                {
                    "disable" => SslMode.Disable,
                    "allow" => SslMode.Allow,
                    "prefer" => SslMode.Prefer,
                    "verify-ca" => SslMode.VerifyCA,
                    "verify-full" => SslMode.VerifyFull,
                    _ => SslMode.Require,
                };
            }
            // Other libpq parameters (e.g. channel_binding) have no direct Npgsql equivalent and are ignored.
        }

        return builder.ConnectionString;
    }
}
