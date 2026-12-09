using System.Text.Json.Serialization;

namespace MetadataComposer.Contracts;

public sealed record OkResponse(bool Ok = true);
public sealed record NameResponse(string Name);
public sealed record DeletedResponse(bool Deleted = true);
public sealed record IdName(int Id, string Name);

public sealed record OrgSummary(int Id, string Name, int AppCount);
public sealed record AppSummary(int Id, string Name, int NamespaceCount);
public sealed record NamespaceSummary(int Id, string Name, int Revision, int Count);

public sealed record VariableView(
    int Id, string Key, string Type, string? Value, bool Secret, string Description, string UpdatedBy, DateTime UpdatedAt);
public sealed record VariableList(int Revision, List<VariableView> Variables);
public sealed record SaveResult(int Changed, int Revision);
public sealed record RevealResponse(string Value);
public sealed record CopyResult(int Copied);

public sealed record HistoryEntry(
    int Id, string? App, string Namespace, string Key, string Action, string OldValue, bool Secret,
    DateTime ChangedAt, string ChangedBy);

/// <summary>Values are strings, null for masked secrets, or objects for refs.</summary>
public sealed record ConfigResponse(Dictionary<string, Dictionary<string, object?>> Config, List<string> Missing);

public sealed record TreeNode(
    string Id,
    string Kind,
    string Name,
    List<TreeNode> Children,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Count = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Secret = null);
