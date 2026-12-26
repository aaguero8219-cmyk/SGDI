using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226155432_ReportesProgramados : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "reportes_programados",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                seccion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                frecuencia = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                ultimo_envio = table.Column<DateOnly>(type: "date", nullable: true),
                ultimo_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reportes_programados", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_reportes_programados_usuario_id",
            table: "reportes_programados",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "reportes_programados");
    }
}
