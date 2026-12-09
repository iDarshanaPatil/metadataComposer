using System.Globalization;

namespace MetadataComposer.Infrastructure;

/// <summary>Parses query parameters with <c>{"error": ...}</c> messages instead of framework binding errors.</summary>
public static class QueryValues
{
    public static int RequiredInt(string name, string? value) =>
        OptionalInt(name, value) ?? throw ApiException.BadRequest($"{name}: Field required");

    public static int? OptionalInt(string name, string? value)
    {
        if (value is null) return null;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw ApiException.BadRequest($"{name}: Input should be a valid integer, unable to parse string as an integer");
    }

    public static bool OptionalBool(string name, string? value) => value?.ToLowerInvariant() switch
    {
        null => false,
        "1" or "true" or "t" or "yes" or "y" or "on" => true,
        "0" or "false" or "f" or "no" or "n" or "off" => false,
        _ => throw ApiException.BadRequest($"{name}: Input should be a valid boolean, unable to interpret input"),
    };
}
