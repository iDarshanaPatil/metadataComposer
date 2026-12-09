using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

/// <summary>Copies a namespace or a single variable between apps of one org, never overwriting.</summary>
public sealed class CopyService(MetadataDbContext db, Scopes scopes, VariableService variables, AuditLog audit)
{
    public async Task<CopyResult> Copy(CopyRequest request, string actor)
    {
        var org = await scopes.Org(request.Org!);
        // Lock both apps in id order to avoid opposite-direction copy deadlocks.
        var apps = await db.Apps.FromSql($"""
            SELECT * FROM apps WHERE org_id = {org.Id} AND name IN ({request.SourceApp}, {request.TargetApp})
            ORDER BY id FOR UPDATE
            """).ToListAsync();
        if (request.SourceApp == request.TargetApp) throw ApiException.BadRequest("Pick a different app to copy to");
        if (apps.Count != 2) throw ApiException.NotFound("App not found");
        var source = apps.Single(a => a.Name == request.SourceApp);
        var target = apps.Single(a => a.Name == request.TargetApp);

        var ns = await db.Namespaces.SingleOrDefaultAsync(n => n.AppId == source.Id && n.Name == request.Namespace)
            ?? throw ApiException.NotFound("Namespace not found");
        var dest = await db.Namespaces.SingleOrDefaultAsync(n => n.AppId == target.Id && n.Name == request.Namespace);

        List<Variable> rows;
        if (request.Key is null)
        {
            if (dest is not null)
                throw ApiException.Conflict($"{target.Name} already has {ns.Name}; nothing was overwritten");
            dest = new Namespace { OrgId = org.Id, AppId = target.Id, Name = ns.Name };
            db.Namespaces.Add(dest);
            await db.SaveChangesAsync();
            rows = await db.Variables.Where(v => v.NamespaceId == ns.Id).OrderBy(v => v.Id).ToListAsync();
            audit.Record(org, target, dest, actor, HistoryActions.Create);
        }
        else
        {
            if (dest is null)
                throw ApiException.BadRequest($"{target.Name} has no namespace {ns.Name}; copy the namespace instead");
            if (await db.Variables.AnyAsync(v => v.NamespaceId == dest.Id && v.Key == request.Key))
                throw ApiException.Conflict($"{target.Name} already has {ns.Name}.{request.Key}; nothing was overwritten");
            var row = await db.Variables.SingleOrDefaultAsync(v => v.NamespaceId == ns.Id && v.Key == request.Key)
                ?? throw ApiException.NotFound("Variable not found");
            rows = [row];
        }

        foreach (var row in rows)
        {
            var value = variables.Plain(row, org, source, ns);
            var refId = await variables.Validate(target, dest, row.Type, value, row.Secret, row.Description);
            var copied = new Variable
            {
                AppId = target.Id,
                NamespaceId = dest.Id,
                Key = row.Key,
                Type = row.Type,
                Secret = row.Secret,
                Value = row.Secret ? variables.Encrypt(value, org, target, dest, row.Key) : value,
                Description = row.Description,
                RefNamespaceId = refId,
                UpdatedBy = actor,
            };
            db.Variables.Add(copied);
            await db.SaveChangesAsync();
            audit.Record(org, target, dest, actor, HistoryActions.Create, copied);
        }
        dest.Revision++;
        return new CopyResult(rows.Count);
    }
}
