using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261220035850_AcuerdosModificaciones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "version",
            table: "acuerdos",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "recursos_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                fecha = table.Column<DateOnly>(type: "date", nullable: false),
                recurrente = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                detalle = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                suspende_ejecucion = table.Column<bool>(type: "boolean", nullable: false),
                suspendio_acuerdo = table.Column<bool>(type: "boolean", nullable: false),
                resultado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                resolucion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                resolucion_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                registrado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_recursos_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_recursos_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_recursos_acuerdo_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_recursos_acuerdo_documentos_resolucion_documento_id",
                    column: x => x.resolucion_documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "relaciones_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                anterior_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                nota = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_relaciones_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_relaciones_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_relaciones_acuerdo_acuerdos_anterior_id",
                    column: x => x.anterior_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "traslados_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                solicitante_id = table.Column<Guid>(type: "uuid", nullable: false),
                destino_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_origen_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_destino_id = table.Column<Guid>(type: "uuid", nullable: true),
                motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo_resolucion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_traslados_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_traslados_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_traslados_acuerdo_usuarios_destino_id",
                    column: x => x.destino_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "versiones_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                texto = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                considerandos = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                corregido_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_versiones_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_versiones_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_recursos_acuerdo_acuerdo_id",
            table: "recursos_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_recursos_acuerdo_documento_id",
            table: "recursos_acuerdo",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_recursos_acuerdo_resolucion_documento_id",
            table: "recursos_acuerdo",
            column: "resolucion_documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_relaciones_acuerdo_acuerdo_id_anterior_id",
            table: "relaciones_acuerdo",
            columns: new[] { "acuerdo_id", "anterior_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_relaciones_acuerdo_anterior_id",
            table: "relaciones_acuerdo",
            column: "anterior_id");

        migrationBuilder.CreateIndex(
            name: "ix_traslados_acuerdo_acuerdo_id",
            table: "traslados_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_traslados_acuerdo_destino_id",
            table: "traslados_acuerdo",
            column: "destino_id");

        migrationBuilder.CreateIndex(
            name: "ix_versiones_acuerdo_acuerdo_id_version",
            table: "versiones_acuerdo",
            columns: new[] { "acuerdo_id", "version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "recursos_acuerdo");

        migrationBuilder.DropTable(
            name: "relaciones_acuerdo");

        migrationBuilder.DropTable(
            name: "traslados_acuerdo");

        migrationBuilder.DropTable(
            name: "versiones_acuerdo");

        migrationBuilder.DropColumn(
            name: "version",
            table: "acuerdos");
    }
}
