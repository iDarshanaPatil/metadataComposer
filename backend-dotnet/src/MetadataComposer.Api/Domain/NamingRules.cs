using System.Text.RegularExpressions;

namespace MetadataComposer.Domain;

/// <summary>Mirrors the <c>CHECK</c> constraints on names and keys in the database.</summary>
public static partial class NamingRules
{
    public const string NameDescription = "^[a-z0-9][a-z0-9-]{0,62}$";
    public const string KeyDescription = "^[A-Za-z_][A-Za-z0-9_]{0,127}$";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,62}\z")]
    public static partial Regex Name();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,127}\z")]
    public static partial Regex Key();

    [GeneratedRegex(@"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?\z")]
    public static partial Regex Number();
}
