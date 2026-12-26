using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226160028_CopiaAutenticaDigitalizacion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "copia_autentica",
            table: "lotes_digitalizacion",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "escaner",
            table: "lotes_digitalizacion",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modo_color",
            table: "lotes_digitalizacion",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "resolucion_ppi",
            table: "lotes_digitalizacion",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "copia_autentica",
            table: "lotes_digitalizacion");

        migrationBuilder.DropColumn(
            name: "escaner",
            table: "lotes_digitalizacion");

        migrationBuilder.DropColumn(
            name: "modo_color",
            table: "lotes_digitalizacion");

        migrationBuilder.DropColumn(
            name: "resolucion_ppi",
            table: "lotes_digitalizacion");
    }
}
