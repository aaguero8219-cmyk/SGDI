using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261202002503_NormativaTransparencia : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "resolucion_externa",
            table: "versiones_retencion",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "aval_documento_id",
            table: "propuestas_plazos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "aval_entidad",
            table: "propuestas_plazos",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "aval_fecha",
            table: "propuestas_plazos",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "aval_numero",
            table: "propuestas_plazos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "aval_registrado_en",
            table: "propuestas_plazos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "aval_registrado_por",
            table: "propuestas_plazos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "declaratoria_fecha",
            table: "expedientes",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "declaratoria_numero",
            table: "expedientes",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "declaratoria_valor",
            table: "expedientes",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateOnly>(
            name: "declaratoria_fecha",
            table: "documentos",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "declaratoria_numero",
            table: "documentos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "declaratoria_valor",
            table: "documentos",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "documento_origen_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "fundamento_tachado",
            table: "documentos",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "marcas_tachado",
            table: "documentos",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "version_origen",
            table: "documentos",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "datos_personales",
            table: "clasificacion",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "Ninguno");

        migrationBuilder.AddColumn<DateOnly>(
            name: "declaratoria_fecha",
            table: "clasificacion",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "declaratoria_numero",
            table: "clasificacion",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "declaratoria_observacion",
            table: "clasificacion",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "declaratoria_valor",
            table: "clasificacion",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "feriados",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                fecha = table.Column<DateOnly>(type: "date", nullable: false),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                anual = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_feriados", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "solicitudes_informacion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                solicitante_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                solicitante_identificacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                solicitante_correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                solicitante_telefono = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                medio_notificacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                canal = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                asunto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                detalle = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                recibida_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                documento_entrada_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                asignada_a = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                plazo_dias = table.Column<int>(type: "integer", nullable: false),
                vence = table.Column<DateOnly>(type: "date", nullable: false),
                prorroga_dias = table.Column<int>(type: "integer", nullable: false),
                motivo_prorroga = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                resultado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                respuesta = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                fundamento = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                documento_respuesta_id = table.Column<Guid>(type: "uuid", nullable: true),
                respondida_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                respondida_por = table.Column<Guid>(type: "uuid", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_solicitudes_informacion", x => x.id);
                table.ForeignKey(
                    name: "fk_solicitudes_informacion_documentos_documento_entrada_id",
                    column: x => x.documento_entrada_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_solicitudes_informacion_documentos_documento_respuesta_id",
                    column: x => x.documento_respuesta_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_solicitudes_informacion_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_solicitudes_informacion_usuarios_asignada_a",
                    column: x => x.asignada_a,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "solicitudes_documentos",
            columns: table => new
            {
                solicitud_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                agregado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_solicitudes_documentos", x => new { x.solicitud_id, x.documento_id });
                table.ForeignKey(
                    name: "fk_solicitudes_documentos_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_solicitudes_documentos_solicitudes_informacion_solicitud_id",
                    column: x => x.solicitud_id,
                    principalTable: "solicitudes_informacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_documentos_documento_origen_id",
            table: "documentos",
            column: "documento_origen_id",
            filter: "documento_origen_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_feriados_fecha",
            table: "feriados",
            column: "fecha",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_documentos_documento_id",
            table: "solicitudes_documentos",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_asignada_a",
            table: "solicitudes_informacion",
            column: "asignada_a");

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_codigo",
            table: "solicitudes_informacion",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_documento_entrada_id",
            table: "solicitudes_informacion",
            column: "documento_entrada_id");

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_documento_respuesta_id",
            table: "solicitudes_informacion",
            column: "documento_respuesta_id");

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_estado_vence",
            table: "solicitudes_informacion",
            columns: new[] { "estado", "vence" });

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_unidad_id",
            table: "solicitudes_informacion",
            column: "unidad_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "feriados");

        migrationBuilder.DropTable(
            name: "solicitudes_documentos");

        migrationBuilder.DropTable(
            name: "solicitudes_informacion");

        migrationBuilder.DropIndex(
            name: "ix_documentos_documento_origen_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "resolucion_externa",
            table: "versiones_retencion");

        migrationBuilder.DropColumn(
            name: "aval_documento_id",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "aval_entidad",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "aval_fecha",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "aval_numero",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "aval_registrado_en",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "aval_registrado_por",
            table: "propuestas_plazos");

        migrationBuilder.DropColumn(
            name: "declaratoria_fecha",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "declaratoria_numero",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "declaratoria_valor",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "declaratoria_fecha",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "declaratoria_numero",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "declaratoria_valor",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "documento_origen_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "fundamento_tachado",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "marcas_tachado",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "version_origen",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "datos_personales",
            table: "clasificacion");

        migrationBuilder.DropColumn(
            name: "declaratoria_fecha",
            table: "clasificacion");

        migrationBuilder.DropColumn(
            name: "declaratoria_numero",
            table: "clasificacion");

        migrationBuilder.DropColumn(
            name: "declaratoria_observacion",
            table: "clasificacion");

        migrationBuilder.DropColumn(
            name: "declaratoria_valor",
            table: "clasificacion");
    }
}
