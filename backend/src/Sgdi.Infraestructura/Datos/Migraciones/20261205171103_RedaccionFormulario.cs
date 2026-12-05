using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261205171103_RedaccionFormulario : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "campos",
            table: "plantillas",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "predeterminada",
            table: "plantillas",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "requiere_firma",
            table: "plantillas",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "solo_cuerpo",
            table: "plantillas",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "campos",
            table: "borradores",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "correos",
            table: "borradores",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "cuerpo_html",
            table: "borradores",
            type: "character varying(2000000)",
            maxLength: 2000000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "destinos",
            table: "borradores",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "enviado_destinos_en",
            table: "borradores",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "envio",
            table: "borradores",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "requiere_firma",
            table: "borradores",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "campos",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "predeterminada",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "requiere_firma",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "solo_cuerpo",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "campos",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "correos",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_html",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "destinos",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "enviado_destinos_en",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "envio",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "requiere_firma",
            table: "borradores");
    }
}
