using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261129165753_FirmaDigitalCertificada : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "identificacion",
            table: "usuarios",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "firmas_certificadas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_firmada = table.Column<int>(type: "integer", nullable: false),
                version_resultado = table.Column<int>(type: "integer", nullable: false),
                firmante_id = table.Column<Guid>(type: "uuid", nullable: false),
                calidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                nombre_certificado = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                serie_certificado = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                emisor_certificado = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                certificado_vence = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                nivel = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                firmado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                indicacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_firmas_certificadas", x => x.id);
                table.ForeignKey(
                    name: "fk_firmas_certificadas_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sellos_archivo",
            columns: table => new
            {
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                sello_vence = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_resellado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultimo_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                intentos = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sellos_archivo", x => x.documento_id);
                table.ForeignKey(
                    name: "fk_sellos_archivo_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "sesiones_firma_digital",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                huella_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                codigo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                intentos_codigo = table.Column<int>(type: "integer", nullable: false),
                origen = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                version_numero = table.Column<int>(type: "integer", nullable: true),
                calidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                desafio = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                huella_navegador = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                certificado_der = table.Column<string>(type: "text", nullable: true),
                cadena = table.Column<string>(type: "text", nullable: true),
                fecha_firma_ms = table.Column<long>(type: "bigint", nullable: true),
                version_resultado = table.Column<int>(type: "integer", nullable: true),
                usuario_resultante_id = table.Column<Guid>(type: "uuid", nullable: true),
                error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ip = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones_firma_digital", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_usuarios_identificacion",
            table: "usuarios",
            column: "identificacion",
            unique: true,
            filter: "identificacion IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_firmas_certificadas_documento_id_version_resultado",
            table: "firmas_certificadas",
            columns: new[] { "documento_id", "version_resultado" });

        migrationBuilder.CreateIndex(
            name: "ix_sellos_archivo_sello_vence",
            table: "sellos_archivo",
            column: "sello_vence");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_firma_digital_huella_token",
            table: "sesiones_firma_digital",
            column: "huella_token",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_firma_digital_vence_en",
            table: "sesiones_firma_digital",
            column: "vence_en");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "firmas_certificadas");

        migrationBuilder.DropTable(
            name: "sellos_archivo");

        migrationBuilder.DropTable(
            name: "sesiones_firma_digital");

        migrationBuilder.DropIndex(
            name: "ix_usuarios_identificacion",
            table: "usuarios");

        migrationBuilder.DropColumn(
            name: "identificacion",
            table: "usuarios");
    }
}
