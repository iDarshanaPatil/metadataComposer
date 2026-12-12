using System.Text.RegularExpressions;
using MetadataComposer.Domain;
using Microsoft.EntityFrameworkCore;

namespace MetadataComposer.Data;

/// <summary>
/// Maps entities onto the existing schema. Constraints, foreign keys and triggers live in
/// the SQL migrations rather than the EF model, so new migrations that change them must
/// use <c>migrationBuilder.Sql</c>.
/// </summary>
public sealed class MetadataDbContext(DbContextOptions<MetadataDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Org> Orgs => Set<Org>();
    public DbSet<App> Apps => Set<App>();
    public DbSet<Namespace> Namespaces => Set<Namespace>();
    public DbSet<Variable> Variables => Set<Variable>();
    public DbSet<History> History => Set<History>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.UseSerialColumns();
        model.Entity<User>().ToTable("users");
        model.Entity<Org>().ToTable("orgs");
        model.Entity<App>().ToTable("apps");
        model.Entity<Namespace>().ToTable("namespaces");
        model.Entity<Variable>().ToTable("variables");
        model.Entity<History>().ToTable("history");
        model.Entity<Variable>().Property(v => v.Type).HasMaxLength(10);
        model.Entity<History>().Property(h => h.Action).HasMaxLength(10);

        foreach (var entity in model.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
    }
}
