using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261210181129_CorreosPortal : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "correos_portal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                para = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                asunto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                tipo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                enviado = table.Column<bool>(type: "boolean", nullable: false),
                error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                id_correo_externo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: true),
                solicitud_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_correos_portal", x => x.id);
                table.ForeignKey(
                    name: "fk_correos_portal_cuentas_ciudadanas_cuenta_ciudadana_id",
                    column: x => x.cuenta_ciudadana_id,
                    principalTable: "cuentas_ciudadanas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_correos_portal_solicitudes_solicitud_id",
                    column: x => x.solicitud_id,
                    principalTable: "solicitudes_informacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "ix_correos_portal_creado_en",
            table: "correos_portal",
            column: "creado_en");

        migrationBuilder.CreateIndex(
            name: "ix_correos_portal_cuenta_ciudadana_id",
            table: "correos_portal",
            column: "cuenta_ciudadana_id");

        migrationBuilder.CreateIndex(
            name: "ix_correos_portal_para",
            table: "correos_portal",
            column: "para");

        migrationBuilder.CreateIndex(
            name: "ix_correos_portal_solicitud_id",
            table: "correos_portal",
            column: "solicitud_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "correos_portal");
    }
}
