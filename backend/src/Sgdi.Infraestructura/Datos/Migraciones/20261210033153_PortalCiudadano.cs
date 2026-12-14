using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261210033153_PortalCiudadano : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "cuenta_ciudadana_id",
            table: "solicitudes_informacion",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "cuentas_ciudadanas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                nombre_completo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                identificacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                telefono = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                hash_contrasena = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo_verificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                sello = table.Column<int>(type: "integer", nullable: false),
                codigo_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                codigo_proposito = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                codigo_expira = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                codigo_intentos = table.Column<int>(type: "integer", nullable: false),
                intentos_fallidos = table.Column<int>(type: "integer", nullable: false),
                bloqueada_hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultimo_ingreso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cuentas_ciudadanas", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_cuenta_ciudadana_id",
            table: "solicitudes_informacion",
            column: "cuenta_ciudadana_id");

        migrationBuilder.CreateIndex(
            name: "ix_cuentas_ciudadanas_correo",
            table: "cuentas_ciudadanas",
            column: "correo",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "fk_solicitudes_informacion_cuentas_ciudadanas_cuenta_ciudadana",
            table: "solicitudes_informacion",
            column: "cuenta_ciudadana_id",
            principalTable: "cuentas_ciudadanas",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_solicitudes_informacion_cuentas_ciudadanas_cuenta_ciudadana",
            table: "solicitudes_informacion");

        migrationBuilder.DropTable(
            name: "cuentas_ciudadanas");

        migrationBuilder.DropIndex(
            name: "ix_solicitudes_informacion_cuenta_ciudadana_id",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "cuenta_ciudadana_id",
            table: "solicitudes_informacion");
    }
}
