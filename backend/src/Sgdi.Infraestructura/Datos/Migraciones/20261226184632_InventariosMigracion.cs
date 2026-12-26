using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226184632_InventariosMigracion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "inventarios_migracion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                descripcion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                carpetas = table.Column<int>(type: "integer", nullable: false),
                archivos = table.Column<int>(type: "integer", nullable: false),
                tamano = table.Column<long>(type: "bigint", nullable: false),
                datos = table.Column<string>(type: "text", nullable: false),
                mapeo = table.Column<string>(type: "text", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_inventarios_migracion", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_inventarios_migracion_creado_por_creado_en",
            table: "inventarios_migracion",
            columns: new[] { "creado_por", "creado_en" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "inventarios_migracion");
    }
}
