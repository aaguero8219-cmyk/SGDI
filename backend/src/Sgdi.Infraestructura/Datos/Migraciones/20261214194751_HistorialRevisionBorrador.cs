using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261214194751_HistorialRevisionBorrador : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ronda",
            table: "borradores",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "eventos_borrador",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                borrador_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                ronda = table.Column<int>(type: "integer", nullable: false),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                texto = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                cambios = table.Column<string>(type: "jsonb", nullable: true),
                version_autor = table.Column<string>(type: "jsonb", nullable: true),
                actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_eventos_borrador", x => x.id);
                table.ForeignKey(
                    name: "fk_eventos_borrador_borradores_borrador_id",
                    column: x => x.borrador_id,
                    principalTable: "borradores",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_eventos_borrador_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_eventos_borrador_borrador_id_creado_en",
            table: "eventos_borrador",
            columns: new[] { "borrador_id", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_eventos_borrador_usuario_id",
            table: "eventos_borrador",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "eventos_borrador");

        migrationBuilder.DropColumn(
            name: "ronda",
            table: "borradores");
    }
}
