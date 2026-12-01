using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201015311_FirmaPorLote : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "lote",
            table: "sesiones_firma_digital",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "resultado",
            table: "sesiones_firma_digital",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "lote",
            table: "sesiones_firma_digital");

        migrationBuilder.DropColumn(
            name: "resultado",
            table: "sesiones_firma_digital");
    }
}
