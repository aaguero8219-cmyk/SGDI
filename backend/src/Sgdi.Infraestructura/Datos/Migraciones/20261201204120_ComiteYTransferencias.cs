using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201204120_ComiteYTransferencias : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "fecha_final",
            table: "actas_expedientes",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "fecha_inicial",
            table: "actas_expedientes",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "folios",
            table: "actas_expedientes",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "observacion_recepcion",
            table: "actas_expedientes",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "recibido",
            table: "actas_expedientes",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "serie",
            table: "actas_expedientes",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "soporte",
            table: "actas_expedientes",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ubicacion",
            table: "actas_expedientes",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "acuerdo",
            table: "actas_disposicion",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "observaciones_recepcion",
            table: "actas_disposicion",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "recibido_en",
            table: "actas_disposicion",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "recibido_por",
            table: "actas_disposicion",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "cronograma_transferencias",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                anio = table.Column<int>(type: "integer", nullable: false),
                area_id = table.Column<Guid>(type: "uuid", nullable: false),
                fecha_programada = table.Column<DateOnly>(type: "date", nullable: false),
                observaciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                acta_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cronograma_transferencias", x => x.id);
                table.ForeignKey(
                    name: "fk_cronograma_transferencias_actas_disposicion_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_disposicion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_cronograma_transferencias_nodos_productores_area_id",
                    column: x => x.area_id,
                    principalTable: "nodos_productores",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "miembros_comite",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                cargo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                secretaria = table.Column<bool>(type: "boolean", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_miembros_comite", x => x.id);
                table.ForeignKey(
                    name: "fk_miembros_comite_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "propuestas_plazos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                justificacion = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                enviada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resuelta_por = table.Column<Guid>(type: "uuid", nullable: true),
                resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                acuerdo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                motivo_rechazo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                vigente_desde = table.Column<DateOnly>(type: "date", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_propuestas_plazos", x => x.id);
                table.ForeignKey(
                    name: "fk_propuestas_plazos_usuarios_creado_por",
                    column: x => x.creado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sesiones_comite",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                tipo = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                lugar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                convocada_por = table.Column<Guid>(type: "uuid", nullable: false),
                abierta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cerrada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cerrada_por = table.Column<Guid>(type: "uuid", nullable: true),
                observaciones = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones_comite", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "versiones_retencion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                serie_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                plazo_gestion_anios = table.Column<int>(type: "integer", nullable: false),
                plazo_central_anios = table.Column<int>(type: "integer", nullable: false),
                disposicion = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                vigente_desde = table.Column<DateOnly>(type: "date", nullable: false),
                propuesta_id = table.Column<Guid>(type: "uuid", nullable: true),
                acuerdo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                registrada_por = table.Column<Guid>(type: "uuid", nullable: true),
                registrada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_versiones_retencion", x => x.id);
                table.ForeignKey(
                    name: "fk_versiones_retencion_clasificacion_serie_id",
                    column: x => x.serie_id,
                    principalTable: "clasificacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "cambios_plazos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                propuesta_id = table.Column<Guid>(type: "uuid", nullable: false),
                serie_id = table.Column<Guid>(type: "uuid", nullable: false),
                gestion_antes = table.Column<int>(type: "integer", nullable: false),
                central_antes = table.Column<int>(type: "integer", nullable: false),
                disposicion_antes = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                gestion_nueva = table.Column<int>(type: "integer", nullable: false),
                central_nueva = table.Column<int>(type: "integer", nullable: false),
                disposicion_nueva = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                justificacion_nueva = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cambios_plazos", x => x.id);
                table.ForeignKey(
                    name: "fk_cambios_plazos_clasificacion_serie_id",
                    column: x => x.serie_id,
                    principalTable: "clasificacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_cambios_plazos_propuestas_plazos_propuesta_id",
                    column: x => x.propuesta_id,
                    principalTable: "propuestas_plazos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asistencias_sesion",
            columns: table => new
            {
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                miembro_id = table.Column<Guid>(type: "uuid", nullable: false),
                presente = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asistencias_sesion", x => new { x.sesion_id, x.miembro_id });
                table.ForeignKey(
                    name: "fk_asistencias_sesion_miembros_comite_miembro_id",
                    column: x => x.miembro_id,
                    principalTable: "miembros_comite",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_asistencias_sesion_sesiones_comite_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_comite",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "puntos_agenda",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                tipo = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                acta_id = table.Column<Guid>(type: "uuid", nullable: true),
                propuesta_id = table.Column<Guid>(type: "uuid", nullable: true),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                resultado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                acuerdo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                a_favor = table.Column<int>(type: "integer", nullable: false),
                en_contra = table.Column<int>(type: "integer", nullable: false),
                abstenciones = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_puntos_agenda", x => x.id);
                table.ForeignKey(
                    name: "fk_puntos_agenda_actas_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_disposicion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_puntos_agenda_propuestas_plazos_propuesta_id",
                    column: x => x.propuesta_id,
                    principalTable: "propuestas_plazos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_puntos_agenda_sesiones_comite_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_comite",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "votos_comite",
            columns: table => new
            {
                punto_id = table.Column<Guid>(type: "uuid", nullable: false),
                miembro_id = table.Column<Guid>(type: "uuid", nullable: false),
                sentido = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                razonamiento = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                emitido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_votos_comite", x => new { x.punto_id, x.miembro_id });
                table.ForeignKey(
                    name: "fk_votos_comite_miembros_comite_miembro_id",
                    column: x => x.miembro_id,
                    principalTable: "miembros_comite",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_votos_comite_puntos_agenda_punto_id",
                    column: x => x.punto_id,
                    principalTable: "puntos_agenda",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_asistencias_sesion_miembro_id",
            table: "asistencias_sesion",
            column: "miembro_id");

        migrationBuilder.CreateIndex(
            name: "ix_cambios_plazos_propuesta_id",
            table: "cambios_plazos",
            column: "propuesta_id");

        migrationBuilder.CreateIndex(
            name: "ix_cambios_plazos_serie_id",
            table: "cambios_plazos",
            column: "serie_id");

        migrationBuilder.CreateIndex(
            name: "ix_cronograma_transferencias_acta_id",
            table: "cronograma_transferencias",
            column: "acta_id");

        migrationBuilder.CreateIndex(
            name: "ix_cronograma_transferencias_anio_area_id",
            table: "cronograma_transferencias",
            columns: new[] { "anio", "area_id" });

        migrationBuilder.CreateIndex(
            name: "ix_cronograma_transferencias_area_id",
            table: "cronograma_transferencias",
            column: "area_id");

        migrationBuilder.CreateIndex(
            name: "ix_miembros_comite_usuario_id",
            table: "miembros_comite",
            column: "usuario_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_propuestas_plazos_codigo",
            table: "propuestas_plazos",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_propuestas_plazos_creado_por",
            table: "propuestas_plazos",
            column: "creado_por");

        migrationBuilder.CreateIndex(
            name: "ix_puntos_agenda_acta_id",
            table: "puntos_agenda",
            column: "acta_id");

        migrationBuilder.CreateIndex(
            name: "ix_puntos_agenda_propuesta_id",
            table: "puntos_agenda",
            column: "propuesta_id");

        migrationBuilder.CreateIndex(
            name: "ix_puntos_agenda_sesion_id",
            table: "puntos_agenda",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_comite_codigo",
            table: "sesiones_comite",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_versiones_retencion_serie_id_version",
            table: "versiones_retencion",
            columns: new[] { "serie_id", "version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_votos_comite_miembro_id",
            table: "votos_comite",
            column: "miembro_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "asistencias_sesion");

        migrationBuilder.DropTable(
            name: "cambios_plazos");

        migrationBuilder.DropTable(
            name: "cronograma_transferencias");

        migrationBuilder.DropTable(
            name: "versiones_retencion");

        migrationBuilder.DropTable(
            name: "votos_comite");

        migrationBuilder.DropTable(
            name: "miembros_comite");

        migrationBuilder.DropTable(
            name: "puntos_agenda");

        migrationBuilder.DropTable(
            name: "propuestas_plazos");

        migrationBuilder.DropTable(
            name: "sesiones_comite");

        migrationBuilder.DropColumn(
            name: "fecha_final",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "fecha_inicial",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "folios",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "observacion_recepcion",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "recibido",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "serie",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "soporte",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "ubicacion",
            table: "actas_expedientes");

        migrationBuilder.DropColumn(
            name: "acuerdo",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "observaciones_recepcion",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "recibido_en",
            table: "actas_disposicion");

        migrationBuilder.DropColumn(
            name: "recibido_por",
            table: "actas_disposicion");
    }
}
