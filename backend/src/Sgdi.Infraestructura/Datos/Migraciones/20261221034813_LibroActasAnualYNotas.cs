using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261221034813_LibroActasAnualYNotas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_asientos_libro_actas_sesion_id",
            table: "asientos_libro_actas");

        migrationBuilder.AddColumn<bool>(
            name: "anulado",
            table: "asientos_libro_actas",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "anulado_en",
            table: "asientos_libro_actas",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "notas_asiento_libro",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                libro_id = table.Column<Guid>(type: "uuid", nullable: false),
                asiento_numero = table.Column<int>(type: "integer", nullable: false),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                texto = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notas_asiento_libro", x => x.id);
                table.ForeignKey(
                    name: "fk_notas_asiento_libro_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_notas_asiento_libro_libros_actas_libro_id",
                    column: x => x.libro_id,
                    principalTable: "libros_actas",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_asientos_libro_actas_sesion_id",
            table: "asientos_libro_actas",
            column: "sesion_id",
            unique: true,
            filter: "anulado = false");

        migrationBuilder.CreateIndex(
            name: "ix_notas_asiento_libro_documento_id",
            table: "notas_asiento_libro",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_notas_asiento_libro_libro_id_asiento_numero",
            table: "notas_asiento_libro",
            columns: new[] { "libro_id", "asiento_numero" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "notas_asiento_libro");

        migrationBuilder.DropIndex(
            name: "ix_asientos_libro_actas_sesion_id",
            table: "asientos_libro_actas");

        migrationBuilder.DropColumn(
            name: "anulado",
            table: "asientos_libro_actas");

        migrationBuilder.DropColumn(
            name: "anulado_en",
            table: "asientos_libro_actas");

        migrationBuilder.CreateIndex(
            name: "ix_asientos_libro_actas_sesion_id",
            table: "asientos_libro_actas",
            column: "sesion_id",
            unique: true);
    }
}
