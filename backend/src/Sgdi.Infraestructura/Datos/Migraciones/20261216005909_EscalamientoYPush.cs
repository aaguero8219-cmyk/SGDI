using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261216005909_EscalamientoYPush : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "dias_escalamiento",
            table: "unidades",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "push_pendiente",
            table: "notificaciones",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "escalamiento",
            table: "distribuciones",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "claves_vapid",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                clave_publica = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                clave_privada_protegida = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_claves_vapid", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "suscripciones_push",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                endpoint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                p256dh = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                auth = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                dispositivo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                fallos = table.Column<int>(type: "integer", nullable: false),
                ultimo_envio = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_suscripciones_push", x => x.id);
                table.ForeignKey(
                    name: "fk_suscripciones_push_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_creado_en1",
            table: "notificaciones",
            column: "creado_en",
            filter: "push_pendiente = true");

        migrationBuilder.CreateIndex(
            name: "ix_suscripciones_push_endpoint",
            table: "suscripciones_push",
            column: "endpoint",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_suscripciones_push_usuario_id",
            table: "suscripciones_push",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "claves_vapid");

        migrationBuilder.DropTable(
            name: "suscripciones_push");

        migrationBuilder.DropIndex(
            name: "ix_notificaciones_creado_en1",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "dias_escalamiento",
            table: "unidades");

        migrationBuilder.DropColumn(
            name: "push_pendiente",
            table: "notificaciones");

        migrationBuilder.DropColumn(
            name: "escalamiento",
            table: "distribuciones");
    }
}
