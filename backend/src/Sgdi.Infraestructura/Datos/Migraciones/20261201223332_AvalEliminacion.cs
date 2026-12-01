using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201223332_AvalEliminacion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "aval_documento_id",
            table: "actas_disposicion",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "aval_entidad",
            table: "actas_disposicion",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "aval_fecha",
            table: "actas_disposicion",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "aval_numero",
            table: "actas_disposicion",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "aval_registrado_en",
            table: "actas_disposicion",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "aval_registrado_por",
            table: "actas_disposicion",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "aval_documento_id",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "aval_entidad",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "aval_fecha",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "aval_numero",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "aval_registrado_en",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "aval_registrado_por",
            table: "actas_disposicion");
    }
}
