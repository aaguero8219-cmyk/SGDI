using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261220032650_AcuerdosRelease2 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "firmeza_al_firmar_acta",
            table: "organos_colegiados",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "publicar_en_portal",
            table: "organos_colegiados",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "dias_restantes_al_suspender",
            table: "acuerdos",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "estado_antes_de_suspender",
            table: "acuerdos",
            type: "character varying(18)",
            maxLength: 18,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "motivo_suspension",
            table: "acuerdos",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "suspendido_en",
            table: "acuerdos",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "firmeza_al_firmar_acta",
            table: "organos_colegiados");

        migrationBuilder.DropColumn(
            name: "publicar_en_portal",
            table: "organos_colegiados");

        migrationBuilder.DropColumn(
            name: "dias_restantes_al_suspender",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "estado_antes_de_suspender",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "motivo_suspension",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "suspendido_en",
            table: "acuerdos");
    }
}
