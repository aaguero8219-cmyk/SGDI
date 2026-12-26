using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226225807_PortalAppYMigracionContinua : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "llaves_acceso_ciudadanas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: false),
                credencial_id = table.Column<byte[]>(type: "bytea", maxLength: 1024, nullable: false),
                clave_publica = table.Column<byte[]>(type: "bytea", nullable: false),
                contador = table.Column<long>(type: "bigint", nullable: false),
                nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_uso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_llaves_acceso_ciudadanas", x => x.id);
                table.ForeignKey(
                    name: "fk_llaves_acceso_ciudadanas_cuentas_ciudadanas_cuenta_ciudadan",
                    column: x => x.cuenta_ciudadana_id,
                    principalTable: "cuentas_ciudadanas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "migraciones_programadas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                descripcion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                biblioteca = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                raiz = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                nivel = table.Column<int>(type: "integer", nullable: false),
                mapeo = table.Column<string>(type: "text", nullable: false),
                hora = table.Column<int>(type: "integer", nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                ultima_corrida = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultimo_estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                ultimo_resumen = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ultimas_importaciones = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_migraciones_programadas", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "suscripciones_push_ciudadanas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                table.PrimaryKey("pk_suscripciones_push_ciudadanas", x => x.id);
                table.ForeignKey(
                    name: "fk_suscripciones_push_ciudadanas_cuentas_ciudadanas_cuenta_ciu",
                    column: x => x.cuenta_ciudadana_id,
                    principalTable: "cuentas_ciudadanas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_llaves_acceso_ciudadanas_credencial_id",
            table: "llaves_acceso_ciudadanas",
            column: "credencial_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_llaves_acceso_ciudadanas_cuenta_ciudadana_id",
            table: "llaves_acceso_ciudadanas",
            column: "cuenta_ciudadana_id");

        migrationBuilder.CreateIndex(
            name: "ix_suscripciones_push_ciudadanas_cuenta_ciudadana_id",
            table: "suscripciones_push_ciudadanas",
            column: "cuenta_ciudadana_id");

        migrationBuilder.CreateIndex(
            name: "ix_suscripciones_push_ciudadanas_endpoint",
            table: "suscripciones_push_ciudadanas",
            column: "endpoint",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "llaves_acceso_ciudadanas");

        migrationBuilder.DropTable(
            name: "migraciones_programadas");

        migrationBuilder.DropTable(
            name: "suscripciones_push_ciudadanas");
    }
}
