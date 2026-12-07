using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261207173714_NumeracionPorTipoYUnidad : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "numero_oficial",
            table: "documentos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "clave",
            table: "consecutivos",
            type: "character varying(80)",
            maxLength: 80,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(40)",
            oldMaxLength: 40);

        migrationBuilder.CreateTable(
            name: "numeraciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                identificador = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                formato = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                digitos = table.Column<int>(type: "integer", nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_numeraciones", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_documentos_numero_oficial",
            table: "documentos",
            column: "numero_oficial",
            unique: true,
            filter: "numero_oficial IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_numeraciones_tipo_documental_unidad_id",
            table: "numeraciones",
            columns: new[] { "tipo_documental", "unidad_id" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "numeraciones");

        migrationBuilder.DropIndex(
            name: "ix_documentos_numero_oficial",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "numero_oficial",
            table: "documentos");

        migrationBuilder.AlterColumn<string>(
            name: "clave",
            table: "consecutivos",
            type: "character varying(40)",
            maxLength: 40,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(80)",
            oldMaxLength: 80);
    }
}
