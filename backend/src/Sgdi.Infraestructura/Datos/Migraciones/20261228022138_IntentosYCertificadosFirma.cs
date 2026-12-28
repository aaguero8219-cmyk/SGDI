using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261228022138_IntentosYCertificadosFirma : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "certificados_ingreso",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                serie = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                emisor = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                nombre_certificado = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                medio = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                veces = table.Column<int>(type: "integer", nullable: false),
                ultimo_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_certificados_ingreso", x => x.id);
                table.ForeignKey(
                    name: "fk_certificados_ingreso_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "intentos_firma_sin_cuenta",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                nombre_certificado = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                serie_certificado = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                medio = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                veces = table.Column<int>(type: "integer", nullable: false),
                ultimo_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                usuario_asignado_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_intentos_firma_sin_cuenta", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_certificados_ingreso_usuario_id_serie",
            table: "certificados_ingreso",
            columns: new[] { "usuario_id", "serie" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_intentos_firma_sin_cuenta_estado_identificacion",
            table: "intentos_firma_sin_cuenta",
            columns: new[] { "estado", "identificacion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "certificados_ingreso");

        migrationBuilder.DropTable(
            name: "intentos_firma_sin_cuenta");
    }
}
