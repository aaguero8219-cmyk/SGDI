using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261210023436_HistorialCorreos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "correo_confirmado_en",
            table: "notificaciones",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "correo_destino",
            table: "notificaciones",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_creado_en",
            table: "notificaciones",
            column: "creado_en");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_notificaciones_creado_en",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "correo_confirmado_en",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "correo_destino",
            table: "notificaciones");
    }
}
