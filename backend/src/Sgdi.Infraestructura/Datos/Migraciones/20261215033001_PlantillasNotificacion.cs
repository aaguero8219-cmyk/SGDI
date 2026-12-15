using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215033001_PlantillasNotificacion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "plantillas_notificacion",
            columns: table => new
            {
                tipo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                mensaje = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                modificado_por = table.Column<Guid>(type: "uuid", nullable: true),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plantillas_notificacion", x => x.tipo);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "plantillas_notificacion");
    }
}
