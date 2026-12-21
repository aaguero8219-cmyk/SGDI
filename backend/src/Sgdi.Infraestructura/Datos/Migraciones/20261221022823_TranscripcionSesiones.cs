using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261221022823_TranscripcionSesiones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "transcripciones_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                proveedor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                intentos = table.Column<int>(type: "integer", nullable: false),
                duracion_segundos = table.Column<int>(type: "integer", nullable: true),
                segmentos = table.Column<string>(type: "text", nullable: true),
                propuesta = table.Column<string>(type: "text", nullable: true),
                solicitado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                iniciado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                terminado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_transcripciones_sesion", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_transcripciones_sesion_estado",
            table: "transcripciones_sesion",
            column: "estado");

        migrationBuilder.CreateIndex(
            name: "ix_transcripciones_sesion_sesion_id",
            table: "transcripciones_sesion",
            column: "sesion_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "transcripciones_sesion");
    }
}
