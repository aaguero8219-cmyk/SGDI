using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261210173011_ResumenIngreso : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "pendientes_pospuestos",
            columns: table => new
            {
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                clave = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_pendientes_pospuestos", x => new { x.usuario_id, x.clave });
                table.ForeignKey(
                    name: "fk_pendientes_pospuestos_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "pendientes_pospuestos");
    }
}
