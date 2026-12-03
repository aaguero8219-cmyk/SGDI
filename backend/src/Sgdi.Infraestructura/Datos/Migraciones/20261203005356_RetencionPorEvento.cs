using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261203005356_RetencionPorEvento : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "evento_nota",
            table: "expedientes",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "evento_registrado_por",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "fecha_evento",
            table: "expedientes",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "evento_retencion",
            table: "clasificacion",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "evento_nota",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "evento_registrado_por",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "fecha_evento",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "evento_retencion",
            table: "clasificacion");
    }
}
