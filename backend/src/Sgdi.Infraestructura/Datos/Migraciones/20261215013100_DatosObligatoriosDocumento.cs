using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215013100_DatosObligatoriosDocumento : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "datos_completos",
            table: "documentos",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "es_correspondencia",
            table: "documentos",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<List<Guid>>(
            name: "unidades_destino",
            table: "documentos",
            type: "uuid[]",
            nullable: false,
            defaultValueSql: "'{}'::uuid[]");

        // Documentos anteriores: se completa lo que se puede deducir y el resto queda marcado como incompleto.
        // Unidades destino: las de su distribución.
        migrationBuilder.Sql("""
            UPDATE documentos d SET unidades_destino = x.unidades
            FROM (SELECT documento_id, array_agg(DISTINCT unidad_destino_id) AS unidades FROM distribuciones GROUP BY documento_id) x
            WHERE x.documento_id = d.id;
            """);
        // Correspondencia: la que ya trae De y Para.
        migrationBuilder.Sql("""
            UPDATE documentos SET es_correspondencia = true
            WHERE btrim(coalesce(remitente, '')) <> '' AND btrim(coalesce(destinatario, '')) <> '';
            """);
        migrationBuilder.Sql("""
            UPDATE documentos SET datos_completos =
                btrim(coalesce(tipo_documental, '')) <> ''
                AND (area_productora_id IS NOT NULL OR proceso_productor_id IS NOT NULL)
                AND cardinality(unidades_destino) > 0
                AND es_correspondencia IS NOT NULL
                AND (es_correspondencia = false OR (btrim(coalesce(remitente, '')) <> '' AND btrim(coalesce(destinatario, '')) <> ''));
            """);

        migrationBuilder.CreateIndex(
            name: "ix_documentos_datos_completos",
            table: "documentos",
            column: "datos_completos",
            filter: "datos_completos = false");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_documentos_datos_completos",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "datos_completos",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "es_correspondencia",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "unidades_destino",
            table: "documentos");
    }
}
