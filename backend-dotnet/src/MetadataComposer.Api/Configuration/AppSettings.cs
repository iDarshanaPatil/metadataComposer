namespace MetadataComposer.Configuration;

public sealed class AppSettings
{
    public required string ConnectionString { get; init; }
    public required byte[] MasterKey { get; init; }
    public required string GoogleClientId { get; init; }
    public required string GoogleClientSecret { get; init; }
    /// <summary>The Google account that owns orgs created before accounts existed, and that the read API token acts as.</summary>
    public required string OwnerEmail { get; init; }
    public required string SessionSecret { get; init; }
    public required bool CookieSecure { get; init; }
    public required string AllowedOrigin { get; init; }
    public required string ReadApiToken { get; init; }

    public static AppSettings Load(IConfiguration config)
    {
        string Required(string name) => string.IsNullOrEmpty(config[name])
            ? throw new InvalidOperationException($"{name} must be set")
            : config[name]!;

        byte[] masterKey;
        try
        {
            masterKey = Convert.FromBase64String(Required("MASTER_KEY"));
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("MASTER_KEY must be valid base64");
        }
        if (masterKey.Length != 32)
            throw new InvalidOperationException("MASTER_KEY must decode to exactly 32 bytes");

        var sessionSecret = Required("SESSION_SECRET");
        if (sessionSecret.Length < 32)
            throw new InvalidOperationException("SESSION_SECRET must contain at least 32 characters");

        return new AppSettings
        {
            ConnectionString = DatabaseUrl.ToConnectionString(
                config["DATABASE_URL"] ?? "postgresql://metadata:metadata@localhost:5432/metadata"),
            MasterKey = masterKey,
            GoogleClientId = Required("GOOGLE_CLIENT_ID"),
            GoogleClientSecret = Required("GOOGLE_CLIENT_SECRET"),
            OwnerEmail = (config["OWNER_EMAIL"] ?? "").Trim().ToLowerInvariant(),
            SessionSecret = sessionSecret,
            CookieSecure = ParseBool("COOKIE_SECURE", config["COOKIE_SECURE"] ?? "false"),
            AllowedOrigin = config["ALLOWED_ORIGIN"] ?? "http://localhost:5173",
            ReadApiToken = config["READ_API_TOKEN"] ?? "",
        };
    }

    private static bool ParseBool(string name, string value) => value.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "t" or "yes" or "y" or "on" => true,
        "0" or "false" or "f" or "no" or "n" or "off" or "" => false,
        _ => throw new InvalidOperationException($"{name} must be true or false"),
    };
}
