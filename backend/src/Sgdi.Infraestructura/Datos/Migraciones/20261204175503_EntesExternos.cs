using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261204175503_EntesExternos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "destinatario",
            table: "documentos",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(250)",
            oldMaxLength: 250,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "destinatario",
            table: "borradores",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(500)",
            oldMaxLength: 500,
            oldNullable: true);

        migrationBuilder.CreateTable(
            name: "entes_externos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                siglas = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                identificacion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                contacto = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                cargo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                telefono = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                direccion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_entes_externos", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_entes_externos_nombre",
            table: "entes_externos",
            column: "nombre");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "entes_externos");

        migrationBuilder.AlterColumn<string>(
            name: "destinatario",
            table: "documentos",
            type: "character varying(250)",
            maxLength: 250,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(1000)",
            oldMaxLength: 1000,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "destinatario",
            table: "borradores",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(1000)",
            oldMaxLength: 1000,
            oldNullable: true);
    }
}
