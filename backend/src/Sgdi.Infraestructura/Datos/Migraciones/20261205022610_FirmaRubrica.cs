using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261205022610_FirmaRubrica : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "avisos_rubrica",
            columns: table => new
            {
                evento_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                recibido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_avisos_rubrica", x => x.evento_id);
            });

        migrationBuilder.CreateTable(
            name: "firmas_rubrica",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                referencia_externa = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                calidad = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                huella_original = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                version_resultado = table.Column<int>(type: "integer", nullable: true),
                detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resuelta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_firmas_rubrica", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_firmas_rubrica_codigo",
            table: "firmas_rubrica",
            column: "codigo");

        migrationBuilder.CreateIndex(
            name: "ix_firmas_rubrica_documento_id_estado",
            table: "firmas_rubrica",
            columns: new[] { "documento_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_firmas_rubrica_referencia_externa",
            table: "firmas_rubrica",
            column: "referencia_externa",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "avisos_rubrica");

        migrationBuilder.DropTable(
            name: "firmas_rubrica");
    }
}
