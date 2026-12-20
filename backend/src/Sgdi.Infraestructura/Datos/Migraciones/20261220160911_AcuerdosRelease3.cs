using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261220160911_AcuerdosRelease3 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "orden_del_dia_avisado_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "fin_periodicidad",
            table: "acuerdos",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "motivo_retiro_portal",
            table: "acuerdos",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "periodicidad",
            table: "acuerdos",
            type: "character varying(12)",
            maxLength: 12,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "retirado_del_portal",
            table: "acuerdos",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "retirado_del_portal_en",
            table: "acuerdos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "retirado_del_portal_por_id",
            table: "acuerdos",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "informes_periodicos_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<int>(type: "integer", nullable: false),
                vence = table.Column<DateOnly>(type: "date", nullable: false),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                comentario = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                presentado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                presentado_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                revisado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revisado_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_informes_periodicos_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_informes_periodicos_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_informes_periodicos_acuerdo_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "ix_informes_periodicos_acuerdo_acuerdo_id_numero",
            table: "informes_periodicos_acuerdo",
            columns: new[] { "acuerdo_id", "numero" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_informes_periodicos_acuerdo_documento_id",
            table: "informes_periodicos_acuerdo",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_informes_periodicos_acuerdo_vence",
            table: "informes_periodicos_acuerdo",
            column: "vence");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "informes_periodicos_acuerdo");

        migrationBuilder.DropColumn(
            name: "orden_del_dia_avisado_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "fin_periodicidad",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "motivo_retiro_portal",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "periodicidad",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "retirado_del_portal",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "retirado_del_portal_en",
            table: "acuerdos");

        migrationBuilder.DropColumn(
            name: "retirado_del_portal_por_id",
            table: "acuerdos");
    }
}
