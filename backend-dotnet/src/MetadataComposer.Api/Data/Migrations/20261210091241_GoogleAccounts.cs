using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MetadataComposer.Data.Migrations
{
    /// <summary>
    /// Google accounts with private workspaces. Existing orgs keep a null owner until the
    /// OWNER_EMAIL account signs in and claims them.
    /// </summary>
    public partial class GoogleAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE users (
                    id serial CONSTRAINT users_pkey PRIMARY KEY,
                    google_sub text NOT NULL CONSTRAINT users_google_sub_key UNIQUE,
                    email text NOT NULL,
                    name text NOT NULL,
                    picture_url text,
                    created_at timestamp with time zone NOT NULL
                );
                CREATE INDEX ix_users_email ON users (email);

                ALTER TABLE orgs ADD COLUMN user_id integer
                    CONSTRAINT orgs_user_id_fkey REFERENCES users(id) ON DELETE CASCADE;
                ALTER TABLE orgs DROP CONSTRAINT orgs_name_key;
                ALTER TABLE orgs ADD CONSTRAINT orgs_user_id_name_key UNIQUE NULLS NOT DISTINCT (user_id, name);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE orgs DROP CONSTRAINT orgs_user_id_name_key;
                ALTER TABLE orgs ADD CONSTRAINT orgs_name_key UNIQUE (name);
                ALTER TABLE orgs DROP COLUMN user_id;
                DROP TABLE users;
                """);
        }
    }
}
