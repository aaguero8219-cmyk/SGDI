using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201180230_ProductorEnActas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "productor",
            table: "actas_expedientes",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "productor",
            table: "actas_documentos",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "productor",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "productor",
            table: "actas_documentos");
    }
}
