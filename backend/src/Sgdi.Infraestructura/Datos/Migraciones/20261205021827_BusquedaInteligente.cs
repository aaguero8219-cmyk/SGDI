using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261205021827_BusquedaInteligente : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "incrustaciones_documento");

        migrationBuilder.CreateTable(
            name: "fragmentos_semanticos",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                entidad_tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                entidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                indice = table.Column<int>(type: "integer", nullable: false),
                texto = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                modelo = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                vector = table.Column<byte[]>(type: "bytea", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_fragmentos_semanticos", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_fragmentos_semanticos_entidad_tipo_entidad_id",
            table: "fragmentos_semanticos",
            columns: new[] { "entidad_tipo", "entidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_fragmentos_semanticos_modelo",
            table: "fragmentos_semanticos",
            column: "modelo");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "fragmentos_semanticos");

        migrationBuilder.CreateTable(
            name: "incrustaciones_documento",
            columns: table => new
            {
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                dimensiones = table.Column<int>(type: "integer", nullable: false),
                modelo = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                vector = table.Column<byte[]>(type: "bytea", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_incrustaciones_documento", x => x.documento_id);
                table.ForeignKey(
                    name: "fk_incrustaciones_documento_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }
}
