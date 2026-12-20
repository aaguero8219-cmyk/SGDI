using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261218111032_ControlAcuerdos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "organos_colegiados",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                unidad_secretaria_id = table.Column<Guid>(type: "uuid", nullable: true),
                plazo_dias_defecto = table.Column<int>(type: "integer", nullable: false),
                dias_escalamiento = table.Column<int>(type: "integer", nullable: false),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_organos_colegiados", x => x.id);
                table.ForeignKey(
                    name: "fk_organos_colegiados_unidades_unidad_secretaria_id",
                    column: x => x.unidad_secretaria_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "temas_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_temas_acuerdo", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "miembros_organo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                organo_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                rol = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_miembros_organo", x => x.id);
                table.ForeignKey(
                    name: "fk_miembros_organo_organos_colegiados_organo_id",
                    column: x => x.organo_id,
                    principalTable: "organos_colegiados",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_miembros_organo_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sesiones_organo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                organo_id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                tipo = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                fecha = table.Column<DateOnly>(type: "date", nullable: false),
                acta_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                acta_aprobada = table.Column<bool>(type: "boolean", nullable: false),
                acta_aprobada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                aprobada_en_sesion_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones_organo", x => x.id);
                table.ForeignKey(
                    name: "fk_sesiones_organo_documentos_acta_documento_id",
                    column: x => x.acta_documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_sesiones_organo_organos_colegiados_organo_id",
                    column: x => x.organo_id,
                    principalTable: "organos_colegiados",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "acuerdos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                organo_id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                articulo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                texto = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                considerandos = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                tipo = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: false),
                tema_id = table.Column<Guid>(type: "uuid", nullable: true),
                votos_favor = table.Column<int>(type: "integer", nullable: true),
                votos_contra = table.Column<int>(type: "integer", nullable: true),
                votantes_contra = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                aprobacion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                firme = table.Column<bool>(type: "boolean", nullable: false),
                firme_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                excepcion_firmeza = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                estado = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: false),
                avance = table.Column<int>(type: "integer", nullable: false),
                plazo_tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                plazo_dias = table.Column<int>(type: "integer", nullable: true),
                fecha_fija = table.Column<DateOnly>(type: "date", nullable: true),
                vence_en = table.Column<DateOnly>(type: "date", nullable: true),
                vence_original = table.Column<DateOnly>(type: "date", nullable: true),
                comunicado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cumplido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: true),
                oficio_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                recordatorios = table.Column<int>(type: "integer", nullable: false),
                ultimo_aviso_automatico = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                escalado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                origen = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                importacion_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_acuerdos", x => x.id);
                table.ForeignKey(
                    name: "fk_acuerdos_documentos_oficio_documento_id",
                    column: x => x.oficio_documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_acuerdos_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_acuerdos_organos_colegiados_organo_id",
                    column: x => x.organo_id,
                    principalTable: "organos_colegiados",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_acuerdos_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_acuerdos_temas_acuerdo_tema_id",
                    column: x => x.tema_id,
                    principalTable: "temas_acuerdo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_acuerdos_usuarios_creado_por_id",
                    column: x => x.creado_por_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "importaciones_acta",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                organo_id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                nombre_archivo = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                modelo_ia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                texto_enviado = table.Column<string>(type: "text", nullable: true),
                respuesta_ia = table.Column<string>(type: "text", nullable: true),
                error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                sesion_detectada = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                revisado_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                aceptado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_importaciones_acta", x => x.id);
                table.ForeignKey(
                    name: "fk_importaciones_acta_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_importaciones_acta_organos_colegiados_organo_id",
                    column: x => x.organo_id,
                    principalTable: "organos_colegiados",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_importaciones_acta_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "asignaciones_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                principal = table.Column<bool>(type: "boolean", nullable: false),
                notificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                acuse_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asignaciones_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_asignaciones_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_asignaciones_acuerdo_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_asignaciones_acuerdo_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "avances_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                porcentaje = table.Column<int>(type: "integer", nullable: false),
                comentario = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_avances_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_avances_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_avances_acuerdo_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "prorrogas_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                solicitante_id = table.Column<Guid>(type: "uuid", nullable: false),
                fecha_actual = table.Column<DateOnly>(type: "date", nullable: true),
                fecha_propuesta = table.Column<DateOnly>(type: "date", nullable: false),
                motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo_resolucion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_prorrogas_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_prorrogas_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "recordatorios_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                enviado_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                destinatario_id = table.Column<Guid>(type: "uuid", nullable: false),
                copia_jefatura = table.Column<bool>(type: "boolean", nullable: false),
                mensaje = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tipo = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_recordatorios_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_recordatorios_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "validaciones_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                resultado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_validaciones_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_validaciones_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "vinculos_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                relacion = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                vinculado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_vinculos_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_vinculos_acuerdo_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_vinculos_acuerdo_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "borradores_acuerdo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                importacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                articulo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                texto = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                tipo = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: false),
                unidad_sugerida_id = table.Column<Guid>(type: "uuid", nullable: true),
                responsable_id = table.Column<Guid>(type: "uuid", nullable: true),
                plazo_dias = table.Column<int>(type: "integer", nullable: true),
                firme = table.Column<bool>(type: "boolean", nullable: false),
                votacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                confianza = table.Column<double>(type: "double precision", nullable: false),
                cita = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                incluir = table.Column<bool>(type: "boolean", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_borradores_acuerdo", x => x.id);
                table.ForeignKey(
                    name: "fk_borradores_acuerdo_importaciones_acta_importacion_id",
                    column: x => x.importacion_id,
                    principalTable: "importaciones_acta",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_creado_por_id",
            table: "acuerdos",
            column: "creado_por_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_expediente_id",
            table: "acuerdos",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_numero",
            table: "acuerdos",
            column: "numero",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_oficio_documento_id",
            table: "acuerdos",
            column: "oficio_documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_organo_id_estado",
            table: "acuerdos",
            columns: new[] { "organo_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_sesion_id",
            table: "acuerdos",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_tema_id",
            table: "acuerdos",
            column: "tema_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuerdos_vence_en",
            table: "acuerdos",
            column: "vence_en");

        migrationBuilder.CreateIndex(
            name: "ix_asignaciones_acuerdo_acuerdo_id",
            table: "asignaciones_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_asignaciones_acuerdo_unidad_id",
            table: "asignaciones_acuerdo",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_asignaciones_acuerdo_usuario_id_activa",
            table: "asignaciones_acuerdo",
            columns: new[] { "usuario_id", "activa" });

        migrationBuilder.CreateIndex(
            name: "ix_avances_acuerdo_acuerdo_id",
            table: "avances_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_avances_acuerdo_documento_id",
            table: "avances_acuerdo",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_acuerdo_importacion_id",
            table: "borradores_acuerdo",
            column: "importacion_id");

        migrationBuilder.CreateIndex(
            name: "ix_importaciones_acta_documento_id",
            table: "importaciones_acta",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_importaciones_acta_organo_id",
            table: "importaciones_acta",
            column: "organo_id");

        migrationBuilder.CreateIndex(
            name: "ix_importaciones_acta_sesion_id",
            table: "importaciones_acta",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_miembros_organo_organo_id_usuario_id",
            table: "miembros_organo",
            columns: new[] { "organo_id", "usuario_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_miembros_organo_usuario_id",
            table: "miembros_organo",
            column: "usuario_id");

        migrationBuilder.CreateIndex(
            name: "ix_organos_colegiados_codigo",
            table: "organos_colegiados",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_organos_colegiados_unidad_secretaria_id",
            table: "organos_colegiados",
            column: "unidad_secretaria_id");

        migrationBuilder.CreateIndex(
            name: "ix_prorrogas_acuerdo_acuerdo_id",
            table: "prorrogas_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_recordatorios_acuerdo_acuerdo_id",
            table: "recordatorios_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_organo_acta_documento_id",
            table: "sesiones_organo",
            column: "acta_documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_organo_organo_id_numero",
            table: "sesiones_organo",
            columns: new[] { "organo_id", "numero" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_temas_acuerdo_nombre",
            table: "temas_acuerdo",
            column: "nombre",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_validaciones_acuerdo_acuerdo_id",
            table: "validaciones_acuerdo",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_vinculos_acuerdo_acuerdo_id_documento_id_relacion",
            table: "vinculos_acuerdo",
            columns: new[] { "acuerdo_id", "documento_id", "relacion" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_vinculos_acuerdo_documento_id",
            table: "vinculos_acuerdo",
            column: "documento_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "asignaciones_acuerdo");

        migrationBuilder.DropTable(
            name: "avances_acuerdo");

        migrationBuilder.DropTable(
            name: "borradores_acuerdo");

        migrationBuilder.DropTable(
            name: "miembros_organo");

        migrationBuilder.DropTable(
            name: "prorrogas_acuerdo");

        migrationBuilder.DropTable(
            name: "recordatorios_acuerdo");

        migrationBuilder.DropTable(
            name: "validaciones_acuerdo");

        migrationBuilder.DropTable(
            name: "vinculos_acuerdo");

        migrationBuilder.DropTable(
            name: "importaciones_acta");

        migrationBuilder.DropTable(
            name: "acuerdos");

        migrationBuilder.DropTable(
            name: "sesiones_organo");

        migrationBuilder.DropTable(
            name: "temas_acuerdo");

        migrationBuilder.DropTable(
            name: "organos_colegiados");
    }
}
