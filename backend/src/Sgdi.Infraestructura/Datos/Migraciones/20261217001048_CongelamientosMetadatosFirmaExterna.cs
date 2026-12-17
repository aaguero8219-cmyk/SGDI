using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261217001048_CongelamientosMetadatosFirmaExterna : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "externa",
            table: "firmas_rubrica",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "campos_metadato",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                clave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                etiqueta = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                obligatorio = table.Column<bool>(type: "boolean", nullable: false),
                opciones = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ayuda = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                orden = table.Column<int>(type: "integer", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_campos_metadato", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "congelamientos_legales",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                referencia = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                motivo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                series = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                desde = table.Column<DateOnly>(type: "date", nullable: true),
                hasta = table.Column<DateOnly>(type: "date", nullable: true),
                incluye_nuevos = table.Column<bool>(type: "boolean", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                levantado_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                levantado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo_levantamiento = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_congelamientos_legales", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "invitaciones_firma",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                mensaje = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                metodo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                token_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                huella_documento = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                codigo_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                codigo_vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                intentos = table.Column<int>(type: "integer", nullable: false),
                codigos_enviados = table.Column<int>(type: "integer", nullable: false),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                abierta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                nombre_firma = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                agente = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                motivo_rechazo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                firma_rubrica_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_invitaciones_firma", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "valores_metadato",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                clave = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                valor = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                numero = table.Column<decimal>(type: "numeric(20,4)", precision: 20, scale: 4, nullable: true),
                fecha = table.Column<DateOnly>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_valores_metadato", x => x.id);
                table.ForeignKey(
                    name: "fk_valores_metadato_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "elementos_congelados",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                congelamiento_id = table.Column<Guid>(type: "uuid", nullable: false),
                entidad_tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                entidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                manual = table.Column<bool>(type: "boolean", nullable: false),
                agregado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_elementos_congelados", x => x.id);
                table.ForeignKey(
                    name: "fk_elementos_congelados_congelamientos_legales_congelamiento_id",
                    column: x => x.congelamiento_id,
                    principalTable: "congelamientos_legales",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_campos_metadato_tipo_documental_clave",
            table: "campos_metadato",
            columns: new[] { "tipo_documental", "clave" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_congelamientos_legales_codigo",
            table: "congelamientos_legales",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_elementos_congelados_congelamiento_id_entidad_tipo_entidad_",
            table: "elementos_congelados",
            columns: new[] { "congelamiento_id", "entidad_tipo", "entidad_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_elementos_congelados_entidad_tipo_entidad_id",
            table: "elementos_congelados",
            columns: new[] { "entidad_tipo", "entidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_invitaciones_firma_documento_id",
            table: "invitaciones_firma",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_invitaciones_firma_token_huella",
            table: "invitaciones_firma",
            column: "token_huella",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_valores_metadato_clave_valor",
            table: "valores_metadato",
            columns: new[] { "clave", "valor" });

        migrationBuilder.CreateIndex(
            name: "ix_valores_metadato_documento_id_clave",
            table: "valores_metadato",
            columns: new[] { "documento_id", "clave" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "campos_metadato");

        migrationBuilder.DropTable(
            name: "elementos_congelados");

        migrationBuilder.DropTable(
            name: "invitaciones_firma");

        migrationBuilder.DropTable(
            name: "valores_metadato");

        migrationBuilder.DropTable(
            name: "congelamientos_legales");

        migrationBuilder.DropColumn(
            name: "externa",
            table: "firmas_rubrica");
    }
}
