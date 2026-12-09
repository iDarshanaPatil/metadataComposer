using MetadataComposer.Data;
using MetadataComposer.Domain;

namespace MetadataComposer.Services;

/// <summary>Queues history rows; they are written with the rest of the request's unit of work.</summary>
public sealed class AuditLog(MetadataDbContext db)
{
    /// <param name="row">Must already be saved so its id can be referenced.</param>
    public void Record(Org org, App? app, Namespace? ns, string actor, string action,
        Variable? row = null, string oldValue = "", bool secret = false, string key = "") =>
        db.History.Add(new History
        {
            OrgId = org.Id,
            AppId = app?.Id,
            Namespace = ns?.Name ?? "",
            Key = row?.Key ?? key,
            VariableId = row?.Id,
            Action = action,
            OldValue = oldValue,
            Secret = secret,
            ChangedBy = actor,
        });
}
