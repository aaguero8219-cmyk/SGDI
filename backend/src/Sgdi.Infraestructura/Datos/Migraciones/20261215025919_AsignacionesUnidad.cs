using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215025919_AsignacionesUnidad : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "asignacion",
            table: "distribuciones",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "origen_id",
            table: "distribuciones",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "recibido_por",
            table: "distribuciones",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ultimo_recordatorio",
            table: "distribuciones",
            type: "date",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "acuses_unidad",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_acuses_unidad", x => x.id);
                table.ForeignKey(
                    name: "fk_acuses_unidad_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_acuses_unidad_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_acuses_unidad_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_distribuciones_asignacion_estado",
            table: "distribuciones",
            columns: new[] { "asignacion", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_acuses_unidad_documento_id_unidad_id",
            table: "acuses_unidad",
            columns: new[] { "documento_id", "unidad_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_acuses_unidad_unidad_id",
            table: "acuses_unidad",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_acuses_unidad_usuario_id",
            table: "acuses_unidad",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "acuses_unidad");

        migrationBuilder.DropIndex(
            name: "ix_distribuciones_asignacion_estado",
            table: "distribuciones");

        migrationBuilder.DropColumn(
            name: "asignacion",
            table: "distribuciones");

        migrationBuilder.DropColumn(
            name: "origen_id",
            table: "distribuciones");

        migrationBuilder.DropColumn(
            name: "recibido_por",
            table: "distribuciones");

        migrationBuilder.DropColumn(
            name: "ultimo_recordatorio",
            table: "distribuciones");
    }
}
