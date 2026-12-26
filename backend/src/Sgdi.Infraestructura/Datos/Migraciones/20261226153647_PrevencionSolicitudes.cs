using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226153647_PrevencionSolicitudes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "prevencion",
            table: "solicitudes_informacion",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "prevenida_en",
            table: "solicitudes_informacion",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "subsanacion",
            table: "solicitudes_informacion",
            type: "character varying(4000)",
            maxLength: 4000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "subsanada_en",
            table: "solicitudes_informacion",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "subsanar_antes",
            table: "solicitudes_informacion",
            type: "date",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "prevencion",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "prevenida_en",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "subsanacion",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "subsanada_en",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "subsanar_antes",
            table: "solicitudes_informacion");
    }
}
