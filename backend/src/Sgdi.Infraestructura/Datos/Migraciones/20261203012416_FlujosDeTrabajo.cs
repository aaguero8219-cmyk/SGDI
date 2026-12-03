using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261203012416_FlujosDeTrabajo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "flujos_definiciones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                pasos = table.Column<string>(type: "text", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_flujos_definiciones", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "flujos_instancias",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                definicion_id = table.Column<Guid>(type: "uuid", nullable: false),
                definicion_version = table.Column<int>(type: "integer", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                pasos = table.Column<string>(type: "text", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                paso_actual = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                iniciado_por = table.Column<Guid>(type: "uuid", nullable: false),
                iniciado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                terminado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_flujos_instancias", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "flujos_tareas",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                instancia_id = table.Column<Guid>(type: "uuid", nullable: false),
                paso_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                paso_nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                rol_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                vence = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                atendida_por = table.Column<Guid>(type: "uuid", nullable: true),
                atendida_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                comentario = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_flujos_tareas", x => x.id);
                table.ForeignKey(
                    name: "fk_flujos_tareas_flujos_instancias_instancia_id",
                    column: x => x.instancia_id,
                    principalTable: "flujos_instancias",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_flujos_definiciones_codigo",
            table: "flujos_definiciones",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_flujos_instancias_documento_id_estado",
            table: "flujos_instancias",
            columns: new[] { "documento_id", "estado" });

        migrationBuilder.CreateIndex(
            name: "ix_flujos_tareas_estado_usuario_id",
            table: "flujos_tareas",
            columns: new[] { "estado", "usuario_id" });

        migrationBuilder.CreateIndex(
            name: "ix_flujos_tareas_instancia_id",
            table: "flujos_tareas",
            column: "instancia_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "flujos_definiciones");

        migrationBuilder.DropTable(
            name: "flujos_tareas");

        migrationBuilder.DropTable(
            name: "flujos_instancias");
    }
}
