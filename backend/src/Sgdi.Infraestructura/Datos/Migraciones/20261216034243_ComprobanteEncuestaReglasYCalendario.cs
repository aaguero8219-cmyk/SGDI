using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261216034243_ComprobanteEncuestaReglasYCalendario : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte[]>(
            name: "adjunto",
            table: "notificaciones",
            type: "bytea",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "adjunto_nombre",
            table: "notificaciones",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "adjunto_tipo",
            table: "notificaciones",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "correo_seguimiento",
            table: "documentos",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "estado_avisado",
            table: "documentos",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "numero_remitente",
            table: "documentos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "suplencia_id",
            table: "distribuciones",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "encuestas_satisfaccion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                solicitud_id = table.Column<Guid>(type: "uuid", nullable: true),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                puntaje = table.Column<int>(type: "integer", nullable: false),
                resuelto = table.Column<bool>(type: "boolean", nullable: true),
                comentario = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_encuestas_satisfaccion", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "reglas_distribucion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                remitente_contiene = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                asunto_contiene = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                tipo_documental = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                plazo_dias = table.Column<int>(type: "integer", nullable: true),
                instruccion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                orden = table.Column<int>(type: "integer", nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reglas_distribucion", x => x.id);
                table.ForeignKey(
                    name: "fk_reglas_distribucion_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_documentos_numero_remitente",
            table: "documentos",
            column: "numero_remitente");

        migrationBuilder.CreateIndex(
            name: "ix_encuestas_satisfaccion_creado_en",
            table: "encuestas_satisfaccion",
            column: "creado_en");

        migrationBuilder.CreateIndex(
            name: "ix_encuestas_satisfaccion_documento_id",
            table: "encuestas_satisfaccion",
            column: "documento_id",
            unique: true,
            filter: "documento_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_encuestas_satisfaccion_solicitud_id",
            table: "encuestas_satisfaccion",
            column: "solicitud_id",
            unique: true,
            filter: "solicitud_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_reglas_distribucion_unidad_id",
            table: "reglas_distribucion",
            column: "unidad_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "encuestas_satisfaccion");

        migrationBuilder.DropTable(
            name: "reglas_distribucion");

        migrationBuilder.DropIndex(
            name: "ix_documentos_numero_remitente",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "adjunto",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "adjunto_nombre",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "adjunto_tipo",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "correo_seguimiento",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "estado_avisado",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "numero_remitente",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "suplencia_id",
            table: "distribuciones");
    }
}
