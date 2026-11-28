using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Infraestructura.Datos;

public sealed class SgdiDbContext(DbContextOptions<SgdiDbContext> opciones) : DbContext(opciones), IDataProtectionKeyContext
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Unidad> Unidades => Set<Unidad>();
    public DbSet<Rol> Roles => Set<Rol>();
    public DbSet<Permiso> Permisos => Set<Permiso>();
    public DbSet<RolPermiso> RolesPermisos => Set<RolPermiso>();
    public DbSet<UsuarioRol> UsuariosRoles => Set<UsuarioRol>();
    public DbSet<Sesion> Sesiones => Set<Sesion>();
    public DbSet<Parametro> Parametros => Set<Parametro>();
    public DbSet<ElementoCatalogo> Catalogos => Set<ElementoCatalogo>();
    public DbSet<OpcionMenu> Menu => Set<OpcionMenu>();
    public DbSet<EventoBitacora> Bitacora => Set<EventoBitacora>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.NombreUsuario).HasMaxLength(80);
            e.Property(x => x.NombreCompleto).HasMaxLength(160);
            e.Property(x => x.Correo).HasMaxLength(200);
            e.Property(x => x.Cargo).HasMaxLength(120);
            e.Property(x => x.HashContrasena).HasMaxLength(400);
            e.Property(x => x.SecretoMfaCifrado).HasMaxLength(1000);
            // Únicos sin distinguir mayúsculas: se guardan normalizados en minúscula.
            e.HasIndex(x => x.NombreUsuario).IsUnique();
            e.HasIndex(x => x.Correo).IsUnique();
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.SelloSeguridad).IsConcurrencyToken();
        });

        m.Entity<Unidad>(e =>
        {
            e.ToTable("unidades");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.HasIndex(x => x.Codigo).IsUnique();
        });

        m.Entity<Rol>(e =>
        {
            e.ToTable("roles");
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.HasIndex(x => x.Codigo).IsUnique();
        });

        m.Entity<Permiso>(e =>
        {
            e.ToTable("permisos");
            e.HasKey(x => x.Codigo);
            e.Property(x => x.Codigo).HasMaxLength(80);
            e.Property(x => x.Modulo).HasMaxLength(80);
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Descripcion).HasMaxLength(500);
        });

        m.Entity<RolPermiso>(e =>
        {
            e.ToTable("roles_permisos");
            e.HasKey(x => new { x.RolId, x.PermisoCodigo });
            e.HasOne(x => x.Rol).WithMany(r => r.Permisos).HasForeignKey(x => x.RolId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Permiso).WithMany().HasForeignKey(x => x.PermisoCodigo).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<UsuarioRol>(e =>
        {
            e.ToTable("usuarios_roles");
            e.HasKey(x => new { x.UsuarioId, x.RolId });
            e.HasOne(x => x.Usuario).WithMany(u => u.Roles).HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Rol).WithMany().HasForeignKey(x => x.RolId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<Sesion>(e =>
        {
            e.ToTable("sesiones");
            e.Property(x => x.HuellaRenovacion).HasMaxLength(64);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.Agente).HasMaxLength(400);
            e.Property(x => x.MotivoRevocacion).HasMaxLength(200);
            e.Property(x => x.HuellaAnterior).HasMaxLength(64);
            e.HasIndex(x => x.HuellaRenovacion).IsUnique();
            e.HasIndex(x => x.HuellaAnterior);
            e.HasIndex(x => new { x.UsuarioId, x.RevocadaEn });
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<Parametro>(e =>
        {
            e.ToTable("parametros");
            e.HasKey(x => x.Clave);
            e.Property(x => x.Clave).HasMaxLength(120);
            e.Property(x => x.Grupo).HasMaxLength(80);
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.Property(x => x.Descripcion).HasMaxLength(600);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Opciones).HasMaxLength(1000);
        });

        m.Entity<ElementoCatalogo>(e =>
        {
            e.ToTable("catalogos");
            e.Property(x => x.Catalogo).HasMaxLength(60);
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.Property(x => x.Color).HasMaxLength(9);
            e.HasIndex(x => new { x.Catalogo, x.Codigo }).IsUnique();
        });

        m.Entity<OpcionMenu>(e =>
        {
            e.ToTable("menu");
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.Titulo).HasMaxLength(80);
            e.Property(x => x.Grupo).HasMaxLength(80);
            e.Property(x => x.Ruta).HasMaxLength(200);
            e.Property(x => x.Icono).HasMaxLength(60);
            e.Property(x => x.Permiso).HasMaxLength(80);
            e.HasIndex(x => x.Codigo).IsUnique();
        });

        m.Entity<EventoBitacora>(e =>
        {
            e.ToTable("bitacora");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Categoria).HasMaxLength(40);
            e.Property(x => x.Accion).HasMaxLength(120);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Severidad).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Usuario).HasMaxLength(80);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.Agente).HasMaxLength(400);
            e.Property(x => x.Correlacion).HasMaxLength(64);
            e.Property(x => x.EntidadTipo).HasMaxLength(80);
            e.Property(x => x.EntidadId).HasMaxLength(120);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.Property(x => x.Antes).HasColumnType("jsonb");
            e.Property(x => x.Despues).HasColumnType("jsonb");
            e.Property(x => x.Detalle).HasColumnType("jsonb");
            e.Property(x => x.HuellaPrevia).HasMaxLength(64);
            e.Property(x => x.Huella).HasMaxLength(64);
            e.HasIndex(x => x.Fecha).IsDescending();
            e.HasIndex(x => x.Secuencia).IsUnique();
            e.HasIndex(x => new { x.Categoria, x.Fecha });
            e.HasIndex(x => new { x.UsuarioId, x.Fecha });
            e.HasIndex(x => new { x.EntidadTipo, x.EntidadId });
            e.HasIndex(x => x.Correlacion);
            // Índice parcial: el sellador solo busca eventos sin sellar.
            e.HasIndex(x => x.Id).HasFilter("huella IS NULL").HasDatabaseName("ix_bitacora_sin_sellar");
        });

        m.Entity<DataProtectionKey>().ToTable("claves_proteccion");
    }
}
