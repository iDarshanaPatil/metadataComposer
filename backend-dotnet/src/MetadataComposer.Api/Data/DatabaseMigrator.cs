using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MetadataComposer.Data;

public static class DatabaseMigrator
{
    public static async Task MigrateAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MetadataDbContext>();
        await AdoptAlembicSchemaAsync(db);
        await db.Database.MigrateAsync();
    }

    /// <summary>
    /// Databases created by the Python backend already have the initial schema (Alembic
    /// revision 001). Record it as applied so EF does not try to create it again.
    /// </summary>
    private static async Task AdoptAlembicSchemaAsync(MetadataDbContext db)
    {
        var initial = db.Database.GetMigrations().First(id => id.EndsWith("_InitialSchema", StringComparison.Ordinal));
        var productVersion = ProductInfo.GetVersion();
        var sql = $"""
            DO $$
            BEGIN
              IF to_regclass('public.alembic_version') IS NOT NULL THEN
                IF EXISTS (SELECT 1 FROM alembic_version WHERE version_num = '001') THEN
                  CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" character varying(150) PRIMARY KEY,
                    "ProductVersion" character varying(32) NOT NULL);
                  INSERT INTO "__EFMigrationsHistory" VALUES ('{initial}', '{productVersion}') ON CONFLICT DO NOTHING;
                END IF;
              END IF;
            END $$
            """;
        await db.Database.ExecuteSqlRawAsync(sql);
    }
}
