using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201013235_IntegracionesPantalla : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ajustes_integracion",
            columns: table => new
            {
                clave = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                valor = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                cifrado = table.Column<bool>(type: "boolean", nullable: false),
                modificado_por = table.Column<Guid>(type: "uuid", nullable: true),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ajustes_integracion", x => x.clave);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ajustes_integracion");
    }
}
