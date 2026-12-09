using System.Text;
using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;
using MetadataComposer.Security;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

public sealed class VariableService(MetadataDbContext db, SecretCipher cipher, AuditLog audit)
{
    private const int MaxValueBytes = 65536;
    private const int MaxDescriptionLength = 500;

    public string Plain(Variable row, Org org, App app, Namespace ns) =>
        row.Secret ? cipher.Decrypt(row.Value, Context(org, app, ns, row.Key)) : row.Value;

    public string Encrypt(string value, Org org, App app, Namespace ns, string key) =>
        cipher.Encrypt(value, Context(org, app, ns, key));

    /// <summary>Checks a value against its type; for refs, returns the target namespace id.</summary>
    public async Task<int?> Validate(App app, Namespace ns, string kind, string value, bool secret, string description)
    {
        if (Encoding.UTF8.GetByteCount(value) > MaxValueBytes) throw ApiException.BadRequest("value is larger than 64 KiB");
        if (description.EnumerateRunes().Count() > MaxDescriptionLength)
            throw ApiException.BadRequest("description is longer than 500 characters");
        if (kind == VariableTypes.Number && !NamingRules.Number().IsMatch(value))
            throw ApiException.BadRequest("value is not a finite number");
        if (kind == VariableTypes.Boolean && value is not ("true" or "false"))
            throw ApiException.BadRequest("a boolean must be true or false");
        if (kind != VariableTypes.Ref) return null;

        if (secret) throw ApiException.BadRequest("A ref names a namespace, so it cannot be secret");
        if (!NamingRules.Name().IsMatch(value)) throw ApiException.BadRequest("Invalid ref namespace name");
        var target = await db.Namespaces.SingleOrDefaultAsync(n => n.AppId == app.Id && n.Name == value)
            ?? throw ApiException.BadRequest($"No namespace {value} in this app to point at");
        if (target.Id == ns.Id) throw ApiException.BadRequest("A ref cannot point at its own namespace");
        return target.Id;
    }

    /// <summary>Applies a batch atomically against the namespace revision the client edited.</summary>
    public async Task<SaveResult> ApplyChanges(Org org, App app, Namespace ns, int revision,
        IReadOnlyList<ChangeRequest> changes, string actor)
    {
        if (ns.Revision != revision)
            throw ApiException.Conflict("This namespace changed. Discard your draft and reload before editing.");
        if (changes.Select(c => c.Key).Distinct().Count() != changes.Count)
            throw ApiException.BadRequest("Each key may appear only once in a save");

        var changed = 0;
        foreach (var change in changes)
        {
            var key = change.Key!;
            var row = await db.Variables.SingleOrDefaultAsync(v => v.NamespaceId == ns.Id && v.Key == key);
            if (change.IsDelete)
            {
                if (row is null) throw ApiException.Conflict($"{key} no longer exists");
                audit.Record(org, app, ns, actor, HistoryActions.Delete, row, row.Value, row.Secret);
                await db.SaveChangesAsync();
                db.Variables.Remove(row);
                await db.SaveChangesAsync();
                changed++;
                continue;
            }

            if (change.HasExplicitNull)
                throw ApiException.BadRequest("Updated fields cannot be null; omit them to keep the current value");
            if (row is null && !change.Value.IsSet) throw ApiException.BadRequest("value is required for a new variable");

            var kind = change.Type.IsSet ? change.Type.Value! : row?.Type ?? VariableTypes.String;
            var secret = change.Secret.IsSet ? change.Secret.Value!.Value : row?.Secret ?? false;
            var description = (change.Description.IsSet ? change.Description.Value! : row?.Description ?? "").Trim();
            var value = change.Value.IsSet ? change.Value.Value! : Plain(row!, org, app, ns);
            var targetId = await Validate(app, ns, kind, value, secret, description);
            if (row is not null && kind == row.Type && secret == row.Secret && description == row.Description
                && value == Plain(row, org, app, ns))
                continue;

            var (oldValue, oldSecret) = row is null ? ("", false) : (row.Value, row.Secret);
            var action = row is null ? HistoryActions.Create : HistoryActions.Update;
            // Once marked secret, the previous plaintext must not leak through history.
            if (row is not null && secret && !oldSecret)
            {
                oldValue = Encrypt(oldValue, org, app, ns, row.Key);
                oldSecret = true;
            }
            if (row is null)
            {
                row = new Variable { AppId = app.Id, NamespaceId = ns.Id, Key = key };
                db.Variables.Add(row);
            }
            row.Type = kind;
            row.Secret = secret;
            row.Description = description;
            row.Value = secret ? Encrypt(value, org, app, ns, row.Key) : value;
            row.RefNamespaceId = targetId;
            row.UpdatedBy = actor;
            row.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            audit.Record(org, app, ns, actor, action, row, oldValue, oldSecret);
            changed++;
        }
        if (changed > 0) ns.Revision++;
        await db.SaveChangesAsync();
        return new SaveResult(changed, ns.Revision);
    }

    /// <summary>Returns the plaintext value, auditing the access when it is a secret.</summary>
    public string Reveal(Org org, App app, Namespace ns, Variable row, string actor)
    {
        var value = Plain(row, org, app, ns);
        if (row.Secret) audit.Record(org, app, ns, actor, HistoryActions.Reveal, row);
        return value;
    }

    private static byte[] Context(Org org, App app, Namespace ns, string key) =>
        SecretCipher.Context(org.Name, app.Name, ns.Name, key);
}
