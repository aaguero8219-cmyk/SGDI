using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261202225831_DescripcionArchivistica : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "descripciones_archivisticas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nivel = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                entidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                publicada = table.Column<bool>(type: "boolean", nullable: false),
                autoridad_id = table.Column<Guid>(type: "uuid", nullable: true),
                titulo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                fechas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                volumen_soporte = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                historia_archivistica = table.Column<string>(type: "text", nullable: true),
                forma_ingreso = table.Column<string>(type: "text", nullable: true),
                alcance_contenido = table.Column<string>(type: "text", nullable: true),
                valoracion = table.Column<string>(type: "text", nullable: true),
                nuevos_ingresos = table.Column<string>(type: "text", nullable: true),
                organizacion = table.Column<string>(type: "text", nullable: true),
                condiciones_acceso = table.Column<string>(type: "text", nullable: true),
                condiciones_reproduccion = table.Column<string>(type: "text", nullable: true),
                lengua = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                caracteristicas_fisicas = table.Column<string>(type: "text", nullable: true),
                instrumentos_descripcion = table.Column<string>(type: "text", nullable: true),
                existencia_originales = table.Column<string>(type: "text", nullable: true),
                existencia_copias = table.Column<string>(type: "text", nullable: true),
                unidades_relacionadas = table.Column<string>(type: "text", nullable: true),
                nota_publicaciones = table.Column<string>(type: "text", nullable: true),
                notas = table.Column<string>(type: "text", nullable: true),
                nota_archivero = table.Column<string>(type: "text", nullable: true),
                reglas_normas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                fechas_descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_descripciones_archivisticas", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "registros_autoridad",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                forma_autorizada = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                formas_paralelas = table.Column<string>(type: "text", nullable: true),
                formas_normalizadas = table.Column<string>(type: "text", nullable: true),
                otras_formas = table.Column<string>(type: "text", nullable: true),
                identificadores = table.Column<string>(type: "text", nullable: true),
                fechas_existencia = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                historia = table.Column<string>(type: "text", nullable: true),
                lugares = table.Column<string>(type: "text", nullable: true),
                estatus_juridico = table.Column<string>(type: "text", nullable: true),
                funciones = table.Column<string>(type: "text", nullable: true),
                mandatos = table.Column<string>(type: "text", nullable: true),
                estructura_interna = table.Column<string>(type: "text", nullable: true),
                contexto_general = table.Column<string>(type: "text", nullable: true),
                relaciones = table.Column<string>(type: "text", nullable: true),
                reglas = table.Column<string>(type: "text", nullable: true),
                estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                nivel_detalle = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                fuentes = table.Column<string>(type: "text", nullable: true),
                notas_mantenimiento = table.Column<string>(type: "text", nullable: true),
                nodo_productor_id = table.Column<Guid>(type: "uuid", nullable: true),
                publicada = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_registros_autoridad", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_descripciones_archivisticas_nivel_entidad_id",
            table: "descripciones_archivisticas",
            columns: new[] { "nivel", "entidad_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_registros_autoridad_codigo",
            table: "registros_autoridad",
            column: "codigo",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "descripciones_archivisticas");

        migrationBuilder.DropTable(
            name: "registros_autoridad");
    }
}
