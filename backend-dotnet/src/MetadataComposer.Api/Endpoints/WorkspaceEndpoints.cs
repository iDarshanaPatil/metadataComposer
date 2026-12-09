using MetadataComposer.Contracts;
using MetadataComposer.Data;
using MetadataComposer.Domain;
using MetadataComposer.Infrastructure;
using MetadataComposer.Security;
using MetadataComposer.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Endpoints;

public static class WorkspaceEndpoints
{
    public static void MapWorkspaceEndpoints(this IEndpointRouteBuilder routes)
    {
        var v1 = routes.MapGroup("/api/v1").RequireOwner().AddEndpointFilter<UnitOfWorkFilter>();
        MapOrgs(v1);
        MapNamespaces(v1);
        MapVariables(v1);
        MapReads(v1);
    }

    private static void MapOrgs(RouteGroupBuilder v1)
    {
        v1.MapGet("/orgs", (WorkspaceQueries queries) => queries.Orgs());
        v1.MapPost("/orgs", async (NamedRequest body, CurrentUser user, WorkspaceCommands commands) =>
            Results.Json(await commands.CreateOrg(body.Validated(), user.Name), statusCode: StatusCodes.Status201Created));
        v1.MapGet("/orgs/{org}", (string org, WorkspaceQueries queries) => queries.Org(org));
        v1.MapDelete("/orgs/{org}", async (string org, [FromBody] DeleteOrgRequest body, WorkspaceCommands commands) =>
        {
            await commands.DeleteOrg(org, body.Validated());
            return new DeletedResponse();
        });

        v1.MapGet("/orgs/{org}/apps", (string org, WorkspaceQueries queries) => queries.Apps(org));
        v1.MapPost("/orgs/{org}/apps", async (string org, NamedRequest body, CurrentUser user, WorkspaceCommands commands) =>
            Results.Json(await commands.CreateApp(org, body.Validated(), user.Name), statusCode: StatusCodes.Status201Created));
        v1.MapGet("/orgs/{org}/apps/{app}", (string org, string app, WorkspaceQueries queries) => queries.App(org, app));
        v1.MapDelete("/orgs/{org}/apps/{app}", async (string org, string app, CurrentUser user, WorkspaceCommands commands) =>
        {
            await commands.DeleteApp(org, app, user.Name);
            return new DeletedResponse();
        });
    }

    private static void MapNamespaces(RouteGroupBuilder v1)
    {
        v1.MapGet("/namespaces/{org}/{app}", (string org, string app, WorkspaceQueries queries) => queries.Namespaces(org, app));
        v1.MapPost("/namespaces/{org}/{app}", async (string org, string app, NamedRequest body, CurrentUser user,
            WorkspaceCommands commands) =>
            Results.Json(await commands.CreateNamespace(org, app, body.Validated(), user.Name),
                statusCode: StatusCodes.Status201Created));
        v1.MapDelete("/namespaces/{org}/{app}/{ns}", async (string org, string app, string ns, CurrentUser user,
            WorkspaceCommands commands) =>
        {
            await commands.DeleteNamespace(org, app, ns, user.Name);
            return new DeletedResponse();
        });
    }

    private static void MapVariables(RouteGroupBuilder v1)
    {
        const string path = "/variables/{org}/{app}/{ns}";

        v1.MapGet(path, (string org, string app, string ns, WorkspaceQueries queries) => queries.Variables(org, app, ns));

        v1.MapPost(path + "/batch", async (string org, string app, string ns, BatchRequest body, CurrentUser user,
            Scopes scopes, VariableService variables) =>
        {
            body.Validate();
            var (o, a, n) = await scopes.Namespace(org, app, ns, lockApp: true);
            return await variables.ApplyChanges(o, a, n, body.Revision!.Value, body.Changes!, user.Name);
        });

        v1.MapPut(path + "/{key}", async (string org, string app, string ns, string key, PutVariableRequest body,
            CurrentUser user, Scopes scopes, VariableService variables) =>
        {
            body.Validate();
            var (o, a, n) = await scopes.Namespace(org, app, ns, lockApp: true);
            if (!NamingRules.Key().IsMatch(key)) throw ApiException.BadRequest("Invalid variable key");
            return await variables.ApplyChanges(o, a, n, body.Revision!.Value, [body.ToChange(key)], user.Name);
        });

        v1.MapDelete(path + "/{key}", async (string org, string app, string ns, string key, string? revision,
            CurrentUser user, Scopes scopes, VariableService variables) =>
        {
            var expected = QueryValues.RequiredInt("revision", revision);
            var (o, a, n) = await scopes.Namespace(org, app, ns, lockApp: true);
            if (!NamingRules.Key().IsMatch(key) || expected < 0)
                throw ApiException.BadRequest("Invalid variable key or revision");
            return await variables.ApplyChanges(o, a, n, expected, [new ChangeRequest { Op = "delete", Key = key }], user.Name);
        });

        v1.MapPost(path + "/{key}/reveal", async (string org, string app, string ns, string key, CurrentUser user,
            Scopes scopes, VariableService variables, MetadataDbContext db) =>
        {
            var (o, a, n) = await scopes.Namespace(org, app, ns, lockApp: true);
            var row = await db.Variables.SingleOrDefaultAsync(v => v.NamespaceId == n.Id && v.Key == key)
                ?? throw ApiException.NotFound("Variable not found");
            return new RevealResponse(variables.Reveal(o, a, n, row, user.Name));
        });

        v1.MapPost("/copy", (CopyRequest body, CurrentUser user, CopyService copies) =>
        {
            body.Validate();
            return copies.Copy(body, user.Name);
        });
        v1.MapGet("/copy-targets/{org}/{app}/{ns}", (string org, string app, string ns, string? key, WorkspaceQueries queries) =>
            queries.CopyTargets(org, app, ns, key));
    }

    private static void MapReads(RouteGroupBuilder v1)
    {
        v1.MapGet("/history/{org}", (string org,
            [FromQuery(Name = "app_name")] string? appName,
            [FromQuery(Name = "namespace")] string? ns,
            string? key, string? person, string? before, WorkspaceQueries queries) =>
            queries.History(org, appName, ns, key, person, QueryValues.OptionalInt("before", before)));

        v1.MapGet("/config/{org}/{app}", (string org, string app, string? refs, string? expand, string? reveal,
            CurrentUser user, ConfigService config) =>
        {
            var expandLevel = QueryValues.OptionalInt("expand", expand) ?? 0;
            var revealSecrets = QueryValues.OptionalBool("reveal", reveal);
            if (expandLevel is not (0 or 1)) throw ApiException.BadRequest("expand must be 0 or 1");
            return config.Read(org, app, refs, expandLevel == 1, revealSecrets, user.Name);
        }).AllowReadToken();

        v1.MapGet("/tree", (WorkspaceQueries queries) => queries.Tree());
    }
}
