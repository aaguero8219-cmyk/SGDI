using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261220183423_ActasSesiones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "relacion",
            table: "vinculos_acuerdo",
            type: "character varying(14)",
            maxLength: 14,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(10)",
            oldMaxLength: 10);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "acta_circulada_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "acta_firmada_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "asiento",
            table: "sesiones_organo",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "consecutivo",
            table: "sesiones_organo",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "convocada_en",
            table: "sesiones_organo",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "convocada_por_id",
            table: "sesiones_organo",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "enlace_virtual",
            table: "sesiones_organo",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "estado",
            table: "sesiones_organo",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "estado_acta",
            table: "sesiones_organo",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "expediente_id",
            table: "sesiones_organo",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "hora_convocada",
            table: "sesiones_organo",
            type: "time without time zone",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "hora_fin",
            table: "sesiones_organo",
            type: "time without time zone",
            nullable: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "hora_inicio",
            table: "sesiones_organo",
            type: "time without time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "libro_id",
            table: "sesiones_organo",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "lugar",
            table: "sesiones_organo",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "modalidad",
            table: "sesiones_organo",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "motivo_cancelacion",
            table: "sesiones_organo",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "nota_correccion",
            table: "sesiones_organo",
            type: "character varying(4000)",
            maxLength: 4000,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "observaciones_hasta",
            table: "sesiones_organo",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "presentes_al_iniciar",
            table: "sesiones_organo",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "preside_por_id",
            table: "sesiones_organo",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "quorum_requerido",
            table: "sesiones_organo",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "segunda_convocatoria",
            table: "sesiones_organo",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "firma_secretaria_en_acta",
            table: "organos_colegiados",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "integrantes",
            table: "organos_colegiados",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "modalidad_acta",
            table: "organos_colegiados",
            type: "character varying(22)",
            maxLength: 22,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "cargo",
            table: "miembros_organo",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "orden",
            table: "miembros_organo",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "sin_voto",
            table: "miembros_organo",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "asistentes_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                cargo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                estado = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: false),
                justificacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                modalidad = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                ubicacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                hora_ingreso = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                hora_salida = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                con_voto = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asistentes_sesion", x => x.id);
                table.ForeignKey(
                    name: "fk_asistentes_sesion_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_asistentes_sesion_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "libros_actas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                organo_id = table.Column<Guid>(type: "uuid", nullable: false),
                tomo = table.Column<int>(type: "integer", nullable: false),
                anio = table.Column<int>(type: "integer", nullable: false),
                estado = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                apertura_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                apertura_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                apertura_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                cierre_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cierre_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                cierre_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                indice_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                huella_indice = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                observaciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_libros_actas", x => x.id);
                table.ForeignKey(
                    name: "fk_libros_actas_organos_colegiados_organo_id",
                    column: x => x.organo_id,
                    principalTable: "organos_colegiados",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "observaciones_acta",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                texto = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                respuesta = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_observaciones_acta", x => x.id);
                table.ForeignKey(
                    name: "fk_observaciones_acta_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "puntos_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                capitulo = table.Column<int>(type: "integer", nullable: false),
                numero = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                descripcion = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                tipo = table.Column<string>(type: "character varying(22)", maxLength: 22, nullable: false),
                expositor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                urgente = table.Column<bool>(type: "boolean", nullable: false),
                deliberacion = table.Column<string>(type: "character varying(200000)", maxLength: 200000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_puntos_sesion", x => x.id);
                table.ForeignKey(
                    name: "fk_puntos_sesion_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asientos_libro_actas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                libro_id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<int>(type: "integer", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                asentado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asientos_libro_actas", x => x.id);
                table.ForeignKey(
                    name: "fk_asientos_libro_actas_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_asientos_libro_actas_libros_actas_libro_id",
                    column: x => x.libro_id,
                    principalTable: "libros_actas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "documentos_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                punto_id = table.Column<Guid>(type: "uuid", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                vinculado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_documentos_sesion", x => x.id);
                table.ForeignKey(
                    name: "fk_documentos_sesion_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_documentos_sesion_puntos_sesion_punto_id",
                    column: x => x.punto_id,
                    principalTable: "puntos_sesion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_documentos_sesion_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "intervenciones_punto",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                punto_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                orador = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                texto = table.Column<string>(type: "character varying(50000)", maxLength: 50000, nullable: false),
                marca_tiempo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_intervenciones_punto", x => x.id);
                table.ForeignKey(
                    name: "fk_intervenciones_punto_puntos_sesion_punto_id",
                    column: x => x.punto_id,
                    principalTable: "puntos_sesion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "votaciones_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: false),
                punto_id = table.Column<Guid>(type: "uuid", nullable: true),
                tipo = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                objeto = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                texto_propuesto = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                mayoria = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                presentes = table.Column<int>(type: "integer", nullable: false),
                a_favor = table.Column<int>(type: "integer", nullable: false),
                en_contra = table.Column<int>(type: "integer", nullable: false),
                inhibidos = table.Column<int>(type: "integer", nullable: false),
                resultado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                voto_calidad = table.Column<bool>(type: "boolean", nullable: false),
                firme = table.Column<bool>(type: "boolean", nullable: false),
                votos_firmeza = table.Column<int>(type: "integer", nullable: false),
                acuerdo_id = table.Column<Guid>(type: "uuid", nullable: true),
                numero_en_acta = table.Column<int>(type: "integer", nullable: true),
                actas_aprobadas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                registrado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_votaciones_sesion", x => x.id);
                table.ForeignKey(
                    name: "fk_votaciones_sesion_acuerdos_acuerdo_id",
                    column: x => x.acuerdo_id,
                    principalTable: "acuerdos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_votaciones_sesion_puntos_sesion_punto_id",
                    column: x => x.punto_id,
                    principalTable: "puntos_sesion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_votaciones_sesion_sesiones_organo_sesion_id",
                    column: x => x.sesion_id,
                    principalTable: "sesiones_organo",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "votos_sesion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                votacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                sentido = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                razonamiento = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_votos_sesion", x => x.id);
                table.ForeignKey(
                    name: "fk_votos_sesion_votaciones_sesion_votacion_id",
                    column: x => x.votacion_id,
                    principalTable: "votaciones_sesion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_organo_expediente_id",
            table: "sesiones_organo",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_organo_libro_id",
            table: "sesiones_organo",
            column: "libro_id");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_organo_organo_id_fecha",
            table: "sesiones_organo",
            columns: new[] { "organo_id", "fecha" });

        migrationBuilder.CreateIndex(
            name: "ix_asientos_libro_actas_documento_id",
            table: "asientos_libro_actas",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_asientos_libro_actas_libro_id_numero",
            table: "asientos_libro_actas",
            columns: new[] { "libro_id", "numero" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_asientos_libro_actas_sesion_id",
            table: "asientos_libro_actas",
            column: "sesion_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_asistentes_sesion_sesion_id",
            table: "asistentes_sesion",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_asistentes_sesion_usuario_id",
            table: "asistentes_sesion",
            column: "usuario_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_sesion_documento_id",
            table: "documentos_sesion",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_sesion_punto_id",
            table: "documentos_sesion",
            column: "punto_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_sesion_sesion_id_documento_id_tipo",
            table: "documentos_sesion",
            columns: new[] { "sesion_id", "documento_id", "tipo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_intervenciones_punto_punto_id_orden",
            table: "intervenciones_punto",
            columns: new[] { "punto_id", "orden" });

        migrationBuilder.CreateIndex(
            name: "ix_libros_actas_organo_id_tomo",
            table: "libros_actas",
            columns: new[] { "organo_id", "tomo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_observaciones_acta_sesion_id",
            table: "observaciones_acta",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_puntos_sesion_sesion_id_orden",
            table: "puntos_sesion",
            columns: new[] { "sesion_id", "orden" });

        migrationBuilder.CreateIndex(
            name: "ix_votaciones_sesion_acuerdo_id",
            table: "votaciones_sesion",
            column: "acuerdo_id");

        migrationBuilder.CreateIndex(
            name: "ix_votaciones_sesion_punto_id",
            table: "votaciones_sesion",
            column: "punto_id");

        migrationBuilder.CreateIndex(
            name: "ix_votaciones_sesion_sesion_id",
            table: "votaciones_sesion",
            column: "sesion_id");

        migrationBuilder.CreateIndex(
            name: "ix_votos_sesion_votacion_id_usuario_id",
            table: "votos_sesion",
            columns: new[] { "votacion_id", "usuario_id" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "fk_sesiones_organo_expedientes_expediente_id",
            table: "sesiones_organo",
            column: "expediente_id",
            principalTable: "expedientes",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.AddForeignKey(
            name: "fk_sesiones_organo_libros_actas_libro_id",
            table: "sesiones_organo",
            column: "libro_id",
            principalTable: "libros_actas",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_sesiones_organo_expedientes_expediente_id",
            table: "sesiones_organo");

        migrationBuilder.DropForeignKey(
            name: "fk_sesiones_organo_libros_actas_libro_id",
            table: "sesiones_organo");

        migrationBuilder.DropTable(
            name: "asientos_libro_actas");

        migrationBuilder.DropTable(
            name: "asistentes_sesion");

        migrationBuilder.DropTable(
            name: "documentos_sesion");

        migrationBuilder.DropTable(
            name: "intervenciones_punto");

        migrationBuilder.DropTable(
            name: "observaciones_acta");

        migrationBuilder.DropTable(
            name: "votos_sesion");

        migrationBuilder.DropTable(
            name: "libros_actas");

        migrationBuilder.DropTable(
            name: "votaciones_sesion");

        migrationBuilder.DropTable(
            name: "puntos_sesion");

        migrationBuilder.DropIndex(
            name: "ix_sesiones_organo_expediente_id",
            table: "sesiones_organo");

        migrationBuilder.DropIndex(
            name: "ix_sesiones_organo_libro_id",
            table: "sesiones_organo");

        migrationBuilder.DropIndex(
            name: "ix_sesiones_organo_organo_id_fecha",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_circulada_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "acta_firmada_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "asiento",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "consecutivo",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "convocada_en",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "convocada_por_id",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "enlace_virtual",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "estado",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "estado_acta",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "expediente_id",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "hora_convocada",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "hora_fin",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "hora_inicio",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "libro_id",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "lugar",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "modalidad",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "motivo_cancelacion",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "nota_correccion",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "observaciones_hasta",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "presentes_al_iniciar",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "preside_por_id",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "quorum_requerido",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "segunda_convocatoria",
            table: "sesiones_organo");

        migrationBuilder.DropColumn(
            name: "firma_secretaria_en_acta",
            table: "organos_colegiados");

        migrationBuilder.DropColumn(
            name: "integrantes",
            table: "organos_colegiados");

        migrationBuilder.DropColumn(
            name: "modalidad_acta",
            table: "organos_colegiados");

        migrationBuilder.DropColumn(
            name: "cargo",
            table: "miembros_organo");

        migrationBuilder.DropColumn(
            name: "orden",
            table: "miembros_organo");

        migrationBuilder.DropColumn(
            name: "sin_voto",
            table: "miembros_organo");

        migrationBuilder.AlterColumn<string>(
            name: "relacion",
            table: "vinculos_acuerdo",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(14)",
            oldMaxLength: 14);
    }
}
