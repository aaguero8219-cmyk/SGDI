using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261222004104_PapelerasDocumentos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "borrado_en",
            table: "documentos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "borrado_por_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "eliminado_definitivo_en",
            table: "documentos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "eliminado_definitivo_por_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "en_papelera",
            table: "documentos",
            type: "character varying(14)",
            maxLength: 14,
            nullable: false,
            defaultValue: "Ninguna");

        migrationBuilder.AddColumn<string>(
            name: "motivo_borrado",
            table: "documentos",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "segunda_papelera_en",
            table: "documentos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "segunda_papelera_por_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_documentos_en_papelera",
            table: "documentos",
            column: "en_papelera",
            filter: "en_papelera <> 'Ninguna'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_documentos_en_papelera",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "borrado_en",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "borrado_por_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "eliminado_definitivo_en",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "eliminado_definitivo_por_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "en_papelera",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "motivo_borrado",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "segunda_papelera_en",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "segunda_papelera_por_id",
            table: "documentos");
    }
}
