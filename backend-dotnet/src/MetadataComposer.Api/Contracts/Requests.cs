using System.Text.RegularExpressions;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;

namespace MetadataComposer.Contracts;

public sealed class NamedRequest
{
    public string? Name { get; init; }

    public string Validated()
    {
        var errors = new RequestErrors();
        errors.Pattern("name", Name, NamingRules.Name(), NamingRules.NameDescription);
        errors.ThrowIfAny();
        return Name!;
    }
}

public sealed class LoginRequest
{
    public string? Password { get; init; }

    public string Validated()
    {
        var errors = new RequestErrors();
        if (errors.Required("password", Password) && Password!.Length > 1024)
            errors.Add("password", "String should have at most 1024 characters");
        errors.ThrowIfAny();
        return Password!;
    }
}

public sealed class DeleteOrgRequest
{
    public string? Confirmation { get; init; }

    public string Validated()
    {
        var errors = new RequestErrors();
        errors.Required("confirmation", Confirmation);
        errors.ThrowIfAny();
        return Confirmation!;
    }
}

public sealed class CopyRequest
{
    public string? Org { get; init; }
    public string? SourceApp { get; init; }
    public string? TargetApp { get; init; }
    public string? Namespace { get; init; }
    public string? Key { get; init; }

    public void Validate()
    {
        var errors = new RequestErrors();
        errors.Required("org", Org);
        errors.Required("source_app", SourceApp);
        errors.Required("target_app", TargetApp);
        errors.Required("namespace", Namespace);
        errors.ThrowIfAny();
    }
}

/// <summary>One edit in a batch. Omitted fields keep their stored value; explicit nulls are rejected later.</summary>
public sealed class ChangeRequest
{
    public string? Op { get; init; }
    public string? Key { get; init; }
    public Optional<string?> Value { get; init; }
    public Optional<string?> Type { get; init; }
    public Optional<bool?> Secret { get; init; }
    public Optional<string?> Description { get; init; }

    public bool IsDelete => Op == "delete";
    public bool HasExplicitNull => Value.IsNull || Type.IsNull || Secret.IsNull || Description.IsNull;

    internal void Validate(RequestErrors errors, string prefix)
    {
        if (errors.Required(prefix + "op", Op) && Op is not ("put" or "delete"))
            errors.Add(prefix + "op", "Input should be 'put' or 'delete'");
        errors.Pattern(prefix + "key", Key, NamingRules.Key(), NamingRules.KeyDescription);
        VariableFields.ValidateType(errors, prefix, Type);
    }
}

public sealed class BatchRequest
{
    public int? Revision { get; init; }
    public List<ChangeRequest>? Changes { get; init; }

    public void Validate()
    {
        var errors = new RequestErrors();
        errors.Revision(Revision);
        if (errors.Required("changes", Changes))
        {
            if (Changes!.Count < 1)
                errors.Add("changes", "List should have at least 1 item after validation, not 0");
            else if (Changes.Count > 1000)
                errors.Add("changes", $"List should have at most 1000 items after validation, not {Changes.Count}");
            for (var i = 0; i < Changes.Count; i++)
                Changes[i].Validate(errors, $"changes.{i}.");
        }
        errors.ThrowIfAny();
    }
}

public sealed class PutVariableRequest
{
    public int? Revision { get; init; }
    public Optional<string?> Value { get; init; }
    public Optional<string?> Type { get; init; }
    public Optional<bool?> Secret { get; init; }
    public Optional<string?> Description { get; init; }

    public void Validate()
    {
        var errors = new RequestErrors();
        errors.Revision(Revision);
        VariableFields.ValidateType(errors, "", Type);
        errors.ThrowIfAny();
    }

    public ChangeRequest ToChange(string key) => new()
    {
        Op = "put",
        Key = key,
        Value = Value,
        Type = Type,
        Secret = Secret,
        Description = Description,
    };
}

internal static class VariableFields
{
    public static void ValidateType(RequestErrors errors, string prefix, Optional<string?> type)
    {
        if (type.IsSet && type.Value is not null && !VariableTypes.All.Contains(type.Value))
            errors.Add(prefix + "type", "Input should be 'string', 'number', 'boolean' or 'ref'");
    }
}

/// <summary>Collects field errors into one 400 response. Never echoes submitted values, which may be secrets.</summary>
internal sealed class RequestErrors
{
    private readonly List<string> errors = [];

    public void Add(string field, string message) => errors.Add($"{field}: {message}");

    public bool Required(string field, object? value)
    {
        if (value is not null) return true;
        Add(field, "Field required");
        return false;
    }

    public void Pattern(string field, string? value, Regex pattern, string description)
    {
        if (Required(field, value) && !pattern.IsMatch(value!))
            Add(field, $"String should match pattern '{description}'");
    }

    public void Revision(int? revision)
    {
        if (Required("revision", revision) && revision < 0)
            Add("revision", "Input should be greater than or equal to 0");
    }

    public void ThrowIfAny()
    {
        if (errors.Count > 0) throw ApiException.BadRequest(string.Join("; ", errors));
    }
}
