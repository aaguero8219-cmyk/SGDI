using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261202191154_PreservacionDigital : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "formato_nombre",
            table: "versiones_documento",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "formato_puid",
            table: "versiones_documento",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "formato_riesgo",
            table: "versiones_documento",
            type: "character varying(12)",
            maxLength: 12,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "formato_version",
            table: "versiones_documento",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "integra",
            table: "versiones_documento",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "verificada_en",
            table: "versiones_documento",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "entregas_archivo_nacional",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                institucion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                expedientes = table.Column<string>(type: "character varying(40000)", maxLength: 40000, nullable: false),
                documentos = table.Column<int>(type: "integer", nullable: false),
                archivos = table.Column<int>(type: "integer", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false),
                huella_paquete = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                tamano_paquete = table.Column<long>(type: "bigint", nullable: false),
                generado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                entregado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                medio_entrega = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                oficio_remision = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                entregado_por = table.Column<Guid>(type: "uuid", nullable: true),
                respuesta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                recibido_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                numero_recibo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                observaciones = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_entregas_archivo_nacional", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "fallos_integridad",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                verificacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo_documento = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                numero = table.Column<int>(type: "integer", nullable: false),
                huella_registrada = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                huella_calculada = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                detalle = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                detectado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                atendido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                atendido_por = table.Column<Guid>(type: "uuid", nullable: true),
                resolucion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_fallos_integridad", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "verificaciones_integridad",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                origen = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                solicitada_por = table.Column<Guid>(type: "uuid", nullable: true),
                iniciada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                terminada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revisadas = table.Column<int>(type: "integer", nullable: false),
                integras = table.Column<int>(type: "integer", nullable: false),
                alteradas = table.Column<int>(type: "integer", nullable: false),
                formatos_identificados = table.Column<int>(type: "integer", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_verificaciones_integridad", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_versiones_documento_verificada_en",
            table: "versiones_documento",
            column: "verificada_en");

        migrationBuilder.CreateIndex(
            name: "ix_entregas_archivo_nacional_codigo",
            table: "entregas_archivo_nacional",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_fallos_integridad_atendido_en_detectado_en",
            table: "fallos_integridad",
            columns: new[] { "atendido_en", "detectado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_verificaciones_integridad_iniciada_en",
            table: "verificaciones_integridad",
            column: "iniciada_en");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "entregas_archivo_nacional");

        migrationBuilder.DropTable(
            name: "fallos_integridad");

        migrationBuilder.DropTable(
            name: "verificaciones_integridad");

        migrationBuilder.DropIndex(
            name: "ix_versiones_documento_verificada_en",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "formato_nombre",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "formato_puid",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "formato_riesgo",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "formato_version",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "integra",
            table: "versiones_documento");

        migrationBuilder.DropColumn(
            name: "verificada_en",
            table: "versiones_documento");
    }
}
