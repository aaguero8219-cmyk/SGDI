using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226161330_NotificacionesFormales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "notificaciones_formales",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                huella_documento = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                destinatario = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                mensaje = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                enviada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                id_externo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                tenida_por_notificada_el = table.Column<DateOnly>(type: "date", nullable: true),
                huella_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                abierta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                abierta_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                aperturas = table.Column<int>(type: "integer", nullable: false),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notificaciones_formales", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_formales_codigo",
            table: "notificaciones_formales",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_formales_documento_id",
            table: "notificaciones_formales",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_formales_huella_token",
            table: "notificaciones_formales",
            column: "huella_token",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "notificaciones_formales");
    }
}
