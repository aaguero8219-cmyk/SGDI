using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226032750_AccesosExpedienteMunicipal : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "accesos_expediente",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: false),
                municipalidad_codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                municipalidad = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                cargo = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false),
                motivo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                vence_el = table.Column<DateOnly>(type: "date", nullable: true),
                incluye_confidenciales = table.Column<bool>(type: "boolean", nullable: false),
                resuelta_por = table.Column<Guid>(type: "uuid", nullable: true),
                resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accesos_expediente", x => x.id);
                table.ForeignKey(
                    name: "fk_accesos_expediente_cuentas_ciudadanas_cuenta_ciudadana_id",
                    column: x => x.cuenta_ciudadana_id,
                    principalTable: "cuentas_ciudadanas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_accesos_expediente_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_accesos_expediente_codigo",
            table: "accesos_expediente",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_accesos_expediente_cuenta_ciudadana_id_creado_en",
            table: "accesos_expediente",
            columns: new[] { "cuenta_ciudadana_id", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_accesos_expediente_expediente_id_estado",
            table: "accesos_expediente",
            columns: new[] { "expediente_id", "estado" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "accesos_expediente");
    }
}
