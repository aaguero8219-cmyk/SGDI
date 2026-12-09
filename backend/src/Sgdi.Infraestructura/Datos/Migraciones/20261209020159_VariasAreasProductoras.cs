using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261209020159_VariasAreasProductoras : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<Guid>>(
            name: "areas_productoras_adicionales",
            table: "documentos",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'");

        migrationBuilder.AddColumn<List<Guid>>(
            name: "areas_productoras_adicionales",
            table: "borradores",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'");

        migrationBuilder.AddColumn<bool>(
            name: "una_sola_area",
            table: "borradores",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "areas_productoras_adicionales",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "areas_productoras_adicionales",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "una_sola_area",
            table: "borradores");
    }
}
