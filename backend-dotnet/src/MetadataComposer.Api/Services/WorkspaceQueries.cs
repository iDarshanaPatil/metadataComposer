using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Services;

/// <summary>Read models. Secret values are always masked here; use reveal or config to read them.</summary>
public sealed class WorkspaceQueries(MetadataDbContext db, Scopes scopes)
{
    private const int HistoryPageSize = 100;
    private const int TreeValueLength = 32;

    public Task<List<OrgSummary>> Orgs() => scopes.Orgs.AsNoTracking()
        .OrderBy(o => o.Name)
        .Select(o => new OrgSummary(o.Id, o.Name, db.Apps.Count(a => a.OrgId == o.Id)))
        .ToListAsync();

    public async Task<IdName> Org(string name)
    {
        var org = await scopes.Org(name);
        return new IdName(org.Id, org.Name);
    }

    public async Task<List<AppSummary>> Apps(string orgName)
    {
        var org = await scopes.Org(orgName);
        return await db.Apps.AsNoTracking()
            .Where(a => a.OrgId == org.Id)
            .OrderBy(a => a.Id)
            .Select(a => new AppSummary(a.Id, a.Name, db.Namespaces.Count(n => n.AppId == a.Id)))
            .ToListAsync();
    }

    public async Task<IdName> App(string orgName, string appName)
    {
        var (_, app) = await scopes.App(orgName, appName);
        return new IdName(app.Id, app.Name);
    }

    public async Task<List<NamespaceSummary>> Namespaces(string orgName, string appName)
    {
        var (_, app) = await scopes.App(orgName, appName);
        return await db.Namespaces.AsNoTracking()
            .Where(n => n.AppId == app.Id)
            .OrderBy(n => n.Name != Namespace.Default).ThenBy(n => n.Name)
            .Select(n => new NamespaceSummary(n.Id, n.Name, n.Revision, db.Variables.Count(v => v.NamespaceId == n.Id)))
            .ToListAsync();
    }

    public async Task<VariableList> Variables(string orgName, string appName, string nsName)
    {
        var (_, _, ns) = await scopes.Namespace(orgName, appName, nsName);
        var rows = await db.Variables.AsNoTracking()
            .Where(v => v.NamespaceId == ns.Id)
            .OrderBy(v => v.Id)
            .Select(v => new VariableView(v.Id, v.Key, v.Type, v.Secret ? null : v.Value, v.Secret, v.Description,
                v.UpdatedBy, v.UpdatedAt))
            .ToListAsync();
        return new VariableList(ns.Revision, rows);
    }

    /// <summary>Apps in the same org that could receive the namespace (or key) without overwriting anything.</summary>
    public async Task<List<string>> CopyTargets(string orgName, string appName, string nsName, string? key)
    {
        var (org, app, _) = await scopes.Namespace(orgName, appName, nsName);
        var candidates = await db.Apps.AsNoTracking()
            .Where(a => a.OrgId == org.Id && a.Id != app.Id)
            .OrderBy(a => a.Id)
            .Select(a => new
            {
                a.Name,
                Namespace = db.Namespaces.Where(n => n.AppId == a.Id && n.Name == nsName).Select(n => (int?)n.Id).FirstOrDefault(),
            })
            .ToListAsync();

        var result = new List<string>();
        foreach (var candidate in candidates)
        {
            var eligible = key is null
                ? candidate.Namespace is null
                : candidate.Namespace is { } nsId && !await db.Variables.AnyAsync(v => v.NamespaceId == nsId && v.Key == key);
            if (eligible) result.Add(candidate.Name);
        }
        return result;
    }

    public async Task<List<HistoryEntry>> History(string orgName, string? appName, string? ns, string? key,
        string? person, int? before)
    {
        var org = await scopes.Org(orgName);
        var query =
            from h in db.History.AsNoTracking()
            join a in db.Apps on h.AppId equals (int?)a.Id into apps
            from a in apps.DefaultIfEmpty()
            where h.OrgId == org.Id
            select new { Entry = h, App = a == null ? null : a.Name };

        if (!string.IsNullOrEmpty(appName)) query = query.Where(x => x.App == appName);
        if (!string.IsNullOrEmpty(ns)) query = query.Where(x => x.Entry.Namespace == ns);
        if (!string.IsNullOrEmpty(key)) query = query.Where(x => x.Entry.Key == key);
        if (!string.IsNullOrEmpty(person)) query = query.Where(x => x.Entry.ChangedBy == person);
        if (before is { } id and not 0) query = query.Where(x => x.Entry.Id < id);

        return await query
            .OrderByDescending(x => x.Entry.Id)
            .Take(HistoryPageSize)
            .Select(x => new HistoryEntry(x.Entry.Id, x.App, x.Entry.Namespace, x.Entry.Key, x.Entry.Action,
                x.Entry.Secret ? "secret" : x.Entry.OldValue, x.Entry.Secret, x.Entry.ChangedAt, x.Entry.ChangedBy))
            .ToListAsync();
    }

    /// <summary>The whole workspace as a hierarchy. Sorting happens in SQL to keep the database collation.</summary>
    public async Task<TreeNode> Tree()
    {
        var mine = scopes.Orgs.Select(o => o.Id);
        var orgs = await scopes.Orgs.AsNoTracking().OrderBy(o => o.Name).ToListAsync();
        var apps = (await db.Apps.AsNoTracking().Where(a => mine.Contains(a.OrgId))
            .OrderBy(a => a.Name).ToListAsync()).ToLookup(a => a.OrgId);
        var namespaces = (await db.Namespaces.AsNoTracking().Where(n => mine.Contains(n.OrgId))
            .OrderBy(n => n.Name != Namespace.Default).ThenBy(n => n.Name).ToListAsync()).ToLookup(n => n.AppId);
        var variables = (await db.Variables.AsNoTracking()
            .Where(v => db.Apps.Any(a => a.Id == v.AppId && mine.Contains(a.OrgId)))
            .OrderBy(v => v.Key).ToListAsync()).ToLookup(v => v.NamespaceId);

        var root = new TreeNode("root", "root", "Workspace", []);
        foreach (var org in orgs)
        {
            var orgNode = new TreeNode($"o:{org.Name}", "org", org.Name, []);
            root.Children.Add(orgNode);
            foreach (var app in apps[org.Id])
            {
                var appNode = new TreeNode($"a:{org.Name}/{app.Name}", "app", app.Name, []);
                orgNode.Children.Add(appNode);
                foreach (var ns in namespaces[app.Id])
                {
                    var rows = variables[ns.Id].ToList();
                    var nsNode = new TreeNode($"n:{org.Name}/{app.Name}/{ns.Name}", "namespace", ns.Name, [], Count: rows.Count);
                    appNode.Children.Add(nsNode);
                    foreach (var row in rows)
                    {
                        var value = row.Secret ? "••••••" : row.Type == VariableTypes.Ref ? "ref:" + row.Value : row.Value;
                        nsNode.Children.Add(new TreeNode($"{nsNode.Id}:{row.Key}", "variable",
                            $"{row.Key} = {Truncate(value)}", [], Secret: row.Secret));
                    }
                }
            }
        }
        return root;
    }

    private static string Truncate(string value)
    {
        var runes = value.EnumerateRunes().ToList();
        return runes.Count <= TreeValueLength ? value : string.Concat(runes.Take(TreeValueLength)) + "…";
    }
}
