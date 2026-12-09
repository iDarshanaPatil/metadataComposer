using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MetadataComposer.Data;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without app secrets or a database.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MetadataDbContext>
{
    public MetadataDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<MetadataDbContext>().UseNpgsql("Host=localhost").Options);
}
