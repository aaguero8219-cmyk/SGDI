using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261228184713_ObservacionesMinuta : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "circulada_en",
            table: "actas_reunion",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "conformidades",
            table: "actas_reunion",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "observaciones_hasta",
            table: "actas_reunion",
            type: "date",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "observaciones_minuta",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acta_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                bloque = table.Column<int>(type: "integer", nullable: true),
                texto_original = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                texto_propuesto = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                motivo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                respuesta = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                texto_aplicado = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                aplicada_a_mano = table.Column<bool>(type: "boolean", nullable: false),
                resuelto_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                resuelto_por_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_observaciones_minuta", x => x.id);
                table.ForeignKey(
                    name: "fk_observaciones_minuta_actas_reunion_acta_id",
                    column: x => x.acta_id,
                    principalTable: "actas_reunion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_observaciones_minuta_acta_id_estado",
            table: "observaciones_minuta",
            columns: new[] { "acta_id", "estado" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "observaciones_minuta");

        migrationBuilder.DropColumn(
            name: "circulada_en",
            table: "actas_reunion");

        migrationBuilder.DropColumn(
            name: "conformidades",
            table: "actas_reunion");

        migrationBuilder.DropColumn(
            name: "observaciones_hasta",
            table: "actas_reunion");
    }
}
