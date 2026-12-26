using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226040223_FirmaAportesMunicipales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "firma_detalle",
            table: "aportes_municipales",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "firma_estado",
            table: "aportes_municipales",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "sin_firma");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "firma_detalle",
            table: "aportes_municipales");

        migrationBuilder.DropColumn(
            name: "firma_estado",
            table: "aportes_municipales");
    }
}
