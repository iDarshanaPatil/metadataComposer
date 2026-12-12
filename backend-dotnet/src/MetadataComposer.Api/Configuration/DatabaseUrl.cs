using Npgsql;

namespace MetadataComposer.Configuration;

public static class DatabaseUrl
{
    /// <summary>
    /// Accepts either an Npgsql connection string or a URL such as
    /// <c>postgresql://user:pass@host:5432/db?sslmode=require</c>, including legacy
    /// <c>postgresql+psycopg://</c> URLs from existing .env files.
    /// </summary>
    public static string ToConnectionString(string value)
    {
        if (!value.Contains("://")) return value;

        var uri = new Uri(value);
        if (uri.Scheme is not ("postgresql" or "postgres" or "postgresql+psycopg"))
            throw new InvalidOperationException("DATABASE_URL must be a PostgreSQL URL");

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        };
        var credentials = uri.UserInfo.Split(':', 2);
        if (credentials[0].Length > 0) builder.Username = Uri.UnescapeDataString(credentials[0]);
        if (credentials.Length == 2) builder.Password = Uri.UnescapeDataString(credentials[1]);

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var (name, option) = pair.Split('=', 2) switch
            {
                [var n, var v] => (n, Uri.UnescapeDataString(v)),
                [var n] => (n, ""),
                _ => throw new InvalidOperationException("Invalid DATABASE_URL query"),
            };
            if (name != "sslmode")
                throw new InvalidOperationException($"Unsupported DATABASE_URL option {name}");
            builder.SslMode = Enum.Parse<SslMode>(option.Replace("-", ""), ignoreCase: true);
        }
        return builder.ConnectionString;
    }
}
