using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261129022051_PermisosRecurso : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "hereda_permisos",
            table: "documentos",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.CreateTable(
            name: "permisos_recurso",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: true),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                rol_id = table.Column<Guid>(type: "uuid", nullable: true),
                nivel = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                negado = table.Column<bool>(type: "boolean", nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                otorgado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_permisos_recurso", x => x.id);
                table.CheckConstraint("ck_permisos_recurso_recurso", "(documento_id IS NULL) <> (expediente_id IS NULL)");
                table.CheckConstraint("ck_permisos_recurso_sujeto", "(CASE WHEN usuario_id IS NULL THEN 0 ELSE 1 END + CASE WHEN unidad_id IS NULL THEN 0 ELSE 1 END + CASE WHEN rol_id IS NULL THEN 0 ELSE 1 END) = 1");
                table.ForeignKey(
                    name: "fk_permisos_recurso_documentos_documento_id",
                    column: x => x.documento_id,
                    principalTable: "documentos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_recurso_expedientes_expediente_id",
                    column: x => x.expediente_id,
                    principalTable: "expedientes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_recurso_roles_rol_id",
                    column: x => x.rol_id,
                    principalTable: "roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_recurso_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_permisos_recurso_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_permisos_recurso_documento_id",
            table: "permisos_recurso",
            column: "documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_recurso_expediente_id",
            table: "permisos_recurso",
            column: "expediente_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_recurso_rol_id",
            table: "permisos_recurso",
            column: "rol_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_recurso_unidad_id",
            table: "permisos_recurso",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_permisos_recurso_usuario_id",
            table: "permisos_recurso",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "permisos_recurso");

        migrationBuilder.DropColumn(
            name: "hereda_permisos",
            table: "documentos");
    }
}
