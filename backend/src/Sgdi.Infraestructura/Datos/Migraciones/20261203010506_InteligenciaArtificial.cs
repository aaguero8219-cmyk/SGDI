using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261203010506_InteligenciaArtificial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "incrustaciones_documento",
            columns: table => new
            {
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                modelo = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                dimensiones = table.Column<int>(type: "integer", nullable: false),
                vector = table.Column<byte[]>(type: "bytea", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "incrustaciones_documento");
    }
}
