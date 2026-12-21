using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261221014236_ActaWordPortal : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "acta_docx_dek",
            table: "sesiones_organo",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "acta_docx_guardado_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_docx_kek",
            table: "sesiones_organo",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_docx_proveedor",
            table: "sesiones_organo",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_docx_sha256",
            table: "sesiones_organo",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "acta_docx_tamano",
            table: "sesiones_organo",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_docx_ubicacion",
            table: "sesiones_organo",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_publica_dek",
            table: "sesiones_organo",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_publica_kek",
            table: "sesiones_organo",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_publica_proveedor",
            table: "sesiones_organo",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_publica_sha256",
            table: "sesiones_organo",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "acta_publica_tamano",
            table: "sesiones_organo",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acta_publica_ubicacion",
            table: "sesiones_organo",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "acta_publicada_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version_acta_docx",
            table: "sesiones_organo",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "acta_docx_dek",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_guardado_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_kek",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_proveedor",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_sha256",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_tamano",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_docx_ubicacion",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_dek",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_kek",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_proveedor",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_sha256",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_tamano",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publica_ubicacion",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_publicada_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "version_acta_docx",
            table: "sesiones_organo");
    }
}
