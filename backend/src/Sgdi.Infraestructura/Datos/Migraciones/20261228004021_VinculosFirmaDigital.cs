using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261228004021_VinculosFirmaDigital : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "solicitudes_vinculo_firma",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                nombre_certificado = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                serie_certificado = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                automatica = table.Column<bool>(type: "boolean", nullable: false),
                resuelta_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_solicitudes_vinculo_firma", x => x.id);
                table.ForeignKey(
                    name: "fk_solicitudes_vinculo_firma_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_vinculo_firma_estado_creado_en",
            table: "solicitudes_vinculo_firma",
            columns: new[] { "estado", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_vinculo_firma_usuario_id",
            table: "solicitudes_vinculo_firma",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "solicitudes_vinculo_firma");
    }
}
