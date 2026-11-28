using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128224333_Archivo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
            // Corrige versiones de la fase 2 que quedaron sin fecha de creación (se toma la del documento).
            migrationBuilder.Sql("UPDATE versiones_documento v SET creado_en = d.creado_en FROM documentos d WHERE v.documento_id = d.id AND v.creado_en < '0002-01-01';");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "destruida_en",
            table: "versiones_documento",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "bloqueo_legal",
            table: "expedientes",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "fase",
            table: "expedientes",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "Gestion");

        migrationBuilder.AddColumn<string>(
            name: "motivo_bloqueo",
            table: "expedientes",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "transferido_en",
            table: "expedientes",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "actas_disposicion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                tipo = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                justificacion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                aprobado_por = table.Column<Guid>(type: "uuid", nullable: true),
                aprobado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ejecutado_por = table.Column<Guid>(type: "uuid", nullable: true),
                ejecutado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_actas_disposicion", x => x.id);
                table.ForeignKey(
                    name: "fk_actas_disposicion_usuarios_aprobado_por",
                    column: x => x.aprobado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_actas_disposicion_usuarios_creado_por",
                    column: x => x.creado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "clasificacion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                padre_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                plazo_gestion_anios = table.Column<int>(type: "integer", nullable: false),
                plazo_central_anios = table.Column<int>(type: "integer", nullable: false),
                disposicion = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                nivel_acceso_sugerido = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                justificacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                orden = table.Column<int>(type: "integer", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_clasificacion", x => x.id);
                table.ForeignKey(
                    name: "fk_clasificacion_clasificacion_padre_id",
                    column: x => x.padre_id,
                    principalTable: "clasificacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_clasificacion_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "distribuciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_destino_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_destino_id = table.Column<Guid>(type: "uuid", nullable: true),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                instruccion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                fecha_limite = table.Column<DateOnly>(type: "date", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                enviado_por = table.Column<Guid>(type: "uuid", nullable: false),
                atendido_por = table.Column<Guid>(type: "uuid", nullable: true),
                recibido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                atendido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                respuesta = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_distribuciones", x => x.id);
                table.ForeignKey(
                    name: "fk_distribuciones_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_distribuciones_unidades_unidad_destino_id",
                    column: x => x.unidad_destino_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_distribuciones_usuarios_enviado_por",
                    column: x => x.enviado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_distribuciones_usuarios_usuario_destino_id",
                    column: x => x.usuario_destino_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "prestamos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false),
                solicitante_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                dias = table.Column<int>(type: "integer", nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                gestionado_por = table.Column<Guid>(type: "uuid", nullable: true),
                aprobado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                entregado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                devuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                observaciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_prestamos", x => x.id);
                table.ForeignKey(
                    name: "fk_prestamos_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_prestamos_usuarios_gestionado_por",
                    column: x => x.gestionado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_prestamos_usuarios_solicitante_id",
                    column: x => x.solicitante_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "actas_expedientes",
            columns: table => new
            {
                acta_id = table.Column<Guid>(type: "uuid", nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                titulo = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                documentos = table.Column<int>(type: "integer", nullable: false),
                versiones = table.Column<int>(type: "integer", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_actas_expedientes", x => new { x.acta_id, x.expediente_id });
                table.ForeignKey(
                    name: "fk_actas_expedientes_actas_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_disposicion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_actas_expedientes_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_fase_estado",
            table: "expedientes",
            columns: new[] { "fase", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_actas_disposicion_aprobado_por",
            table: "actas_disposicion",
            column: "aprobado_por");

        migrationBuilder.CreateIndex(
            name: "ix_actas_disposicion_codigo",
            table: "actas_disposicion",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_actas_disposicion_creado_por",
            table: "actas_disposicion",
            column: "creado_por");

        migrationBuilder.CreateIndex(
            name: "ix_actas_disposicion_estado_creado_en",
            table: "actas_disposicion",
            columns: new[] { "estado", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_actas_expedientes_expediente_id",
            table: "actas_expedientes",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_clasificacion_codigo",
            table: "clasificacion",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_clasificacion_padre_id",
            table: "clasificacion",
            column: "padre_id");

        migrationBuilder.CreateIndex(
            name: "ix_clasificacion_unidad_id",
            table: "clasificacion",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_distribuciones_documento_id",
            table: "distribuciones",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_distribuciones_enviado_por",
            table: "distribuciones",
            column: "enviado_por");

        migrationBuilder.CreateIndex(
            name: "ix_distribuciones_unidad_destino_id_estado",
            table: "distribuciones",
            columns: new[] { "unidad_destino_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_distribuciones_usuario_destino_id_estado",
            table: "distribuciones",
            columns: new[] { "usuario_destino_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_prestamos_codigo",
            table: "prestamos",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_prestamos_estado_creado_en",
            table: "prestamos",
            columns: new[] { "estado", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_prestamos_expediente_id",
            table: "prestamos",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_prestamos_gestionado_por",
            table: "prestamos",
            column: "gestionado_por");

        migrationBuilder.CreateIndex(
            name: "ix_prestamos_solicitante_id_estado",
            table: "prestamos",
            columns: new[] { "solicitante_id", "estado" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "actas_expedientes");

        migrationBuilder.DropTable(
            name: "clasificacion");

        migrationBuilder.DropTable(
            name: "distribuciones");

        migrationBuilder.DropTable(
            name: "prestamos");

        migrationBuilder.DropTable(
            name: "actas_disposicion");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_fase_estado",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "destruida_en",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "bloqueo_legal",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "fase",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "motivo_bloqueo",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "transferido_en",
            table: "expedientes");
    }
}
