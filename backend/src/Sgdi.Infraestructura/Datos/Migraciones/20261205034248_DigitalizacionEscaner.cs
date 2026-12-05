using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261205034248_DigitalizacionEscaner : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "asunto",
            table: "items_lote",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "captura_id",
            table: "items_lote",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "confianza_ia",
            table: "items_lote",
            type: "double precision",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "nota_ia",
            table: "items_lote",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "pagina_desde",
            table: "items_lote",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "pagina_hasta",
            table: "items_lote",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "palabras_clave",
            table: "items_lote",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "remitente",
            table: "items_lote",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "sugerido_ia",
            table: "items_lote",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "tipo_documental",
            table: "items_lote",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "capturas_digitalizacion",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                lote_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                modo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                cada_n = table.Column<int>(type: "integer", nullable: true),
                quitar_en_blanco = table.Column<bool>(type: "boolean", nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                paginas = table.Column<int>(type: "integer", nullable: false),
                paginas_en_blanco = table.Column<int>(type: "integer", nullable: false),
                documentos = table.Column<int>(type: "integer", nullable: false),
                uso_ia = table.Column<bool>(type: "boolean", nullable: false),
                ocr = table.Column<bool>(type: "boolean", nullable: false),
                dispositivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                detalle = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                terminada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_capturas_digitalizacion", x => x.id);
                table.ForeignKey(
                    name: "fk_capturas_digitalizacion_lotes_digitalizacion_lote_id",
                    column: x => x.lote_id,
                    principalTable: "lotes_digitalizacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sesiones_escaneo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                huella_token = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                codigo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                lote_id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                usada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                captura_id = table.Column<Guid>(type: "uuid", nullable: true),
                paginas_recibidas = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones_escaneo", x => x.id);
                table.ForeignKey(
                    name: "fk_sesiones_escaneo_lotes_digitalizacion_lote_id",
                    column: x => x.lote_id,
                    principalTable: "lotes_digitalizacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_capturas_digitalizacion_lote_id_creado_en",
            table: "capturas_digitalizacion",
            columns: new[] { "lote_id", "creado_en" });

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_escaneo_huella_token",
            table: "sesiones_escaneo",
            column: "huella_token",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_escaneo_lote_id",
            table: "sesiones_escaneo",
            column: "lote_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "capturas_digitalizacion");

        migrationBuilder.DropTable(
            name: "sesiones_escaneo");

        migrationBuilder.DropColumn(
            name: "asunto",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "captura_id",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "confianza_ia",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "nota_ia",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "pagina_desde",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "pagina_hasta",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "palabras_clave",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "remitente",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "sugerido_ia",
            table: "items_lote");

        migrationBuilder.DropColumn(
            name: "tipo_documental",
            table: "items_lote");
    }
}
