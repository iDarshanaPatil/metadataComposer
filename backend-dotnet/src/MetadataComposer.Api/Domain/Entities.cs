namespace MetadataComposer.Domain;

public sealed class User
{
    public int Id { get; set; }
    public string GoogleSub { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string? PictureUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Org
{
    public int Id { get; set; }
    /// <summary>Null only for orgs created before accounts existed, until the owner claims them.</summary>
    public int? UserId { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class App
{
    public int Id { get; set; }
    public int OrgId { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Namespace
{
    public const string Default = "default";

    public int Id { get; set; }
    public int OrgId { get; set; }
    public int AppId { get; set; }
    public string Name { get; set; } = "";
    public int Revision { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Variable
{
    public int Id { get; set; }
    public int AppId { get; set; }
    public int NamespaceId { get; set; }
    public string Key { get; set; } = "";
    public string Type { get; set; } = VariableTypes.String;
    public string Value { get; set; } = "";
    public bool Secret { get; set; }
    public string Description { get; set; } = "";
    public int? RefNamespaceId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = "";
}

public sealed class History
{
    public int Id { get; set; }
    public int OrgId { get; set; }
    public int? AppId { get; set; }
    public int? VariableId { get; set; }
    public string Namespace { get; set; } = "";
    public string Key { get; set; } = "";
    public string Action { get; set; } = "";
    public string OldValue { get; set; } = "";
    public bool Secret { get; set; }
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
    public string ChangedBy { get; set; } = "";
}

public static class VariableTypes
{
    public const string String = "string";
    public const string Number = "number";
    public const string Boolean = "boolean";
    public const string Ref = "ref";

    public static readonly string[] All = [String, Number, Boolean, Ref];
}

public static class HistoryActions
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
    public const string Reveal = "reveal";
}
