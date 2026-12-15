using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261215200903_RespuestaVinculada : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "responde_a_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "responde_a_id",
            table: "borradores",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_documentos_responde_a_id",
            table: "documentos",
            column: "responde_a_id",
            filter: "responde_a_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_borradores_responde_a_id",
            table: "borradores",
            column: "responde_a_id",
            filter: "responde_a_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_documentos_responde_a_id",
            table: "documentos");

        migrationBuilder.DropIndex(
            name: "ix_borradores_responde_a_id",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "responde_a_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "responde_a_id",
            table: "borradores");
    }
}
