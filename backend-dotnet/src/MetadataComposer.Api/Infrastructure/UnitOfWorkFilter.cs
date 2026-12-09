using MetadataComposer.Data;

namespace MetadataComposer.Infrastructure;

/// <summary>
/// Runs each endpoint in one transaction and commits pending changes only if it returns
/// normally. Deferred database constraints are checked at commit and surface as 409.
/// </summary>
public sealed class UnitOfWorkFilter(MetadataDbContext db) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await next(context);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return result;
    }
}
