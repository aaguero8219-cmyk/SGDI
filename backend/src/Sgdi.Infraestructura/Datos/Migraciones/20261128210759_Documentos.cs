using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128210759_Documentos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "consecutivos",
            columns: table => new
            {
                clave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                anio = table.Column<int>(type: "integer", nullable: false),
                ultimo = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_consecutivos", x => new { x.clave, x.anio });
            });

        migrationBuilder.CreateTable(
            name: "expedientes",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                titulo = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                descripcion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                responsable_id = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                cerrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_expedientes", x => x.id);
                table.ForeignKey(
                    name: "fk_expedientes_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_expedientes_usuarios_responsable_id",
                    column: x => x.responsable_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "documentos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                asunto = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                soporte = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                canal_recepcion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                remitente = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                destinatario = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                fecha_documento = table.Column<DateOnly>(type: "date", nullable: true),
                palabras_clave = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                motivo_anulacion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_documentos", x => x.id);
                table.ForeignKey(
                    name: "fk_documentos_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_documentos_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_documentos_usuarios_creado_por",
                    column: x => x.creado_por,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "versiones_documento",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                numero = table.Column<int>(type: "integer", nullable: false),
                nombre_archivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                tipo_contenido = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                tamano = table.Column<long>(type: "bigint", nullable: false),
                huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                dek_envuelta = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                kek_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                algoritmo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                comentario = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_versiones_documento", x => x.id);
                table.ForeignKey(
                    name: "fk_versiones_documento_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_documentos_codigo",
            table: "documentos",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_documentos_creado_en",
            table: "documentos",
            column: "creado_en",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_documentos_creado_por",
            table: "documentos",
            column: "creado_por");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_expediente_id",
            table: "documentos",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_nivel_acceso_unidad_id",
            table: "documentos",
            columns: new[] { "nivel_acceso", "unidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_documentos_tipo_documental",
            table: "documentos",
            column: "tipo_documental");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_unidad_id",
            table: "documentos",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_codigo",
            table: "expedientes",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_estado_creado_en",
            table: "expedientes",
            columns: new[] { "estado", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_responsable_id",
            table: "expedientes",
            column: "responsable_id");

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_unidad_id",
            table: "expedientes",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_versiones_documento_documento_id_numero",
            table: "versiones_documento",
            columns: new[] { "documento_id", "numero" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "consecutivos");

        migrationBuilder.DropTable(
            name: "versiones_documento");

        migrationBuilder.DropTable(
            name: "documentos");

        migrationBuilder.DropTable(
            name: "expedientes");
    }
}
