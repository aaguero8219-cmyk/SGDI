using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201020004_ConfirmacionYFirmaRemota : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "accion",
            table: "sesiones_firma_digital",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "descripcion",
            table: "sesiones_firma_digital",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "huella_cambio",
            table: "sesiones_firma_digital",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "accion",
            table: "sesiones_firma_digital");

        migrationBuilder.DropColumn(
            name: "descripcion",
            table: "sesiones_firma_digital");

        migrationBuilder.DropColumn(
            name: "huella_cambio",
            table: "sesiones_firma_digital");
    }
}
