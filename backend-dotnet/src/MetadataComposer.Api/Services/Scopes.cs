using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;
using MetadataComposer.Security;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

/// <summary>
/// Resolves org/app/namespace path segments within the current user's workspace, optionally
/// locking the app row for the transaction.
/// </summary>
public sealed class Scopes(MetadataDbContext db, CurrentUserAccessor current)
{
    public int UserId => current.User.Id;

    public IQueryable<Org> Orgs
    {
        get
        {
            var userId = UserId;
            return db.Orgs.Where(o => o.UserId == userId);
        }
    }

    public async Task<Org> Org(string name) =>
        await Orgs.SingleOrDefaultAsync(o => o.Name == name) ?? throw ApiException.NotFound("Org not found");

    public async Task<(Org Org, App App)> App(string orgName, string appName, bool lockApp = false)
    {
        var org = await Org(orgName);
        var app = lockApp
            ? (await db.Apps.FromSql($"SELECT * FROM apps WHERE org_id = {org.Id} AND name = {appName} FOR UPDATE").ToListAsync()).SingleOrDefault()
            : await db.Apps.SingleOrDefaultAsync(a => a.OrgId == org.Id && a.Name == appName);
        return (org, app ?? throw ApiException.NotFound("App not found"));
    }

    public async Task<(Org Org, App App, Namespace Ns)> Namespace(string orgName, string appName, string nsName, bool lockApp = false)
    {
        var (org, app) = await App(orgName, appName, lockApp);
        var ns = await db.Namespaces.SingleOrDefaultAsync(n => n.AppId == app.Id && n.Name == nsName)
            ?? throw ApiException.NotFound("Namespace not found");
        return (org, app, ns);
    }
}
