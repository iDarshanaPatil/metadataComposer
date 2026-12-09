using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

/// <summary>
/// Machine-readable configuration for an app. Secrets are null unless <c>reveal</c> is set,
/// in which case every revealed secret is audited before the response is returned.
/// </summary>
public sealed class ConfigService(MetadataDbContext db, Scopes scopes, VariableService variables)
{
    public async Task<ConfigResponse> Read(string orgName, string appName, string? refs, bool expand, bool reveal, string actor)
    {
        var (org, app) = await scopes.App(orgName, appName, lockApp: reveal);
        var namespaces = await db.Namespaces.Where(n => n.AppId == app.Id).ToDictionaryAsync(n => n.Id);
        var rows = await db.Variables.Where(v => v.AppId == app.Id).OrderBy(v => v.Id).ToListAsync();
        var lookup = rows.ToDictionary(r => (namespaces[r.NamespaceId].Name, r.Key));
        var revealed = new Dictionary<int, string>();

        object? ValueOf(Variable row, bool expandRef)
        {
            if (row.Type == VariableTypes.Ref)
            {
                return expandRef
                    ? rows.Where(r => r.NamespaceId == row.RefNamespaceId).ToDictionary(r => r.Key, r => ValueOf(r, false))
                    : new Dictionary<string, object?> { ["$ref"] = row.Value };
            }
            if (!row.Secret) return row.Value;
            if (!reveal) return null;
            if (!revealed.TryGetValue(row.Id, out var value))
                revealed[row.Id] = value = variables.Reveal(org, app, namespaces[row.NamespaceId], row, actor);
            return value;
        }

        var requested = refs is null
            ? lookup.Keys.ToList()
            : refs.Split(',').Select(r => r.Split('.', 2) is [var ns, var key] ? (ns, key) : (Namespace.Default, r)).ToList();

        var config = new Dictionary<string, Dictionary<string, object?>>();
        var missing = new List<string>();
        foreach (var (ns, key) in requested)
        {
            if (!lookup.TryGetValue((ns, key), out var row))
            {
                missing.Add($"{ns}.{key}");
                continue;
            }
            if (!config.TryGetValue(ns, out var values)) config[ns] = values = [];
            values[key] = ValueOf(row, expand);
        }
        return new ConfigResponse(config, missing);
    }
}
