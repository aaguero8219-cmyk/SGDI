using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261216030058_AdjuntosConsultaBusquedasYRespuestas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "clave_consulta_huella",
            table: "documentos",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "plazo_dias",
            table: "catalogos",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "adjuntos_solicitud",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                presentacion_id = table.Column<Guid>(type: "uuid", nullable: true),
                solicitud_id = table.Column<Guid>(type: "uuid", nullable: true),
                nombre_archivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                tipo_contenido = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                archivo_proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                archivo_ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                archivo_dek = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                archivo_kek = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                archivo_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                archivo_tamano = table.Column<long>(type: "bigint", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_adjuntos_solicitud", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "busquedas_guardadas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                filtros = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                alerta = table.Column<bool>(type: "boolean", nullable: false),
                ultima_revision = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_busquedas_guardadas", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "respuestas_tipo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                uso = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                titulo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                texto = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_respuestas_tipo", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_adjuntos_solicitud_presentacion_id",
            table: "adjuntos_solicitud",
            column: "presentacion_id");

        migrationBuilder.CreateIndex(
            name: "ix_adjuntos_solicitud_solicitud_id",
            table: "adjuntos_solicitud",
            column: "solicitud_id");

        migrationBuilder.CreateIndex(
            name: "ix_busquedas_guardadas_alerta",
            table: "busquedas_guardadas",
            column: "alerta");

        migrationBuilder.CreateIndex(
            name: "ix_busquedas_guardadas_usuario_id",
            table: "busquedas_guardadas",
            column: "usuario_id");

        migrationBuilder.CreateIndex(
            name: "ix_respuestas_tipo_usuario_id",
            table: "respuestas_tipo",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "adjuntos_solicitud");

        migrationBuilder.DropTable(
            name: "busquedas_guardadas");

        migrationBuilder.DropTable(
            name: "respuestas_tipo");

        migrationBuilder.DropColumn(
            name: "clave_consulta_huella",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "plazo_dias",
            table: "catalogos");
    }
}
