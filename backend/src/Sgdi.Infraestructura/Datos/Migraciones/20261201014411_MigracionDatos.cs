using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201014411_MigracionDatos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "referencia_migracion",
            table: "expedientes",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "referencia_migracion",
            table: "documentos",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "importaciones_migracion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre_archivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                simulacion = table.Column<bool>(type: "boolean", nullable: false),
                estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                expedientes_nuevos = table.Column<int>(type: "integer", nullable: false),
                documentos_nuevos = table.Column<int>(type: "integer", nullable: false),
                versiones = table.Column<int>(type: "integer", nullable: false),
                omitidos = table.Column<int>(type: "integer", nullable: false),
                errores = table.Column<int>(type: "integer", nullable: false),
                informe = table.Column<string>(type: "text", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                finalizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_importaciones_migracion", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_referencia_migracion",
            table: "expedientes",
            column: "referencia_migracion",
            unique: true,
            filter: "referencia_migracion IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_referencia_migracion",
            table: "documentos",
            column: "referencia_migracion",
            unique: true,
            filter: "referencia_migracion IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "importaciones_migracion");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_referencia_migracion",
            table: "expedientes");

        migrationBuilder.DropIndex(
            name: "ix_documentos_referencia_migracion",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "referencia_migracion",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "referencia_migracion",
            table: "documentos");
    }
}
