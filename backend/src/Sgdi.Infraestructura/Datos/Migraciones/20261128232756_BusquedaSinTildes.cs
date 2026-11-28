using Microsoft.EntityFrameworkCore.Migrations;


#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128232756_BusquedaSinTildes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Español con raíces y sin distinguir tildes: «garantia» encuentra «garantía».
        migrationBuilder.Sql("""
            CREATE EXTENSION IF NOT EXISTS unaccent;
            DO $$ BEGIN
              IF NOT EXISTS (SELECT 1 FROM pg_ts_config WHERE cfgname = 'sgdi_es') THEN
                CREATE TEXT SEARCH CONFIGURATION sgdi_es (COPY = spanish);
                ALTER TEXT SEARCH CONFIGURATION sgdi_es ALTER MAPPING FOR hword, hword_part, word WITH unaccent, spanish_stem;
              END IF;
            END $$;
            DROP INDEX IF EXISTS ix_contenidos_texto_vector;
            ALTER TABLE contenidos_texto DROP COLUMN vector;
            ALTER TABLE contenidos_texto ADD COLUMN vector tsvector GENERATED ALWAYS AS (to_tsvector('sgdi_es'::regconfig, coalesce(texto, ''))) STORED;
            CREATE INDEX ix_contenidos_texto_vector ON contenidos_texto USING GIN (vector);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS ix_contenidos_texto_vector;
            ALTER TABLE contenidos_texto DROP COLUMN vector;
            ALTER TABLE contenidos_texto ADD COLUMN vector tsvector GENERATED ALWAYS AS (to_tsvector('spanish'::regconfig, coalesce(texto, ''))) STORED;
            CREATE INDEX ix_contenidos_texto_vector ON contenidos_texto USING GIN (vector);
            DROP TEXT SEARCH CONFIGURATION IF EXISTS sgdi_es;
            """);
    }
}