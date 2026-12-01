using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261201021510_EstructuraArchivistica : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "area_productora_id",
            table: "lotes_digitalizacion",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "proceso_productor_id",
            table: "lotes_digitalizacion",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "area_productora_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "proceso_productor_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "area_productora_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "proceso_productor_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "area_productora_id",
            table: "borradores",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "proceso_productor_id",
            table: "borradores",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "niveles_estructura",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                dimension = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                admite_documentos = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_niveles_estructura", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "nodos_productores",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                dimension = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                nivel_id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                padre_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                responsable_id = table.Column<Guid>(type: "uuid", nullable: true),
                vigente_desde = table.Column<DateOnly>(type: "date", nullable: true),
                vigente_hasta = table.Column<DateOnly>(type: "date", nullable: true),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_nodos_productores", x => x.id);
                table.ForeignKey(
                    name: "fk_nodos_productores_niveles_estructura_nivel_id",
                    column: x => x.nivel_id,
                    principalTable: "niveles_estructura",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_nodos_productores_nodos_productores_padre_id",
                    column: x => x.padre_id,
                    principalTable: "nodos_productores",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_nodos_productores_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "series_productores",
            columns: table => new
            {
                nodo_id = table.Column<Guid>(type: "uuid", nullable: false),
                serie_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_series_productores", x => new { x.nodo_id, x.serie_id });
                table.ForeignKey(
                    name: "fk_series_productores_clasificacion_serie_id",
                    column: x => x.serie_id,
                    principalTable: "clasificacion",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_series_productores_nodos_productores_nodo_id",
                    column: x => x.nodo_id,
                    principalTable: "nodos_productores",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_area_productora_id",
            table: "expedientes",
            column: "area_productora_id");

        migrationBuilder.CreateIndex(
            name: "ix_expedientes_proceso_productor_id",
            table: "expedientes",
            column: "proceso_productor_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_area_productora_id",
            table: "documentos",
            column: "area_productora_id");

        migrationBuilder.CreateIndex(
            name: "ix_documentos_proceso_productor_id",
            table: "documentos",
            column: "proceso_productor_id");

        migrationBuilder.CreateIndex(
            name: "ix_niveles_estructura_dimension_orden",
            table: "niveles_estructura",
            columns: new[] { "dimension", "orden" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_nodos_productores_dimension_codigo",
            table: "nodos_productores",
            columns: new[] { "dimension", "codigo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_nodos_productores_nivel_id",
            table: "nodos_productores",
            column: "nivel_id");

        migrationBuilder.CreateIndex(
            name: "ix_nodos_productores_padre_id",
            table: "nodos_productores",
            column: "padre_id");

        migrationBuilder.CreateIndex(
            name: "ix_nodos_productores_unidad_id",
            table: "nodos_productores",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_series_productores_serie_id",
            table: "series_productores",
            column: "serie_id");

        migrationBuilder.AddForeignKey(
            name: "fk_documentos_nodos_productores_area_productora_id",
            table: "documentos",
            column: "area_productora_id",
            principalTable: "nodos_productores",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_documentos_nodos_productores_proceso_productor_id",
            table: "documentos",
            column: "proceso_productor_id",
            principalTable: "nodos_productores",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_expedientes_nodos_productores_area_productora_id",
            table: "expedientes",
            column: "area_productora_id",
            principalTable: "nodos_productores",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "fk_expedientes_nodos_productores_proceso_productor_id",
            table: "expedientes",
            column: "proceso_productor_id",
            principalTable: "nodos_productores",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_documentos_nodos_productores_area_productora_id",
            table: "documentos");

        migrationBuilder.DropForeignKey(
            name: "fk_documentos_nodos_productores_proceso_productor_id",
            table: "documentos");

        migrationBuilder.DropForeignKey(
            name: "fk_expedientes_nodos_productores_area_productora_id",
            table: "expedientes");

        migrationBuilder.DropForeignKey(
            name: "fk_expedientes_nodos_productores_proceso_productor_id",
            table: "expedientes");

        migrationBuilder.DropTable(
            name: "series_productores");

        migrationBuilder.DropTable(
            name: "nodos_productores");

        migrationBuilder.DropTable(
            name: "niveles_estructura");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_area_productora_id",
            table: "expedientes");

        migrationBuilder.DropIndex(
            name: "ix_expedientes_proceso_productor_id",
            table: "expedientes");

        migrationBuilder.DropIndex(
            name: "ix_documentos_area_productora_id",
            table: "documentos");

        migrationBuilder.DropIndex(
            name: "ix_documentos_proceso_productor_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "area_productora_id",
            table: "lotes_digitalizacion");

        migrationBuilder.DropColumn(
            name: "proceso_productor_id",
            table: "lotes_digitalizacion");

        migrationBuilder.DropColumn(
            name: "area_productora_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "proceso_productor_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "area_productora_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "proceso_productor_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "area_productora_id",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "proceso_productor_id",
            table: "borradores");
    }
}
