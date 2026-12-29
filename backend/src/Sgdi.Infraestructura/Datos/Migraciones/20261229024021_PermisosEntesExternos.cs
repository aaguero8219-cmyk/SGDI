using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261229024021_PermisosEntesExternos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ente_externo_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "canton",
            table: "entes_externos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "provincia",
            table: "entes_externos",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "tipo",
            table: "entes_externos",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "permisos_entes",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: false),
                ente_externo_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                cargo = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                desde = table.Column<DateOnly>(type: "date", nullable: false),
                hasta = table.Column<DateOnly>(type: "date", nullable: false),
                permite_descarga = table.Column<bool>(type: "boolean", nullable: false),
                todos_los_expedientes = table.Column<bool>(type: "boolean", nullable: false),
                motivo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                otorgado_por = table.Column<Guid>(type: "uuid", nullable: false),
                revocado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocado_por = table.Column<Guid>(type: "uuid", nullable: true),
                motivo_revocacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_permisos_entes", x => x.id);
                table.ForeignKey(
                    name: "fk_permisos_entes_cuentas_ciudadanas_cuenta_ciudadana_id",
                    column: x => x.cuenta_ciudadana_id,
                    principalTable: "cuentas_ciudadanas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_entes_entes_externos_ente_externo_id",
                    column: x => x.ente_externo_id,
                    principalTable: "entes_externos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_permisos_entes_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "permisos_entes_expedientes",
            columns: table => new
            {
                permiso_id = table.Column<Guid>(type: "uuid", nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_permisos_entes_expedientes", x => new { x.permiso_id, x.expediente_id });
                table.ForeignKey(
                    name: "fk_permisos_entes_expedientes_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_entes_expedientes_permisos_entes_permiso_id",
                    column: x => x.permiso_id,
                    principalTable: "permisos_entes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_ente_externo_id",
            table: "expedientes",
            column: "ente_externo_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_entes_codigo",
            table: "permisos_entes",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_permisos_entes_cuenta_ciudadana_id_hasta",
            table: "permisos_entes",
            columns: new[] { "cuenta_ciudadana_id", "hasta" });

        migrationBuilder.CreateIndex(
            name: "ix_permisos_entes_ente_externo_id_unidad_id",
            table: "permisos_entes",
            columns: new[] { "ente_externo_id", "unidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_permisos_entes_unidad_id",
            table: "permisos_entes",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_entes_expedientes_expediente_id",
            table: "permisos_entes_expedientes",
            column: "expediente_id");

        migrationBuilder.AddForeignKey(
            name: "fk_expedientes_entes_externos_ente_externo_id",
            table: "expedientes",
            column: "ente_externo_id",
            principalTable: "entes_externos",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_expedientes_entes_externos_ente_externo_id",
            table: "expedientes");

        migrationBuilder.DropTable(
            name: "permisos_entes_expedientes");

        migrationBuilder.DropTable(
            name: "permisos_entes");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_ente_externo_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "ente_externo_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "canton",
            table: "entes_externos");

        migrationBuilder.DropColumn(
            name: "provincia",
            table: "entes_externos");

        migrationBuilder.DropColumn(
            name: "tipo",
            table: "entes_externos");
    }
}
