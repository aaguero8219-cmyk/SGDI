using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261205021249_ReplicasRepositorios : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "replicas_version",
            columns: table => new
            {
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                copiada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tamano = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_replicas_version", x => new { x.version_id, x.proveedor });
                table.ForeignKey(
                    name: "fk_replicas_version_versiones_version_id",
                    column: x => x.version_id,
                    principalTable: "versiones_documento",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_replicas_version_proveedor",
            table: "replicas_version",
            column: "proveedor");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "replicas_version");
    }
}
