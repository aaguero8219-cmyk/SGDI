using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261129024241_FuncionesArchivo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_documentos_expediente_id",
            table: "documentos");

        migrationBuilder.AddColumn<int>(
            name: "paginas",
            table: "versiones_documento",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "indice_documento_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "tiene_fisico",
            table: "expedientes",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "ubicacion_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "bloqueo_legal",
            table: "documentos",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "fase",
            table: "documentos",
            type: "character varying(12)",
            maxLength: 12,
            nullable: false,
            defaultValue: "Gestion");

        migrationBuilder.AddColumn<int>(
            name: "folio",
            table: "documentos",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "motivo_bloqueo",
            table: "documentos",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "serie",
            table: "documentos",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "transferido_en",
            table: "documentos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "actas_documentos",
            columns: table => new
            {
                acta_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                versiones = table.Column<int>(type: "integer", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_actas_documentos", x => new { x.acta_id, x.documento_id });
                table.ForeignKey(
                    name: "fk_actas_documentos_actas_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_disposicion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_actas_documentos_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "lotes_digitalizacion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: true),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                controlado_por = table.Column<Guid>(type: "uuid", nullable: true),
                cerrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_lotes_digitalizacion", x => x.id);
                table.ForeignKey(
                    name: "fk_lotes_digitalizacion_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_lotes_digitalizacion_usuarios_creado_por",
                    column: x => x.creado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ubicaciones_fisicas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                padre_id = table.Column<Guid>(type: "uuid", nullable: true),
                capacidad = table.Column<int>(type: "integer", nullable: true),
                observaciones = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ubicaciones_fisicas", x => x.id);
                table.ForeignKey(
                    name: "fk_ubicaciones_fisicas_ubicaciones_fisicas_padre_id",
                    column: x => x.padre_id,
                    principalTable: "ubicaciones_fisicas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "items_lote",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                lote_id = table.Column<Guid>(type: "uuid", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                fecha_documento = table.Column<DateOnly>(type: "date", nullable: true),
                nombre_archivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                tipo_contenido = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                tamano = table.Column<long>(type: "bigint", nullable: false),
                huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                dek_envuelta = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                kek_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                paginas = table.Column<int>(type: "integer", nullable: true),
                alertas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                observacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_items_lote", x => x.id);
                table.ForeignKey(
                    name: "fk_items_lote_lotes_lote_id",
                    column: x => x.lote_id,
                    principalTable: "lotes_digitalizacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "movimientos_fisicos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false),
                desde_id = table.Column<Guid>(type: "uuid", nullable: true),
                hacia_id = table.Column<Guid>(type: "uuid", nullable: true),
                motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                acta_id = table.Column<Guid>(type: "uuid", nullable: true),
                folios = table.Column<int>(type: "integer", nullable: true),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_movimientos_fisicos", x => x.id);
                table.ForeignKey(
                    name: "fk_movimientos_fisicos_actas_disposicion_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_disposicion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_movimientos_fisicos_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_movimientos_fisicos_ubicaciones_fisicas_desde_id",
                    column: x => x.desde_id,
                    principalTable: "ubicaciones_fisicas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_movimientos_fisicos_ubicaciones_fisicas_hacia_id",
                    column: x => x.hacia_id,
                    principalTable: "ubicaciones_fisicas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_movimientos_fisicos_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_ubicacion_id",
            table: "expedientes",
            column: "ubicacion_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_expediente_id_folio",
            table: "documentos",
            columns: new[] { "expediente_id", "folio" });

        migrationBuilder.CreateIndex(
            name: "ix_actas_documentos_documento_id",
            table: "actas_documentos",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_items_lote_lote_id_orden",
            table: "items_lote",
            columns: new[] { "lote_id", "orden" });

        migrationBuilder.CreateIndex(
            name: "ix_lotes_digitalizacion_codigo",
            table: "lotes_digitalizacion",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_lotes_digitalizacion_creado_por",
            table: "lotes_digitalizacion",
            column: "creado_por");

        migrationBuilder.CreateIndex(
            name: "ix_lotes_digitalizacion_expediente_id",
            table: "lotes_digitalizacion",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_movimientos_fisicos_acta_id",
            table: "movimientos_fisicos",
            column: "acta_id");

        migrationBuilder.CreateIndex(
            name: "ix_movimientos_fisicos_desde_id",
            table: "movimientos_fisicos",
            column: "desde_id");

        migrationBuilder.CreateIndex(
            name: "ix_movimientos_fisicos_expediente_id_creado_en",
            table: "movimientos_fisicos",
            columns: new[] { "expediente_id", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_movimientos_fisicos_hacia_id",
            table: "movimientos_fisicos",
            column: "hacia_id");

        migrationBuilder.CreateIndex(
            name: "ix_movimientos_fisicos_usuario_id",
            table: "movimientos_fisicos",
            column: "usuario_id");

        migrationBuilder.CreateIndex(
            name: "ix_ubicaciones_fisicas_codigo",
            table: "ubicaciones_fisicas",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_ubicaciones_fisicas_padre_id",
            table: "ubicaciones_fisicas",
            column: "padre_id");

        migrationBuilder.AddForeignKey(
            name: "fk_expedientes_ubicaciones_ubicacion_id",
            table: "expedientes",
            column: "ubicacion_id",
            principalTable: "ubicaciones_fisicas",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
        // Foliado inicial: los documentos que ya estaban en expedientes reciben folio por orden de registro, y el consecutivo
        // de cada expediente queda en el último folio asignado.
        migrationBuilder.Sql("""
            UPDATE documentos d SET folio = x.n
            FROM (SELECT id, ROW_NUMBER() OVER (PARTITION BY expediente_id ORDER BY creado_en, codigo) AS n FROM documentos WHERE expediente_id IS NOT NULL) x
            WHERE d.id = x.id;
            INSERT INTO consecutivos (clave, anio, ultimo)
            SELECT 'folio:' || replace(expediente_id::text, '-', ''), 0, MAX(folio) FROM documentos WHERE expediente_id IS NOT NULL GROUP BY expediente_id
            ON CONFLICT (clave, anio) DO UPDATE SET ultimo = GREATEST(consecutivos.ultimo, EXCLUDED.ultimo);
            """);

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_expedientes_ubicaciones_ubicacion_id",
            table: "expedientes");

        migrationBuilder.DropTable(
            name: "actas_documentos");

        migrationBuilder.DropTable(
            name: "items_lote");

        migrationBuilder.DropTable(
            name: "movimientos_fisicos");

        migrationBuilder.DropTable(
            name: "lotes_digitalizacion");

        migrationBuilder.DropTable(
            name: "ubicaciones_fisicas");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_ubicacion_id",
            table: "expedientes");

        migrationBuilder.DropIndex(
            name: "ix_documentos_expediente_id_folio",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "paginas",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "indice_documento_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "tiene_fisico",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "ubicacion_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "bloqueo_legal",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "fase",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "folio",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "motivo_bloqueo",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "serie",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "transferido_en",
            table: "documentos");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_expediente_id",
            table: "documentos",
            column: "expediente_id");
    }
}
