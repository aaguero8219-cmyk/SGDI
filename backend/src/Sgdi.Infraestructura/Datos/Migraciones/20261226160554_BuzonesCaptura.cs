using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226160554_BuzonesCaptura : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "buzones_captura",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                servidor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                puerto = table.Column<int>(type: "integer", nullable: false),
                ssl = table.Column<bool>(type: "boolean", nullable: false),
                usuario = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                contrasena_cifrada = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                carpeta = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                carpeta_capturados = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                responsable_id = table.Column<Guid>(type: "uuid", nullable: false),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                archivar_por_numero = table.Column<bool>(type: "boolean", nullable: false),
                remitentes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                ultima_revision = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultimo_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                capturados = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_buzones_captura", x => x.id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "buzones_captura");
    }
}
