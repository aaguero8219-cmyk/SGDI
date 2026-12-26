using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226150231_AccesoExigeFirma : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "exige_firma",
            table: "accesos_expediente",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "exige_firma",
            table: "accesos_expediente");
    }
}
