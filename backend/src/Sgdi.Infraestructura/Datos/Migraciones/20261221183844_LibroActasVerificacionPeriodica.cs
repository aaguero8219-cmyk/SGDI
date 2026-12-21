using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261221183844_LibroActasVerificacionPeriodica : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "verificacion_alteradas",
            table: "libros_actas",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "verificacion_sin_leer",
            table: "libros_actas",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "verificado_en",
            table: "libros_actas",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "verificacion_alteradas",
            table: "libros_actas");

        migrationBuilder.DropColumn(
            name: "verificacion_sin_leer",
            table: "libros_actas");

        migrationBuilder.DropColumn(
            name: "verificado_en",
            table: "libros_actas");
    }
}
