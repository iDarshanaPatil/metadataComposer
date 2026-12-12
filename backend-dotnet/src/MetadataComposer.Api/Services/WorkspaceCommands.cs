using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

/// <summary>Creates and deletes orgs, apps and namespaces.</summary>
public sealed class WorkspaceCommands(MetadataDbContext db, Scopes scopes, AuditLog audit)
{
    public async Task<NameResponse> CreateOrg(string name, string actor)
    {
        var org = new Org { UserId = scopes.UserId, Name = name };
        db.Orgs.Add(org);
        await db.SaveChangesAsync();
        audit.Record(org, null, null, actor, HistoryActions.Create, key: org.Name);
        return new NameResponse(org.Name);
    }

    public async Task DeleteOrg(string name, string confirmation)
    {
        var org = await scopes.Org(name);
        if (confirmation != name) throw ApiException.BadRequest("Type the org name to confirm");
        db.Orgs.Remove(org);
    }

    public async Task<NameResponse> CreateApp(string orgName, string name, string actor)
    {
        if (name == "settings") throw ApiException.BadRequest("settings is reserved; pick another app name");
        var org = await scopes.Org(orgName);
        var app = new App { OrgId = org.Id, Name = name };
        db.Apps.Add(app);
        await db.SaveChangesAsync();
        var ns = new Namespace { OrgId = org.Id, AppId = app.Id, Name = Namespace.Default };
        db.Namespaces.Add(ns);
        await db.SaveChangesAsync();
        audit.Record(org, app, null, actor, HistoryActions.Create, key: app.Name);
        audit.Record(org, app, ns, actor, HistoryActions.Create);
        return new NameResponse(app.Name);
    }

    public async Task DeleteApp(string orgName, string appName, string actor)
    {
        var (org, app) = await scopes.App(orgName, appName, lockApp: true);
        // Org-level record survives the app's cascading history deletion.
        audit.Record(org, null, null, actor, HistoryActions.Delete, key: appName);
        await db.SaveChangesAsync();
        db.Apps.Remove(app);
    }

    public async Task<NameResponse> CreateNamespace(string orgName, string appName, string name, string actor)
    {
        if (name == Namespace.Default) throw ApiException.BadRequest("Every app already has its default namespace");
        var (org, app) = await scopes.App(orgName, appName, lockApp: true);
        var ns = new Namespace { OrgId = org.Id, AppId = app.Id, Name = name };
        db.Namespaces.Add(ns);
        await db.SaveChangesAsync();
        audit.Record(org, app, ns, actor, HistoryActions.Create);
        return new NameResponse(ns.Name);
    }

    public async Task DeleteNamespace(string orgName, string appName, string nsName, string actor)
    {
        var (org, app, ns) = await scopes.Namespace(orgName, appName, nsName, lockApp: true);
        if (ns.Name == Namespace.Default) throw ApiException.BadRequest("The default namespace cannot be deleted");
        var reference = await db.Variables.FirstOrDefaultAsync(v => v.RefNamespaceId == ns.Id);
        if (reference is not null)
            throw ApiException.BadRequest($"{ns.Name} is used by ref {reference.Key}; change those first");
        foreach (var row in await db.Variables.Where(v => v.NamespaceId == ns.Id).OrderBy(v => v.Id).ToListAsync())
            audit.Record(org, app, ns, actor, HistoryActions.Delete, row, row.Value, row.Secret);
        audit.Record(org, app, ns, actor, HistoryActions.Delete);
        await db.SaveChangesAsync();
        db.Namespaces.Remove(ns);
    }
}
