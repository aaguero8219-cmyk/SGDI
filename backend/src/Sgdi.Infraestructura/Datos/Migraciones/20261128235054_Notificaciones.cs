using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128235054_Notificaciones : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "notificar_por_correo",
            table: "usuarios",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<string>(
            name: "certificado_pades",
            table: "firmas",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "huella_certificado_pades",
            table: "firmas",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "notificaciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                mensaje = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                enlace = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                leida = table.Column<bool>(type: "boolean", nullable: false),
                leida_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                correo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                intentos_correo = table.Column<int>(type: "integer", nullable: false),
                error_correo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                correo_enviado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                proximo_intento = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notificaciones", x => x.id);
                table.ForeignKey(
                    name: "fk_notificaciones_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "tareas_programadas",
            columns: table => new
            {
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                ultima_ejecucion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tareas_programadas", x => x.codigo);
            });

        migrationBuilder.CreateTable(
            name: "vinculos_externos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                proveedor = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                sujeto = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ultimo_ingreso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_vinculos_externos", x => x.id);
                table.ForeignKey(
                    name: "fk_vinculos_externos_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_correo_proximo_intento",
            table: "notificaciones",
            columns: new[] { "correo", "proximo_intento" },
            filter: "correo = 'Pendiente'");

        migrationBuilder.CreateIndex(
            name: "ix_notificaciones_usuario_id_leida_creado_en",
            table: "notificaciones",
            columns: new[] { "usuario_id", "leida", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_vinculos_externos_proveedor_sujeto",
            table: "vinculos_externos",
            columns: new[] { "proveedor", "sujeto" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_vinculos_externos_usuario_id",
            table: "vinculos_externos",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "notificaciones");

        migrationBuilder.DropTable(
            name: "tareas_programadas");

        migrationBuilder.DropTable(
            name: "vinculos_externos");

        migrationBuilder.DropColumn(
            name: "notificar_por_correo",
            table: "usuarios");

        migrationBuilder.DropColumn(
            name: "certificado_pades",
            table: "firmas");

        migrationBuilder.DropColumn(
            name: "huella_certificado_pades",
            table: "firmas");
    }
}
