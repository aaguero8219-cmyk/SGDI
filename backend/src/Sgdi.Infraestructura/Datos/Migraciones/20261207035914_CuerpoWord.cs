using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261207035914_CuerpoWord : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "cuerpo_word_dek",
            table: "borradores",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "cuerpo_word_guardado_en",
            table: "borradores",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "cuerpo_word_kek",
            table: "borradores",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "cuerpo_word_proveedor",
            table: "borradores",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "cuerpo_word_sha256",
            table: "borradores",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "cuerpo_word_tamano",
            table: "borradores",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "cuerpo_word_ubicacion",
            table: "borradores",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "cuerpo_word_dek",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_guardado_en",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_kek",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_proveedor",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_sha256",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_tamano",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "cuerpo_word_ubicacion",
            table: "borradores");
    }
}
