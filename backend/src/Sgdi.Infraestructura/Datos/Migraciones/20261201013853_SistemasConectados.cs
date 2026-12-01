using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201013853_SistemasConectados : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "clientes_api",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                usuario_servicio_id = table.Column<Guid>(type: "uuid", nullable: false),
                prefijo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                huella_clave = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ips_permitidas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ultimo_uso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultima_ip = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_clientes_api", x => x.id);
                table.ForeignKey(
                    name: "fk_clientes_api_usuarios_usuario_servicio_id",
                    column: x => x.usuario_servicio_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "suscripciones_webhook",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cliente_api_id = table.Column<Guid>(type: "uuid", nullable: false),
                url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                eventos = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                secreto_cifrado = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                fallos_seguidos = table.Column<int>(type: "integer", nullable: false),
                ultima_entrega = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_suscripciones_webhook", x => x.id);
                table.ForeignKey(
                    name: "fk_suscripciones_webhook_clientes_api_cliente_api_id",
                    column: x => x.cliente_api_id,
                    principalTable: "clientes_api",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "entregas_webhook",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                suscripcion_id = table.Column<Guid>(type: "uuid", nullable: false),
                evento = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                cuerpo = table.Column<string>(type: "text", nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                intentos = table.Column<int>(type: "integer", nullable: false),
                proximo_intento = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                codigo_respuesta = table.Column<int>(type: "integer", nullable: true),
                ultimo_error = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_entregas_webhook", x => x.id);
                table.ForeignKey(
                    name: "fk_entregas_webhook_suscripciones_webhook_suscripcion_id",
                    column: x => x.suscripcion_id,
                    principalTable: "suscripciones_webhook",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_clientes_api_prefijo",
            table: "clientes_api",
            column: "prefijo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_clientes_api_usuario_servicio_id",
            table: "clientes_api",
            column: "usuario_servicio_id");

        migrationBuilder.CreateIndex(
            name: "ix_entregas_webhook_estado_proximo_intento",
            table: "entregas_webhook",
            columns: new[] { "estado", "proximo_intento" });

        migrationBuilder.CreateIndex(
            name: "ix_entregas_webhook_suscripcion_id",
            table: "entregas_webhook",
            column: "suscripcion_id");

        migrationBuilder.CreateIndex(
            name: "ix_suscripciones_webhook_cliente_api_id",
            table: "suscripciones_webhook",
            column: "cliente_api_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "entregas_webhook");

        migrationBuilder.DropTable(
            name: "suscripciones_webhook");

        migrationBuilder.DropTable(
            name: "clientes_api");
    }
}
