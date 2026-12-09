using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261209033539_AvisosPorCorreo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "correo_categorias_desactivadas",
            table: "usuarios",
            type: "text[]",
            nullable: false,
            defaultValueSql: "'{}'");

        migrationBuilder.AddColumn<string>(
            name: "id_correo_externo",
            table: "notificaciones",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_id_correo_externo",
            table: "notificaciones",
            column: "id_correo_externo",
            filter: "id_correo_externo IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_notificaciones_id_correo_externo",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "correo_categorias_desactivadas",
            table: "usuarios");

        migrationBuilder.DropColumn(
            name: "id_correo_externo",
            table: "notificaciones");
    }
}
