using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261228040956_ActasReunion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "actas_reunion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                borrador_id = table.Column<Guid>(type: "uuid", nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                fecha = table.Column<DateOnly>(type: "date", nullable: false),
                hora_inicio = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                hora_fin = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                lugar = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                modalidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                participantes = table.Column<string>(type: "text", nullable: false),
                agenda = table.Column<string>(type: "text", nullable: false),
                literal = table.Column<bool>(type: "boolean", nullable: false),
                estado = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                grabacion_proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                grabacion_ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                grabacion_dek = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                grabacion_kek = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                grabacion_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                grabacion_tamano = table.Column<long>(type: "bigint", nullable: true),
                grabacion_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                grabacion_tipo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                duracion_segundos = table.Column<int>(type: "integer", nullable: true),
                consentimiento_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                grabacion_iniciada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                segmentos = table.Column<string>(type: "text", nullable: true),
                hablantes = table.Column<string>(type: "text", nullable: true),
                propuesta = table.Column<string>(type: "text", nullable: true),
                propuesta_por_ia = table.Column<bool>(type: "boolean", nullable: false),
                error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                intentos = table.Column<int>(type: "integer", nullable: false),
                iniciado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                terminado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                grabacion_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                transcripcion_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                archivada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_actas_reunion", x => x.id);
                table.ForeignKey(
                    name: "fk_actas_reunion_borradores_borrador_id",
                    column: x => x.borrador_id,
                    principalTable: "borradores",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "partes_grabacion_acta",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acta_id = table.Column<Guid>(type: "uuid", nullable: false),
                indice = table.Column<int>(type: "integer", nullable: false),
                archivo_proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                archivo_ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                archivo_dek = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                archivo_kek = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                archivo_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                archivo_tamano = table.Column<long>(type: "bigint", nullable: false),
                recibida_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_partes_grabacion_acta", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_actas_reunion_borrador_id",
            table: "actas_reunion",
            column: "borrador_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_actas_reunion_creado_por",
            table: "actas_reunion",
            column: "creado_por");

        migrationBuilder.CreateIndex(
            name: "ix_actas_reunion_estado",
            table: "actas_reunion",
            column: "estado");

        migrationBuilder.CreateIndex(
            name: "ix_partes_grabacion_acta_acta_id_indice",
            table: "partes_grabacion_acta",
            columns: new[] { "acta_id", "indice" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "actas_reunion");

        migrationBuilder.DropTable(
            name: "partes_grabacion_acta");
    }
}
