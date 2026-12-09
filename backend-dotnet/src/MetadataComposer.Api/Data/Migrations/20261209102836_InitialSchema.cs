using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MetadataComposer.Data.Migrations
{
    /// <summary>
    /// The schema created by the Python backend's Alembic revision 001, including row
    /// constraints and cross-row guard triggers. Existing databases at that revision are
    /// adopted by <see cref="DatabaseMigrator"/> instead of running this.
    /// </summary>
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE orgs (
                    id serial CONSTRAINT orgs_pkey PRIMARY KEY,
                    name text NOT NULL CONSTRAINT orgs_name_key UNIQUE,
                    created_at timestamp with time zone NOT NULL,
                    CONSTRAINT org_name CHECK (name ~ '^[a-z0-9][a-z0-9-]{0,62}$')
                );

                CREATE TABLE apps (
                    id serial CONSTRAINT apps_pkey PRIMARY KEY,
                    org_id integer NOT NULL CONSTRAINT apps_org_id_fkey REFERENCES orgs(id) ON DELETE CASCADE,
                    name text NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    CONSTRAINT apps_org_id_name_key UNIQUE (org_id, name),
                    CONSTRAINT apps_id_org_id_key UNIQUE (id, org_id),
                    CONSTRAINT app_name CHECK (name ~ '^[a-z0-9][a-z0-9-]{0,62}$' AND name <> 'settings')
                );

                CREATE TABLE namespaces (
                    id serial CONSTRAINT namespaces_pkey PRIMARY KEY,
                    org_id integer NOT NULL,
                    app_id integer NOT NULL,
                    name text NOT NULL,
                    revision integer NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    CONSTRAINT namespaces_app_id_org_id_fkey FOREIGN KEY (app_id, org_id)
                        REFERENCES apps(id, org_id) ON DELETE CASCADE,
                    CONSTRAINT namespaces_app_id_name_key UNIQUE (app_id, name),
                    CONSTRAINT namespaces_id_app_id_key UNIQUE (id, app_id),
                    CONSTRAINT namespace_name CHECK (name ~ '^[a-z0-9][a-z0-9-]{0,62}$')
                );
                CREATE INDEX ix_namespaces_app_id ON namespaces (app_id);

                CREATE TABLE variables (
                    id serial CONSTRAINT variables_pkey PRIMARY KEY,
                    app_id integer NOT NULL,
                    namespace_id integer NOT NULL,
                    key text NOT NULL,
                    type character varying(10) NOT NULL,
                    value text NOT NULL,
                    secret boolean NOT NULL,
                    description text NOT NULL,
                    ref_namespace_id integer,
                    updated_at timestamp with time zone NOT NULL,
                    updated_by text NOT NULL,
                    CONSTRAINT variables_namespace_id_app_id_fkey FOREIGN KEY (namespace_id, app_id)
                        REFERENCES namespaces(id, app_id) ON DELETE CASCADE,
                    CONSTRAINT variables_ref_namespace_id_app_id_fkey FOREIGN KEY (ref_namespace_id, app_id)
                        REFERENCES namespaces(id, app_id) DEFERRABLE INITIALLY DEFERRED,
                    CONSTRAINT variables_namespace_id_key_key UNIQUE (namespace_id, key),
                    CONSTRAINT variable_key CHECK (key ~ '^[A-Za-z_][A-Za-z0-9_]{0,127}$'),
                    CONSTRAINT variable_type CHECK (type IN ('string', 'number', 'boolean', 'ref')),
                    CONSTRAINT valid_ref CHECK (
                        (type = 'ref' AND ref_namespace_id IS NOT NULL AND NOT secret AND ref_namespace_id <> namespace_id)
                        OR (type <> 'ref' AND ref_namespace_id IS NULL)),
                    CONSTRAINT description_length CHECK (char_length(description) <= 500 AND description = btrim(description)),
                    CONSTRAINT value_length CHECK (secret OR octet_length(value) <= 65536),
                    CONSTRAINT secret_envelope CHECK (NOT secret OR value ~ '^v1\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*$'),
                    CONSTRAINT boolean_value CHECK (secret OR type <> 'boolean' OR value IN ('true', 'false')),
                    CONSTRAINT number_value CHECK (secret OR type <> 'number'
                        OR value ~ '^[+-]?([0-9]+([.][0-9]*)?|[.][0-9]+)([eE][+-]?[0-9]+)?$')
                );

                CREATE TABLE history (
                    id serial CONSTRAINT history_pkey PRIMARY KEY,
                    org_id integer NOT NULL CONSTRAINT history_org_id_fkey REFERENCES orgs(id) ON DELETE CASCADE,
                    app_id integer CONSTRAINT history_app_id_fkey REFERENCES apps(id) ON DELETE CASCADE,
                    variable_id integer CONSTRAINT history_variable_id_fkey REFERENCES variables(id) ON DELETE SET NULL,
                    namespace text NOT NULL,
                    key text NOT NULL,
                    action character varying(10) NOT NULL,
                    old_value text NOT NULL,
                    secret boolean NOT NULL,
                    changed_at timestamp with time zone NOT NULL,
                    changed_by text NOT NULL,
                    CONSTRAINT history_action CHECK (action IN ('create', 'update', 'delete', 'reveal'))
                );
                CREATE INDEX history_scope_date ON history (org_id, app_id, changed_at);
                CREATE INDEX history_variable ON history (variable_id);
                """);

            migrationBuilder.Sql("""
                CREATE FUNCTION check_default_namespace() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE app_to_check integer;
                BEGIN
                  IF TG_TABLE_NAME = 'apps' THEN app_to_check := NEW.id;
                  ELSE app_to_check := OLD.app_id; END IF;
                  IF EXISTS (SELECT 1 FROM apps WHERE id=app_to_check) AND
                     (SELECT count(*) FROM namespaces WHERE app_id=app_to_check AND name='default') <> 1 THEN
                    RAISE EXCEPTION 'Every app must have exactly one default namespace' USING ERRCODE='23514';
                  END IF;
                  RETURN NULL;
                END $$;

                CREATE CONSTRAINT TRIGGER app_default_guard AFTER INSERT ON apps
                  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_default_namespace();
                CREATE CONSTRAINT TRIGGER namespace_default_guard AFTER DELETE OR UPDATE ON namespaces
                  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_default_namespace();

                CREATE FUNCTION check_ref_name() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF NEW.type='ref' AND NOT EXISTS (SELECT 1 FROM namespaces WHERE id=NEW.ref_namespace_id AND name=NEW.value AND app_id=NEW.app_id) THEN
                    RAISE EXCEPTION 'Ref target does not match namespace' USING ERRCODE='23514';
                  END IF;
                  RETURN NEW;
                END $$;
                CREATE TRIGGER variable_ref_guard BEFORE INSERT OR UPDATE ON variables
                  FOR EACH ROW EXECUTE FUNCTION check_ref_name();

                CREATE FUNCTION immutable_names() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF NEW.name <> OLD.name THEN RAISE EXCEPTION 'Names are immutable' USING ERRCODE='23514'; END IF;
                  RETURN NEW;
                END $$;
                CREATE TRIGGER orgs_name_guard BEFORE UPDATE ON orgs FOR EACH ROW EXECUTE FUNCTION immutable_names();
                CREATE TRIGGER apps_name_guard BEFORE UPDATE ON apps FOR EACH ROW EXECUTE FUNCTION immutable_names();
                CREATE TRIGGER namespaces_name_guard BEFORE UPDATE ON namespaces FOR EACH ROW EXECUTE FUNCTION immutable_names();

                -- Allow FK SET NULL after variable deletion, but forbid changes to audit content.
                CREATE FUNCTION protect_history() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP='UPDATE' AND (to_jsonb(NEW)-'variable_id') = (to_jsonb(OLD)-'variable_id')
                    AND NEW.variable_id IS NULL AND NOT EXISTS (SELECT 1 FROM variables WHERE id=OLD.variable_id) THEN RETURN NEW; END IF;
                  IF TG_OP='DELETE' AND (NOT EXISTS (SELECT 1 FROM orgs WHERE id=OLD.org_id)
                    OR (OLD.app_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM apps WHERE id=OLD.app_id))) THEN RETURN OLD; END IF;
                  RAISE EXCEPTION 'History is append-only' USING ERRCODE='23514';
                END $$;
                CREATE TRIGGER history_guard BEFORE UPDATE OR DELETE ON history
                  FOR EACH ROW EXECUTE FUNCTION protect_history();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS history, variables, namespaces, apps, orgs CASCADE;
                DROP FUNCTION IF EXISTS protect_history(), immutable_names(), check_ref_name(), check_default_namespace() CASCADE;
                """);
        }
    }
}
