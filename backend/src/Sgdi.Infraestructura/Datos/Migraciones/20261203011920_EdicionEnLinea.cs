using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261203011920_EdicionEnLinea : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "sesiones_edicion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_base = table.Column<int>(type: "integer", nullable: false),
                item_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                url_edicion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                nombre_archivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                iniciada_por = table.Column<Guid>(type: "uuid", nullable: false),
                iniciada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                cerrada_por = table.Column<Guid>(type: "uuid", nullable: true),
                cerrada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                version_resultado = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones_edicion", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_edicion_documento_id_estado",
            table: "sesiones_edicion",
            columns: new[] { "documento_id", "estado" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "sesiones_edicion");
    }
}
