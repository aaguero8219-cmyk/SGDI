using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261202032357_ArchivoAutomatico : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "clave_externa",
            table: "expedientes",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "sistema_origen_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "referencia_externa",
            table: "documentos",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "sistema_origen_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "documentos_metadatos",
            columns: table => new
            {
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                clave = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                valor = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_documentos_metadatos", x => new { x.documento_id, x.clave });
                table.ForeignKey(
                    name: "fk_documentos_metadatos_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "perfiles_archivado",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cliente_api_id = table.Column<Guid>(type: "uuid", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                tipos_permitidos = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                nivel_fijo = table.Column<bool>(type: "boolean", nullable: false),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                series_permitidas = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                area_productora_id = table.Column<Guid>(type: "uuid", nullable: true),
                proceso_productor_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                productor_fijo = table.Column<bool>(type: "boolean", nullable: false),
                modo_expediente = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                expediente_fijo_id = table.Column<Guid>(type: "uuid", nullable: true),
                serie_expediente = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                permitir_cierre = table.Column<bool>(type: "boolean", nullable: false),
                permitir_versiones = table.Column<bool>(type: "boolean", nullable: false),
                metadatos = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_perfiles_archivado", x => x.id);
                table.ForeignKey(
                    name: "fk_perfiles_archivado_clientes_api_cliente_api_id",
                    column: x => x.cliente_api_id,
                    principalTable: "clientes_api",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "recepciones_automaticas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cliente_api_id = table.Column<Guid>(type: "uuid", nullable: false),
                referencia = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                estado = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                codigo_documento = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                codigo_expediente = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                nombre_archivo = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: true),
                tamano = table.Column<long>(type: "bigint", nullable: false),
                huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                errores = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ip = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                milisegundos = table.Column<int>(type: "integer", nullable: false),
                recibido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_recepciones_automaticas", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_sistema_origen_id_clave_externa",
            table: "expedientes",
            columns: new[] { "sistema_origen_id", "clave_externa" },
            unique: true,
            filter: "clave_externa IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_sistema_origen_id_referencia_externa",
            table: "documentos",
            columns: new[] { "sistema_origen_id", "referencia_externa" },
            unique: true,
            filter: "referencia_externa IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_metadatos_clave_valor",
            table: "documentos_metadatos",
            columns: new[] { "clave", "valor" });

        migrationBuilder.CreateIndex(
            name: "ix_perfiles_archivado_cliente_api_id",
            table: "perfiles_archivado",
            column: "cliente_api_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_recepciones_automaticas_cliente_api_id_recibido_en",
            table: "recepciones_automaticas",
            columns: new[] { "cliente_api_id", "recibido_en" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "documentos_metadatos");

        migrationBuilder.DropTable(
            name: "perfiles_archivado");

        migrationBuilder.DropTable(
            name: "recepciones_automaticas");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_sistema_origen_id_clave_externa",
            table: "expedientes");

        migrationBuilder.DropIndex(
            name: "ix_documentos_sistema_origen_id_referencia_externa",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "clave_externa",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "sistema_origen_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "referencia_externa",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "sistema_origen_id",
            table: "documentos");
    }
}
