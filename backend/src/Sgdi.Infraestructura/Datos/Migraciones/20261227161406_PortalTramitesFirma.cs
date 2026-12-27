using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261227161406_PortalTramitesFirma : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "cedula_firma",
            table: "cuentas_ciudadanas",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "firma_vinculada_en",
            table: "cuentas_ciudadanas",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_cuentas_ciudadanas_cedula_firma",
            table: "cuentas_ciudadanas",
            column: "cedula_firma",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_cuentas_ciudadanas_cedula_firma",
            table: "cuentas_ciudadanas");

        migrationBuilder.DropColumn(
            name: "cedula_firma",
            table: "cuentas_ciudadanas");

        migrationBuilder.DropColumn(
            name: "firma_vinculada_en",
            table: "cuentas_ciudadanas");
    }
}
