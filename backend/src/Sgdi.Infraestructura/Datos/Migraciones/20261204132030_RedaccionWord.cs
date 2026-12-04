using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261204132030_RedaccionWord : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "docx_dek",
            table: "plantillas",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_kek",
            table: "plantillas",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_proveedor",
            table: "plantillas",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_sha256",
            table: "plantillas",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "docx_tamano",
            table: "plantillas",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_ubicacion",
            table: "plantillas",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version_docx",
            table: "plantillas",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "docx_dek",
            table: "borradores",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "docx_guardado_en",
            table: "borradores",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_kek",
            table: "borradores",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_proveedor",
            table: "borradores",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_sha256",
            table: "borradores",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "docx_tamano",
            table: "borradores",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "docx_ubicacion",
            table: "borradores",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version_docx",
            table: "borradores",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "docx_dek",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_kek",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_proveedor",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_sha256",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_tamano",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_ubicacion",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "version_docx",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "docx_dek",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_guardado_en",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_kek",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_proveedor",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_sha256",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_tamano",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "docx_ubicacion",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "version_docx",
            table: "borradores");
    }
}
