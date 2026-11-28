using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128231542_Produccion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "contenidos_texto",
            columns: table => new
            {
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                metodo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                texto = table.Column<string>(type: "text", nullable: true),
                vector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true)
                    .Annotation("Npgsql:TsVectorConfig", "spanish")
                    .Annotation("Npgsql:TsVectorProperties", new[] { "texto" }),
                caracteres = table.Column<int>(type: "integer", nullable: false),
                detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                procesado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_contenidos_texto", x => x.version_id);
            });

        migrationBuilder.CreateTable(
            name: "firmas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                firmante_id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre_firmante = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                cargo_firmante = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                calidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                huella_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                codigo_verificacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                metodo_autenticacion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                algoritmo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                clave_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                sello = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                firmado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_firmas", x => x.id);
                table.ForeignKey(
                    name: "fk_firmas_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "plantillas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nivel_acceso_sugerido = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                asunto_sugerido = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                cuerpo = table.Column<string>(type: "character varying(50000)", maxLength: 50000, nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_plantillas", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "borradores",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                plantilla_id = table.Column<Guid>(type: "uuid", nullable: true),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                destinatario = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                asunto = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                cuerpo = table.Column<string>(type: "character varying(100000)", maxLength: 100000, nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                autor_id = table.Column<Guid>(type: "uuid", nullable: false),
                revisor_id = table.Column<Guid>(type: "uuid", nullable: true),
                firmante_id = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                observacion_revision = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                enviado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revisado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                revision = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_borradores", x => x.id);
                table.ForeignKey(
                    name: "fk_borradores_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_borradores_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_borradores_plantillas_plantilla_id",
                    column: x => x.plantilla_id,
                    principalTable: "plantillas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_borradores_usuarios_autor_id",
                    column: x => x.autor_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_borradores_usuarios_firmante_id",
                    column: x => x.firmante_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_borradores_usuarios_revisor_id",
                    column: x => x.revisor_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_borradores_autor_id_estado",
            table: "borradores",
            columns: new[] { "autor_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_borradores_documento_id",
            table: "borradores",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_expediente_id",
            table: "borradores",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_firmante_id",
            table: "borradores",
            column: "firmante_id");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_plantilla_id",
            table: "borradores",
            column: "plantilla_id");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_revisor_id_estado",
            table: "borradores",
            columns: new[] { "revisor_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_contenidos_texto_documento_id",
            table: "contenidos_texto",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_contenidos_texto_vector",
            table: "contenidos_texto",
            column: "vector")
            .Annotation("Npgsql:IndexMethod", "GIN");

        migrationBuilder.CreateIndex(
            name: "ix_firmas_codigo_verificacion",
            table: "firmas",
            column: "codigo_verificacion",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_firmas_documento_id_version_numero",
            table: "firmas",
            columns: new[] { "documento_id", "version_numero" });

        migrationBuilder.CreateIndex(
            name: "ix_plantillas_codigo",
            table: "plantillas",
            column: "codigo",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "borradores");

        migrationBuilder.DropTable(
            name: "contenidos_texto");

        migrationBuilder.DropTable(
            name: "firmas");

        migrationBuilder.DropTable(
            name: "plantillas");
    }
}
