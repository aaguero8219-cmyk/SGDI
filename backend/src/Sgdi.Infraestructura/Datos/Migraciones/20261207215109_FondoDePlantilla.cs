using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261207215109_FondoDePlantilla : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "fondo_dek",
            table: "plantillas",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_kek",
            table: "plantillas",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_margenes",
            table: "plantillas",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_nombre",
            table: "plantillas",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_proveedor",
            table: "plantillas",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_sha256",
            table: "plantillas",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "fondo_tamano",
            table: "plantillas",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fondo_ubicacion",
            table: "plantillas",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "fondo_dek",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_kek",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_margenes",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_nombre",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_proveedor",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_sha256",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_tamano",
            table: "plantillas");

        migrationBuilder.DropColumn(
            name: "fondo_ubicacion",
            table: "plantillas");
    }
}
