using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215020923_VistasGuardadas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "vistas_guardadas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                definicion = table.Column<string>(type: "text", nullable: false),
                compartida = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_vistas_guardadas", x => x.id);
                table.ForeignKey(
                    name: "fk_vistas_guardadas_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_vistas_guardadas_unidad_id_compartida",
            table: "vistas_guardadas",
            columns: new[] { "unidad_id", "compartida" });

        migrationBuilder.CreateIndex(
            name: "ix_vistas_guardadas_usuario_id",
            table: "vistas_guardadas",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "vistas_guardadas");
    }
}
