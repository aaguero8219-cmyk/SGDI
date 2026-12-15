using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215165733_Suplencias : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "delegaciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                titular_id = table.Column<Guid>(type: "uuid", nullable: false),
                suplente_id = table.Column<Guid>(type: "uuid", nullable: false),
                desde = table.Column<DateOnly>(type: "date", nullable: false),
                hasta = table.Column<DateOnly>(type: "date", nullable: false),
                jefatura = table.Column<bool>(type: "boolean", nullable: false),
                motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                creada_por = table.Column<Guid>(type: "uuid", nullable: false),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revocada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocada_por = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_delegaciones", x => x.id);
                table.ForeignKey(
                    name: "fk_delegaciones_usuarios_suplente_id",
                    column: x => x.suplente_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_delegaciones_usuarios_titular_id",
                    column: x => x.titular_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_delegaciones_suplente_id_hasta",
            table: "delegaciones",
            columns: new[] { "suplente_id", "hasta" });

        migrationBuilder.CreateIndex(
            name: "ix_delegaciones_titular_id_hasta",
            table: "delegaciones",
            columns: new[] { "titular_id", "hasta" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "delegaciones");
    }
}
