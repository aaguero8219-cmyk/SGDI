using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Busqueda;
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
    public DbSet<UsuarioUnidad> UsuariosUnidades => Set<UsuarioUnidad>();
    public DbSet<SolicitudVinculoFirma> SolicitudesVinculoFirma => Set<SolicitudVinculoFirma>();
    public DbSet<IntentoFirmaSinCuenta> IntentosFirmaSinCuenta => Set<IntentoFirmaSinCuenta>();
    public DbSet<CertificadoIngreso> CertificadosIngreso => Set<CertificadoIngreso>();
    public DbSet<Sgdi.Dominio.Archivo.TramitePortal> TramitesPortal => Set<Sgdi.Dominio.Archivo.TramitePortal>();
    public DbSet<Sesion> Sesiones => Set<Sesion>();
    public DbSet<LlaveAcceso> LlavesAcceso => Set<LlaveAcceso>();
    public DbSet<ChequeoServicio> ChequeosServicio => Set<ChequeoServicio>();
    public DbSet<ModeloExpediente> ModelosExpediente => Set<ModeloExpediente>();
    public DbSet<CitaVentanilla> CitasVentanilla => Set<CitaVentanilla>();
    public DbSet<CongelamientoLegal> Congelamientos => Set<CongelamientoLegal>();
    public DbSet<ElementoCongelado> ElementosCongelados => Set<ElementoCongelado>();
    public DbSet<CampoTipoDocumental> CamposTipoDocumental => Set<CampoTipoDocumental>();
    public DbSet<ValorMetadato> ValoresMetadato => Set<ValorMetadato>();
    public DbSet<Dominio.FirmaDigital.InvitacionFirma> InvitacionesFirma => Set<Dominio.FirmaDigital.InvitacionFirma>();
    public DbSet<Dominio.FirmaDigital.SobreFirma> SobresFirma => Set<Dominio.FirmaDigital.SobreFirma>();
    public DbSet<SalaDatos> SalasDatos => Set<SalaDatos>();
    public DbSet<AccesoSalaDatos> AccesosSalaDatos => Set<AccesoSalaDatos>();
    public DbSet<OrganoColegiado> OrganosColegiados => Set<OrganoColegiado>();
    public DbSet<MiembroOrgano> MiembrosOrgano => Set<MiembroOrgano>();
    public DbSet<SesionOrgano> SesionesOrgano => Set<SesionOrgano>();
    public DbSet<TemaAcuerdo> TemasAcuerdo => Set<TemaAcuerdo>();
    public DbSet<Acuerdo> Acuerdos => Set<Acuerdo>();
    public DbSet<AsignacionAcuerdo> AsignacionesAcuerdo => Set<AsignacionAcuerdo>();
    public DbSet<VinculoAcuerdo> VinculosAcuerdo => Set<VinculoAcuerdo>();
    public DbSet<AvanceAcuerdo> AvancesAcuerdo => Set<AvanceAcuerdo>();
    public DbSet<ProrrogaAcuerdo> ProrrogasAcuerdo => Set<ProrrogaAcuerdo>();
    public DbSet<ValidacionAcuerdo> ValidacionesAcuerdo => Set<ValidacionAcuerdo>();
    public DbSet<RecordatorioAcuerdo> RecordatoriosAcuerdo => Set<RecordatorioAcuerdo>();
    public DbSet<RecursoAcuerdo> RecursosAcuerdo => Set<RecursoAcuerdo>();
    public DbSet<RelacionAcuerdo> RelacionesAcuerdo => Set<RelacionAcuerdo>();
    public DbSet<VersionAcuerdo> VersionesAcuerdo => Set<VersionAcuerdo>();
    public DbSet<TrasladoAcuerdo> TrasladosAcuerdo => Set<TrasladoAcuerdo>();
    public DbSet<InformePeriodico> InformesPeriodicos => Set<InformePeriodico>();
    public DbSet<ImportacionActa> ImportacionesActa => Set<ImportacionActa>();
    public DbSet<BorradorAcuerdo> BorradoresAcuerdo => Set<BorradorAcuerdo>();
    public DbSet<PuntoSesion> PuntosSesion => Set<PuntoSesion>();
    public DbSet<IntervencionPunto> IntervencionesPunto => Set<IntervencionPunto>();
    public DbSet<AsistenteSesion> AsistentesSesion => Set<AsistenteSesion>();
    public DbSet<VotacionSesion> VotacionesSesion => Set<VotacionSesion>();
    public DbSet<VotoSesion> VotosSesion => Set<VotoSesion>();
    public DbSet<ObservacionActa> ObservacionesActa => Set<ObservacionActa>();
    public DbSet<DocumentoSesion> DocumentosSesion => Set<DocumentoSesion>();
    public DbSet<TranscripcionSesion> TranscripcionesSesion => Set<TranscripcionSesion>();
    public DbSet<LibroActas> LibrosActas => Set<LibroActas>();
    public DbSet<AsientoLibro> AsientosLibro => Set<AsientoLibro>();
    public DbSet<NotaAsiento> NotasAsiento => Set<NotaAsiento>();
    public DbSet<Parametro> Parametros => Set<Parametro>();
    public DbSet<ElementoCatalogo> Catalogos => Set<ElementoCatalogo>();
    public DbSet<EnteExterno> EntesExternos => Set<EnteExterno>();
    public DbSet<OpcionMenu> Menu => Set<OpcionMenu>();
    public DbSet<EventoBitacora> Bitacora => Set<EventoBitacora>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<Expediente> Expedientes => Set<Expediente>();
    public DbSet<Documento> Documentos => Set<Documento>();
    public DbSet<NumeracionDocumental> Numeraciones => Set<NumeracionDocumental>();
    public DbSet<VersionDocumento> Versiones => Set<VersionDocumento>();
    public DbSet<ReplicaVersion> Replicas => Set<ReplicaVersion>();
    public DbSet<NodoClasificacion> Clasificacion => Set<NodoClasificacion>();
    public DbSet<ActaDisposicion> Actas => Set<ActaDisposicion>();
    public DbSet<ActaExpediente> ActasExpedientes => Set<ActaExpediente>();
    public DbSet<Prestamo> Prestamos => Set<Prestamo>();
    public DbSet<Distribucion> Distribuciones => Set<Distribucion>();
    public DbSet<ReglaDistribucion> ReglasDistribucion => Set<ReglaDistribucion>();
    public DbSet<Plantilla> Plantillas => Set<Plantilla>();
    public DbSet<Borrador> Borradores => Set<Borrador>();
    public DbSet<ActaReunion> ActasReunion => Set<ActaReunion>();
    public DbSet<ParteGrabacionActa> PartesGrabacionActa => Set<ParteGrabacionActa>();
    public DbSet<ObservacionMinuta> ObservacionesMinuta => Set<ObservacionMinuta>();
    public DbSet<EventoBorrador> EventosBorrador => Set<EventoBorrador>();
    public DbSet<ModeloPersonal> ModelosPersonales => Set<ModeloPersonal>();
    public DbSet<SolicitudAccesoExpediente> AccesosExpediente => Set<SolicitudAccesoExpediente>();
    public DbSet<AporteMunicipal> AportesMunicipales => Set<AporteMunicipal>();
    public DbSet<PermisoEnteExterno> PermisosEntes => Set<PermisoEnteExterno>();
    public DbSet<Firma> Firmas => Set<Firma>();
    public DbSet<ContenidoTexto> Contenidos => Set<ContenidoTexto>();
    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();
    public DbSet<SuscripcionPush> SuscripcionesPush => Set<SuscripcionPush>();
    public DbSet<ClaveVapid> ClavesVapid => Set<ClaveVapid>();
    public DbSet<PermisoRecurso> PermisosRecurso => Set<PermisoRecurso>();
    public DbSet<ReglaAccesoTipo> ReglasAccesoTipo => Set<ReglaAccesoTipo>();
    public DbSet<UbicacionFisica> Ubicaciones => Set<UbicacionFisica>();
    public DbSet<MovimientoFisico> Movimientos => Set<MovimientoFisico>();
    public DbSet<ActaDocumento> ActasDocumentos => Set<ActaDocumento>();
    public DbSet<LoteDigitalizacion> Lotes => Set<LoteDigitalizacion>();
    public DbSet<ItemLote> ItemsLote => Set<ItemLote>();
    public DbSet<CapturaDigitalizacion> Capturas => Set<CapturaDigitalizacion>();
    public DbSet<SesionEscaneo> SesionesEscaneo => Set<SesionEscaneo>();
    public DbSet<VinculoExterno> VinculosExternos => Set<VinculoExterno>();
    public DbSet<TareaProgramada> Tareas => Set<TareaProgramada>();
    public DbSet<PendientePospuesto> Pospuestos => Set<PendientePospuesto>();
    public DbSet<Dominio.FirmaDigital.SesionFirmaDigital> SesionesFirma => Set<Dominio.FirmaDigital.SesionFirmaDigital>();
    public DbSet<Dominio.FirmaDigital.FirmaCertificada> FirmasCertificadas => Set<Dominio.FirmaDigital.FirmaCertificada>();
    public DbSet<Dominio.FirmaDigital.SelloArchivo> SellosArchivo => Set<Dominio.FirmaDigital.SelloArchivo>();
    public DbSet<Dominio.FirmaDigital.SolicitudFirmaRubrica> FirmasRubrica => Set<Dominio.FirmaDigital.SolicitudFirmaRubrica>();
    public DbSet<Dominio.FirmaDigital.AvisoRubrica> AvisosRubrica => Set<Dominio.FirmaDigital.AvisoRubrica>();
    public DbSet<AjusteIntegracion> Ajustes => Set<AjusteIntegracion>();
    public DbSet<ImportacionMigracion> Importaciones => Set<ImportacionMigracion>();
    public DbSet<InventarioMigracion> InventariosMigracion => Set<InventarioMigracion>();
    public DbSet<MigracionProgramada> MigracionesProgramadas => Set<MigracionProgramada>();
    public DbSet<SuscripcionPushCiudadana> SuscripcionesPushCiudadanas => Set<SuscripcionPushCiudadana>();
    public DbSet<LlaveAccesoCiudadana> LlavesAccesoCiudadanas => Set<LlaveAccesoCiudadana>();
    public DbSet<NivelEstructura> NivelesEstructura => Set<NivelEstructura>();
    public DbSet<NodoProductor> NodosProductores => Set<NodoProductor>();
    public DbSet<VistaGuardada> VistasGuardadas => Set<VistaGuardada>();
    public DbSet<AcuseUnidad> AcusesUnidad => Set<AcuseUnidad>();
    public DbSet<PlantillaNotificacion> PlantillasNotificacion => Set<PlantillaNotificacion>();
    public DbSet<Delegacion> Delegaciones => Set<Delegacion>();
    public DbSet<SerieProductor> SeriesProductores => Set<SerieProductor>();
    public DbSet<MiembroComite> MiembrosComite => Set<MiembroComite>();
    public DbSet<SesionComite> SesionesComite => Set<SesionComite>();
    public DbSet<PuntoAgenda> PuntosAgenda => Set<PuntoAgenda>();
    public DbSet<VotoComite> VotosComite => Set<VotoComite>();
    public DbSet<PropuestaPlazos> PropuestasPlazos => Set<PropuestaPlazos>();
    public DbSet<VersionRetencion> VersionesRetencion => Set<VersionRetencion>();
    public DbSet<Feriado> Feriados => Set<Feriado>();
    public DbSet<Dominio.Integraciones.PerfilArchivado> PerfilesArchivado => Set<Dominio.Integraciones.PerfilArchivado>();
    public DbSet<Dominio.Integraciones.RecepcionAutomatica> Recepciones => Set<Dominio.Integraciones.RecepcionAutomatica>();
    public DbSet<DocumentoMetadato> DocumentosMetadatos => Set<DocumentoMetadato>();
    public DbSet<VerificacionIntegridad> Verificaciones => Set<VerificacionIntegridad>();
    public DbSet<DescripcionArchivistica> Descripciones => Set<DescripcionArchivistica>();
    public DbSet<Ia.FragmentoSemantico> FragmentosSemanticos => Set<Ia.FragmentoSemantico>();
    public DbSet<Edicion.SesionEdicion> SesionesEdicion => Set<Edicion.SesionEdicion>();
    public DbSet<FlujoDefinicion> FlujosDefiniciones => Set<FlujoDefinicion>();
    public DbSet<FlujoInstancia> FlujosInstancias => Set<FlujoInstancia>();
    public DbSet<FlujoTarea> FlujosTareas => Set<FlujoTarea>();
    public DbSet<RegistroAutoridad> Autoridades => Set<RegistroAutoridad>();
    public DbSet<FalloIntegridad> FallosIntegridad => Set<FalloIntegridad>();
    public DbSet<EntregaArchivoNacional> EntregasArchivoNacional => Set<EntregaArchivoNacional>();
    public DbSet<SolicitudInformacion> Solicitudes => Set<SolicitudInformacion>();
    public DbSet<Sgdi.Dominio.Privacidad.AvisoPrivacidad> AvisosPrivacidad => Set<Sgdi.Dominio.Privacidad.AvisoPrivacidad>();
    public DbSet<Sgdi.Dominio.Privacidad.ConsentimientoDatos> Consentimientos => Set<Sgdi.Dominio.Privacidad.ConsentimientoDatos>();
    public DbSet<Sgdi.Dominio.Privacidad.IncidenteDatos> IncidentesDatos => Set<Sgdi.Dominio.Privacidad.IncidenteDatos>();
    public DbSet<Sgdi.Dominio.Privacidad.ReporteProgramado> ReportesProgramados => Set<Sgdi.Dominio.Privacidad.ReporteProgramado>();
    public DbSet<Sgdi.Dominio.Integraciones.BuzonCaptura> BuzonesCaptura => Set<Sgdi.Dominio.Integraciones.BuzonCaptura>();
    public DbSet<Sgdi.Dominio.Privacidad.NotificacionFormal> NotificacionesFormales => Set<Sgdi.Dominio.Privacidad.NotificacionFormal>();
    public DbSet<PresentacionPortal> PresentacionesPortal => Set<PresentacionPortal>();
    public DbSet<AdjuntoSolicitud> AdjuntosSolicitud => Set<AdjuntoSolicitud>();
    public DbSet<EncuestaSatisfaccion> Encuestas => Set<EncuestaSatisfaccion>();
    public DbSet<BusquedaGuardada> BusquedasGuardadas => Set<BusquedaGuardada>();
    public DbSet<RespuestaTipo> RespuestasTipo => Set<RespuestaTipo>();
    public DbSet<CuentaCiudadana> CuentasCiudadanas => Set<CuentaCiudadana>();
    public DbSet<CorreoPortal> CorreosPortal => Set<CorreoPortal>();
    public DbSet<SolicitudDocumento> SolicitudesDocumentos => Set<SolicitudDocumento>();
    public DbSet<CronogramaTransferencia> CronogramasTransferencia => Set<CronogramaTransferencia>();
    public DbSet<Dominio.Integraciones.ClienteApi> ClientesApi => Set<Dominio.Integraciones.ClienteApi>();
    public DbSet<Dominio.Integraciones.SuscripcionWebhook> Webhooks => Set<Dominio.Integraciones.SuscripcionWebhook>();
    public DbSet<Dominio.Integraciones.EntregaWebhook> EntregasWebhook => Set<Dominio.Integraciones.EntregaWebhook>();

    /// <summary>Configuración de búsqueda: español con raíces y sin distinguir tildes (ver migración BusquedaSinTildes).</summary>
    public const string ConfiguracionTexto = "sgdi_es";

    /// <summary>Columnas docx_* del archivo de Word cifrado (borradores y plantillas).</summary>

    private static void ArchivoDocx<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.OwnedNavigationBuilder<T, ArchivoCifrado> a) where T : class
        => Archivo(a, "docx_");

    /// <summary>Columnas cuerpo_word_* del cuerpo trabajado en Word de escritorio (borradores de formulario).</summary>
    private static void ArchivoCuerpoWord(Microsoft.EntityFrameworkCore.Metadata.Builders.OwnedNavigationBuilder<Borrador, ArchivoCifrado> a)
        => Archivo(a, "cuerpo_word_");

    private static void Archivo<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.OwnedNavigationBuilder<T, ArchivoCifrado> a, string prefijo) where T : class
    {
        a.Property(x => x.Proveedor).HasColumnName(prefijo + "proveedor").HasMaxLength(30);
        a.Property(x => x.Ubicacion).HasColumnName(prefijo + "ubicacion").HasMaxLength(400);
        a.Property(x => x.DekEnvuelta).HasColumnName(prefijo + "dek").HasMaxLength(200);
        a.Property(x => x.KekId).HasColumnName(prefijo + "kek").HasMaxLength(60);
        a.Property(x => x.HuellaSha256).HasColumnName(prefijo + "sha256").HasMaxLength(64);
        a.Property(x => x.Tamano).HasColumnName(prefijo + "tamano");
    }


    /// <summary>
    /// Los documentos borrados (en una papelera) quedan fuera de toda consulta por un filtro global. Lo que depende de ellos
    /// (versiones, firmas, distribuciones…) también deja de verse al cruzarse con el documento: es lo que se busca, así que se
    /// silencia el aviso de EF sobre relaciones obligatorias con un extremo filtrado.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder o)
        => o.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios");
            e.Property(x => x.Identificacion).HasMaxLength(30);
            // Una identificación pertenece a una sola cuenta (el ingreso con firma exige exactamente una).
            e.HasIndex(x => x.Identificacion).IsUnique().HasFilter("identificacion IS NOT NULL");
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
            e.Property(x => x.Categoria).HasMaxLength(60);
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

        m.Entity<Sgdi.Dominio.Archivo.TramitePortal>(e =>
        {
            e.ToTable("tramites_portal");
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(2000);
            e.Property(x => x.Requisitos).HasMaxLength(4000);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<Sgdi.Dominio.Archivo.SolicitudInformacion>().HasOne(x => x.Tramite).WithMany().HasForeignKey(x => x.TramiteId).OnDelete(DeleteBehavior.SetNull);

        m.Entity<SolicitudVinculoFirma>(e =>
        {
            e.ToTable("solicitudes_vinculo_firma");
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.NombreCertificado).HasMaxLength(200);
            e.Property(x => x.SerieCertificado).HasMaxLength(120);
            e.Property(x => x.Motivo).HasMaxLength(500);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Estado, x.CreadoEn });
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<IntentoFirmaSinCuenta>(e =>
        {
            e.ToTable("intentos_firma_sin_cuenta");
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.NombreCertificado).HasMaxLength(200);
            e.Property(x => x.SerieCertificado).HasMaxLength(120);
            e.Property(x => x.Medio).HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Estado, x.Identificacion });
        });
        m.Entity<CertificadoIngreso>(e =>
        {
            e.ToTable("certificados_ingreso");
            e.Property(x => x.Serie).HasMaxLength(120);
            e.Property(x => x.Emisor).HasMaxLength(400);
            e.Property(x => x.NombreCertificado).HasMaxLength(200);
            e.Property(x => x.Medio).HasMaxLength(20);
            e.HasIndex(x => new { x.UsuarioId, x.Serie }).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<UsuarioUnidad>(e =>
        {
            e.ToTable("usuarios_unidades");
            e.HasKey(x => new { x.UsuarioId, x.UnidadId });
            e.HasOne(x => x.Usuario).WithMany(u => u.UnidadesAdicionales).HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UnidadId);
        });

        m.Entity<UsuarioRol>(e =>
        {
            e.ToTable("usuarios_roles");
            e.HasKey(x => new { x.UsuarioId, x.RolId });
            e.Property(x => x.Justificacion).HasMaxLength(500);
            e.HasOne(x => x.Usuario).WithMany(u => u.Roles).HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Rol).WithMany().HasForeignKey(x => x.RolId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<CongelamientoLegal>(e =>
        {
            e.ToTable("congelamientos_legales");
            e.Property(x => x.Codigo).HasMaxLength(20);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Referencia).HasMaxLength(200);
            e.Property(x => x.Motivo).HasMaxLength(1000);
            e.Property(x => x.Series).HasMaxLength(2000);
            e.Property(x => x.MotivoLevantamiento).HasMaxLength(1000);
            e.HasMany(x => x.Elementos).WithOne().HasForeignKey(x => x.CongelamientoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ElementoCongelado>(e =>
        {
            e.ToTable("elementos_congelados");
            e.Property(x => x.EntidadTipo).HasMaxLength(20);
            e.HasIndex(x => new { x.CongelamientoId, x.EntidadTipo, x.EntidadId }).IsUnique();
            e.HasIndex(x => new { x.EntidadTipo, x.EntidadId });
        });
        m.Entity<CampoTipoDocumental>(e =>
        {
            e.ToTable("campos_metadato");
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Clave).HasMaxLength(40);
            e.Property(x => x.Etiqueta).HasMaxLength(100);
            e.Property(x => x.Opciones).HasMaxLength(4000);
            e.Property(x => x.Ayuda).HasMaxLength(300);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => new { x.TipoDocumental, x.Clave }).IsUnique();
        });
        m.Entity<ValorMetadato>(e =>
        {
            e.ToTable("valores_metadato");
            e.Property(x => x.Clave).HasMaxLength(40);
            e.Property(x => x.Valor).HasMaxLength(500);
            e.Property(x => x.Numero).HasPrecision(20, 4);
            e.HasIndex(x => new { x.DocumentoId, x.Clave }).IsUnique();
            e.HasIndex(x => new { x.Clave, x.Valor });
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Dominio.FirmaDigital.SobreFirma>(e =>
        {
            e.ToTable("sobres_firma");
            e.Property(x => x.Titulo).HasMaxLength(200);
            e.Property(x => x.Mensaje).HasMaxLength(1000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.HuellaDocumento).HasMaxLength(64);
            e.HasIndex(x => x.DocumentoId);
        });
        m.Entity<SalaDatos>(e =>
        {
            e.ToTable("salas_datos");
            e.Property(x => x.EntidadTipo).HasMaxLength(12);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Organizacion).HasMaxLength(200);
            e.Property(x => x.Motivo).HasMaxLength(500);
            e.Property(x => x.TokenHuella).HasMaxLength(64);
            e.HasIndex(x => x.TokenHuella).IsUnique();
            e.Property(x => x.CodigoHuella).HasMaxLength(64);
            e.Property(x => x.SesionHuella).HasMaxLength(64);
            e.HasIndex(x => new { x.EntidadTipo, x.EntidadId });
        });
        ConfigurarAcuerdos(m);
        ConfigurarActas(m);
        m.Entity<AccesoSalaDatos>(e =>
        {
            e.ToTable("accesos_sala_datos");
            e.Property(x => x.Accion).HasMaxLength(20);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.Agente).HasMaxLength(300);
            e.HasIndex(x => x.SalaId);
            e.HasOne<SalaDatos>().WithMany().HasForeignKey(x => x.SalaId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Dominio.FirmaDigital.InvitacionFirma>(e =>
        {
            e.ToTable("invitaciones_firma");
            e.HasIndex(x => x.SobreId);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.Mensaje).HasMaxLength(1000);
            e.Property(x => x.Metodo).HasMaxLength(10);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.TokenHuella).HasMaxLength(64);
            e.HasIndex(x => x.TokenHuella).IsUnique();
            e.Property(x => x.HuellaDocumento).HasMaxLength(64);
            e.Property(x => x.CodigoHuella).HasMaxLength(64);
            e.Property(x => x.NombreFirma).HasMaxLength(200);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.Agente).HasMaxLength(300);
            e.Property(x => x.MotivoRechazo).HasMaxLength(500);
            e.HasIndex(x => x.DocumentoId);
        });
        m.Entity<CitaVentanilla>(e =>
        {
            e.ToTable("citas_ventanilla");
            e.Property(x => x.Codigo).HasMaxLength(20);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasIndex(x => new { x.Fecha, x.Hora });
            e.Property(x => x.Motivo).HasMaxLength(120);
            e.Property(x => x.Detalle).HasMaxLength(500);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Telefono).HasMaxLength(40);
            e.Property(x => x.CanalAvisoMovil).HasMaxLength(10);
            e.Property(x => x.ClaveHuella).HasMaxLength(64);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
        });
        m.Entity<ModeloExpediente>(e =>
        {
            e.ToTable("modelos_expediente");
            e.Property(x => x.Nombre).HasMaxLength(150);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Requisitos).HasMaxLength(20000);
        });
        m.Entity<ChequeoServicio>(e =>
        {
            e.ToTable("chequeos_servicio");
            e.Property(x => x.Servicio).HasMaxLength(40);
            e.Property(x => x.Detalle).HasMaxLength(500);
            e.HasIndex(x => x.Servicio).IsUnique();
        });
        m.Entity<LlaveAcceso>(e =>
        {
            e.ToTable("llaves_acceso");
            e.Property(x => x.CredencialId).HasMaxLength(1024);
            e.Property(x => x.Nombre).HasMaxLength(100);
            e.Property(x => x.Transportes).HasMaxLength(100);
            e.HasIndex(x => x.CredencialId).IsUnique();
            e.HasIndex(x => x.UsuarioId);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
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

        m.Entity<EnteExterno>(e =>
        {
            e.ToTable("entes_externos");
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Tipo).HasMaxLength(30);
            e.Property(x => x.Provincia).HasMaxLength(60);
            e.Property(x => x.Canton).HasMaxLength(80);
            e.Property(x => x.Siglas).HasMaxLength(30);
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.Contacto).HasMaxLength(160);
            e.Property(x => x.Cargo).HasMaxLength(120);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Telefono).HasMaxLength(40);
            e.Property(x => x.Direccion).HasMaxLength(400);
            e.HasIndex(x => x.Nombre);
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

        m.Entity<Expediente>(e =>
        {
            e.ToTable("expedientes");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasOne(x => x.EnteExterno).WithMany().HasForeignKey(x => x.EnteExternoId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.EnteExternoId);
            e.Property(x => x.Titulo).HasMaxLength(250);
            e.Property(x => x.Descripcion).HasMaxLength(2000);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Fase).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.MotivoBloqueo).HasMaxLength(500);
            e.Property(x => x.DeclaratoriaNumero).HasMaxLength(80);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasIndex(x => new { x.Estado, x.CreadoEn });
            e.HasIndex(x => new { x.Fase, x.Estado });
            e.HasOne(x => x.Ubicacion).WithMany().HasForeignKey(x => x.UbicacionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Responsable).WithMany().HasForeignKey(x => x.ResponsableId).OnDelete(DeleteBehavior.SetNull);
        });

        m.Entity<Documento>(e =>
        {
            e.ToTable("documentos");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.ClaveConsultaHuella).HasMaxLength(64);
            e.Property(x => x.CorreoSeguimiento).HasMaxLength(254);
            e.Property(x => x.NumeroRemitente).HasMaxLength(80);
            e.HasIndex(x => x.NumeroRemitente);
            e.Property(x => x.EstadoAvisado).HasMaxLength(20);
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Asunto).HasMaxLength(2000);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Soporte).HasMaxLength(10);
            e.Property(x => x.CanalRecepcion).HasMaxLength(60);
            e.Property(x => x.Remitente).HasMaxLength(250);
            e.Property(x => x.Destinatario).HasMaxLength(1000);
            e.HasIndex(x => x.DatosCompletos).HasFilter("datos_completos = false");
            e.Property(x => x.PalabrasClave).HasMaxLength(500);
            e.Property(x => x.MotivoAnulacion).HasMaxLength(500);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.EnPapelera).HasConversion<string>().HasMaxLength(14).HasDefaultValue(UbicacionPapelera.Ninguna).HasSentinel(UbicacionPapelera.Ninguna);
            e.Property(x => x.MotivoBorrado).HasMaxLength(500);
            e.HasIndex(x => x.EnPapelera).HasFilter("en_papelera <> 'Ninguna'");
            // Un documento borrado desaparece de todas las consultas; solo las papeleras lo ven (IgnoreQueryFilters).
            e.HasQueryFilter(x => x.EnPapelera == UbicacionPapelera.Ninguna);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.Fase).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.MotivoBloqueo).HasMaxLength(500);
            e.Property(x => x.DeclaratoriaNumero).HasMaxLength(80);
            e.Property(x => x.FundamentoTachado).HasMaxLength(2000);
            e.HasIndex(x => x.DocumentoOrigenId).HasFilter("documento_origen_id IS NOT NULL");
            e.HasIndex(x => x.RespondeAId).HasFilter("responde_a_id IS NOT NULL");
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.NumeroOficial).HasMaxLength(80);
            e.HasIndex(x => x.NumeroOficial).IsUnique().HasFilter("numero_oficial IS NOT NULL");
            e.HasIndex(x => x.CreadoEn).IsDescending();
            e.HasIndex(x => new { x.ExpedienteId, x.Folio });
            e.HasIndex(x => new { x.NivelAcceso, x.UnidadId });
            e.HasIndex(x => x.TipoDocumental);
            e.HasOne(x => x.Expediente).WithMany(x => x.Documentos).HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Creador).WithMany().HasForeignKey(x => x.CreadoPor).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Dominio.FirmaDigital.SolicitudFirmaRubrica>(e =>
        {
            e.ToTable("firmas_rubrica");
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.ReferenciaExterna).HasMaxLength(100);
            e.Property(x => x.Calidad).HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.HuellaOriginal).HasMaxLength(64);
            e.Property(x => x.Detalle).HasMaxLength(500);
            e.HasIndex(x => x.Codigo);
            e.HasIndex(x => x.ReferenciaExterna).IsUnique();
            e.HasIndex(x => new { x.DocumentoId, x.Estado });
        });

        m.Entity<Dominio.FirmaDigital.AvisoRubrica>(e =>
        {
            e.ToTable("avisos_rubrica");
            e.HasKey(x => x.EventoId);
            e.Property(x => x.EventoId).HasMaxLength(60);
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.Estado).HasMaxLength(20);
        });

        m.Entity<ReplicaVersion>(e =>
        {
            e.ToTable("replicas_version");
            e.HasKey(x => new { x.VersionId, x.Proveedor });
            e.Property(x => x.Proveedor).HasMaxLength(30);
            e.HasIndex(x => x.Proveedor);
            e.HasOne<VersionDocumento>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<VersionDocumento>(e =>
        {
            e.ToTable("versiones_documento");
            e.Property(x => x.NombreArchivo).HasMaxLength(260);
            e.Property(x => x.TipoContenido).HasMaxLength(150);
            e.Property(x => x.HuellaSha256).HasMaxLength(64);
            e.Property(x => x.Proveedor).HasMaxLength(30);
            e.Property(x => x.Ubicacion).HasMaxLength(400);
            e.Property(x => x.DekEnvuelta).HasMaxLength(200);
            e.Property(x => x.KekId).HasMaxLength(60);
            e.Property(x => x.Algoritmo).HasMaxLength(40);
            e.Property(x => x.Comentario).HasMaxLength(500);
            e.HasIndex(x => new { x.DocumentoId, x.Numero }).IsUnique();
            e.HasOne(x => x.Documento).WithMany(d => d.Versiones).HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<NodoClasificacion>(e =>
        {
            e.ToTable("clasificacion");
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.Property(x => x.Justificacion).HasMaxLength(1000);
            e.Property(x => x.NivelAccesoSugerido).HasMaxLength(10);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Disposicion).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.DatosPersonales).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.DeclaratoriaNumero).HasMaxLength(80);
            e.Property(x => x.DeclaratoriaObservacion).HasMaxLength(1000);
            e.Ignore(x => x.LlevaRetencion);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasOne(x => x.Padre).WithMany(x => x.Hijos).HasForeignKey(x => x.PadreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
        });

        m.Entity<ActaDisposicion>(e =>
        {
            e.ToTable("actas_disposicion");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Justificacion).HasMaxLength(2000);
            e.Property(x => x.MotivoRechazo).HasMaxLength(500);
            e.Property(x => x.Acuerdo).HasMaxLength(40);
            e.Property(x => x.ObservacionesRecepcion).HasMaxLength(2000);
            e.Property(x => x.AvalEntidad).HasMaxLength(200);
            e.Property(x => x.AvalNumero).HasMaxLength(80);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasIndex(x => new { x.Estado, x.CreadoEn });
            e.HasOne(x => x.Creador).WithMany().HasForeignKey(x => x.CreadoPor).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Aprobador).WithMany().HasForeignKey(x => x.AprobadoPor).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<MiembroComite>(e =>
        {
            e.ToTable("miembros_comite");
            e.Property(x => x.Cargo).HasMaxLength(80);
            e.HasIndex(x => x.UsuarioId).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<SesionComite>(e =>
        {
            e.ToTable("sesiones_comite");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Lugar).HasMaxLength(200);
            e.Property(x => x.Observaciones).HasMaxLength(4000);
        });
        m.Entity<AsistenciaSesion>(e =>
        {
            e.ToTable("asistencias_sesion");
            e.HasKey(x => new { x.SesionId, x.MiembroId });
            e.HasOne<SesionComite>().WithMany(s => s.Asistencias).HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Miembro).WithMany().HasForeignKey(x => x.MiembroId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<PuntoAgenda>(e =>
        {
            e.ToTable("puntos_agenda");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.Property(x => x.Acuerdo).HasMaxLength(40);
            e.HasOne(x => x.Sesion).WithMany(s => s.Puntos).HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Acta).WithMany().HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Propuesta).WithMany().HasForeignKey(x => x.PropuestaId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<VotoComite>(e =>
        {
            e.ToTable("votos_comite");
            e.HasKey(x => new { x.PuntoId, x.MiembroId });
            e.Property(x => x.Sentido).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Razonamiento).HasMaxLength(1000);
            e.HasOne<PuntoAgenda>().WithMany(p => p.Votos).HasForeignKey(x => x.PuntoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Miembro).WithMany().HasForeignKey(x => x.MiembroId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<PropuestaPlazos>(e =>
        {
            e.ToTable("propuestas_plazos");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Justificacion).HasMaxLength(4000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Acuerdo).HasMaxLength(40);
            e.Property(x => x.MotivoRechazo).HasMaxLength(1000);
            e.Property(x => x.AvalEntidad).HasMaxLength(200);
            e.Property(x => x.AvalNumero).HasMaxLength(80);
            e.HasOne(x => x.Creador).WithMany().HasForeignKey(x => x.CreadoPor).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<CambioPlazos>(e =>
        {
            e.ToTable("cambios_plazos");
            e.Property(x => x.DisposicionAntes).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.DisposicionNueva).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.JustificacionNueva).HasMaxLength(1000);
            e.HasOne<PropuestaPlazos>().WithMany(p => p.Cambios).HasForeignKey(x => x.PropuestaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Serie).WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<VersionRetencion>(e =>
        {
            e.ToTable("versiones_retencion");
            e.Property(x => x.Disposicion).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.Justificacion).HasMaxLength(1000);
            e.Property(x => x.Acuerdo).HasMaxLength(40);
            e.Property(x => x.ResolucionExterna).HasMaxLength(300);
            e.HasIndex(x => new { x.SerieId, x.Version }).IsUnique();
            e.HasOne<NodoClasificacion>().WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CronogramaTransferencia>(e =>
        {
            e.ToTable("cronograma_transferencias");
            e.Property(x => x.Observaciones).HasMaxLength(1000);
            e.HasIndex(x => new { x.Anio, x.AreaId });
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Acta).WithMany().HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<ActaExpediente>(e =>
        {
            e.ToTable("actas_expedientes");
            e.Property(x => x.Soporte).HasMaxLength(20);
            e.Property(x => x.Ubicacion).HasMaxLength(300);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.ObservacionRecepcion).HasMaxLength(500);
            e.HasKey(x => new { x.ActaId, x.ExpedienteId });
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Titulo).HasMaxLength(250);
            e.HasOne(x => x.Acta).WithMany(a => a.Expedientes).HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Prestamo>(e =>
        {
            e.ToTable("prestamos");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Motivo).HasMaxLength(1000);
            e.Property(x => x.Observaciones).HasMaxLength(1000);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasIndex(x => new { x.SolicitanteId, x.Estado });
            e.HasIndex(x => new { x.Estado, x.CreadoEn });
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Solicitante).WithMany().HasForeignKey(x => x.SolicitanteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Gestor).WithMany().HasForeignKey(x => x.GestionadoPor).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ReglaDistribucion>(e =>
        {
            e.ToTable("reglas_distribucion");
            e.Property(x => x.Nombre).HasMaxLength(150);
            e.Property(x => x.RemitenteContiene).HasMaxLength(200);
            e.Property(x => x.AsuntoContiene).HasMaxLength(200);
            e.Property(x => x.TipoDocumental).HasMaxLength(50);
            e.Property(x => x.Instruccion).HasMaxLength(1000);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<Distribucion>(e =>
        {
            e.ToTable("distribuciones");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Instruccion).HasMaxLength(1000);
            e.Property(x => x.Respuesta).HasMaxLength(2000);
            e.HasIndex(x => new { x.UnidadDestinoId, x.Estado });
            e.HasIndex(x => new { x.UsuarioDestinoId, x.Estado });
            e.HasOne(x => x.Documento).WithMany(d => d.Distribuciones).HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.UnidadDestino).WithMany().HasForeignKey(x => x.UnidadDestinoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.UsuarioDestino).WithMany().HasForeignKey(x => x.UsuarioDestinoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Remitente).WithMany().HasForeignKey(x => x.EnviadoPor).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.Asignacion, x.Estado });
        });

        m.Entity<Plantilla>(e =>
        {
            e.ToTable("plantillas");
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.NivelAccesoSugerido).HasMaxLength(10);
            e.Property(x => x.AsuntoSugerido).HasMaxLength(500);
            e.Property(x => x.Cuerpo).HasMaxLength(50000);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.OwnsOne(x => x.Docx, ArchivoDocx);
            e.OwnsOne(x => x.Fondo, a => Archivo(a, "fondo_"));
            e.Property(x => x.FondoNombre).HasMaxLength(200);
            e.Property(x => x.FondoMargenes).HasMaxLength(60);
            e.Property(x => x.Campos).HasColumnType("jsonb");
        });

        m.Entity<Borrador>(e =>
        {
            e.ToTable("borradores");
            e.HasIndex(x => x.RespondeAId).HasFilter("responde_a_id IS NOT NULL");
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Destinatario).HasMaxLength(1000);
            e.Property(x => x.Asunto).HasMaxLength(500);
            e.Property(x => x.Cuerpo).HasMaxLength(100000);
            e.Property(x => x.ObservacionRevision).HasMaxLength(1000);
            e.OwnsOne(x => x.Docx, ArchivoDocx);
            e.Property(x => x.CuerpoHtml).HasMaxLength(2_000_000);
            e.OwnsOne(x => x.CuerpoWord, ArchivoCuerpoWord);
            e.Property(x => x.Campos).HasColumnType("jsonb");
            e.Property(x => x.Destinos).HasColumnType("jsonb");
            e.Property(x => x.Correos).HasColumnType("jsonb");
            e.Property(x => x.Envio).HasColumnType("jsonb");
            // Texto y no jsonb: se busca con LIKE quién es remitente (bandejas y acceso al borrador).
            e.Property(x => x.Remitentes).HasMaxLength(2000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Revision).IsConcurrencyToken();
            e.HasIndex(x => new { x.AutorId, x.Estado });
            e.HasIndex(x => new { x.RevisorId, x.Estado });
            e.HasOne(x => x.Plantilla).WithMany().HasForeignKey(x => x.PlantillaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Autor).WithMany().HasForeignKey(x => x.AutorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Revisor).WithMany().HasForeignKey(x => x.RevisorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Firmante).WithMany().HasForeignKey(x => x.FirmanteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Documento).WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<AporteMunicipal>(e =>
        {
            e.ToTable("aportes_municipales");
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Descripcion).HasMaxLength(2000);
            e.Property(x => x.NombreArchivo).HasMaxLength(200);
            e.Property(x => x.TipoContenido).HasMaxLength(100);
            e.Property(x => x.Observacion).HasMaxLength(1000);
            e.Property(x => x.FirmaEstado).HasMaxLength(20);
            e.Property(x => x.FirmaDetalle).HasMaxLength(1000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.OwnsOne(x => x.Archivo, a => Archivo(a, "archivo_"));
            e.HasIndex(x => new { x.ExpedienteId, x.Estado });
            e.HasIndex(x => x.AccesoId);
            e.HasOne(x => x.Acceso).WithMany().HasForeignKey(x => x.AccesoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PermisoEnteExterno>(e =>
        {
            e.ToTable("permisos_entes");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Cargo).HasMaxLength(150);
            e.Property(x => x.Motivo).HasMaxLength(2000);
            e.Property(x => x.MotivoRevocacion).HasMaxLength(1000);
            e.HasIndex(x => new { x.CuentaCiudadanaId, x.Hasta });
            e.HasIndex(x => new { x.EnteExternoId, x.UnidadId });
            e.HasOne(x => x.Cuenta).WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Ente).WithMany().HasForeignKey(x => x.EnteExternoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Expedientes).WithOne().HasForeignKey(x => x.PermisoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PermisoEnteExpediente>(e =>
        {
            e.ToTable("permisos_entes_expedientes");
            e.HasKey(x => new { x.PermisoId, x.ExpedienteId });
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SolicitudAccesoExpediente>(e =>
        {
            e.ToTable("accesos_expediente");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.MunicipalidadCodigo).HasMaxLength(60);
            e.Property(x => x.Municipalidad).HasMaxLength(200);
            e.Property(x => x.Cargo).HasMaxLength(150);
            e.Property(x => x.Motivo).HasMaxLength(2000);
            e.Property(x => x.Observacion).HasMaxLength(1000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.CuentaCiudadanaId, x.CreadoEn });
            e.HasIndex(x => new { x.ExpedienteId, x.Estado });
            e.HasOne(x => x.Cuenta).WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<ModeloPersonal>(e =>
        {
            e.ToTable("modelos_personales");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.HasIndex(x => new { x.UsuarioId, x.Nombre }).IsUnique();
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Borrador>().WithMany().HasForeignKey(x => x.BorradorId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<EventoBorrador>(e =>
        {
            e.ToTable("eventos_borrador");
            e.Property(x => x.Tipo).HasMaxLength(20);
            e.Property(x => x.Texto).HasMaxLength(1000);
            e.Property(x => x.Cambios).HasColumnType("jsonb");
            e.Property(x => x.VersionAutor).HasColumnType("jsonb");
            e.HasIndex(x => new { x.BorradorId, x.CreadoEn });
            e.HasOne<Borrador>().WithMany().HasForeignKey(x => x.BorradorId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Firma>(e =>
        {
            e.ToTable("firmas");
            e.Property(x => x.NombreFirmante).HasMaxLength(160);
            e.Property(x => x.CargoFirmante).HasMaxLength(120);
            e.Property(x => x.Calidad).HasMaxLength(20);
            e.Property(x => x.HuellaSha256).HasMaxLength(64);
            e.Property(x => x.CodigoVerificacion).HasMaxLength(20);
            e.Property(x => x.MetodoAutenticacion).HasMaxLength(20);
            e.Property(x => x.Algoritmo).HasMaxLength(40);
            e.Property(x => x.ClaveId).HasMaxLength(60);
            e.Property(x => x.Sello).HasMaxLength(200);
            e.Property(x => x.Ip).HasMaxLength(64);
            e.Property(x => x.CertificadoPades).HasMaxLength(400);
            e.Property(x => x.HuellaCertificadoPades).HasMaxLength(64);
            e.HasIndex(x => x.CodigoVerificacion).IsUnique();
            e.HasIndex(x => new { x.DocumentoId, x.VersionNumero });
            e.HasOne(x => x.Documento).WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ContenidoTexto>(e =>
        {
            e.ToTable("contenidos_texto");
            e.HasKey(x => x.VersionId);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Metodo).HasMaxLength(20);
            e.Property(x => x.Detalle).HasMaxLength(500);
            e.HasIndex(x => x.DocumentoId);
            if (Database.IsNpgsql())
            {
                e.HasGeneratedTsVectorColumn(x => x.Vector!, ConfiguracionTexto, x => new { x.Texto });
                e.HasIndex(x => x.Vector).HasMethod("GIN");
            }
            else e.Ignore(x => x.Vector);
        });

        m.Entity<UbicacionFisica>(e =>
        {
            e.ToTable("ubicaciones_fisicas");
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Observaciones).HasMaxLength(500);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasOne(x => x.Padre).WithMany().HasForeignKey(x => x.PadreId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<MovimientoFisico>(e =>
        {
            e.ToTable("movimientos_fisicos");
            e.Property(x => x.Motivo).HasMaxLength(500);
            e.HasIndex(x => new { x.ExpedienteId, x.CreadoEn });
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Desde).WithMany().HasForeignKey(x => x.DesdeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Hacia).WithMany().HasForeignKey(x => x.HaciaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Acta).WithMany().HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ActaDocumento>(e =>
        {
            e.ToTable("actas_documentos");
            e.HasKey(x => new { x.ActaId, x.DocumentoId });
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.HasOne(x => x.Acta).WithMany(a => a.Documentos).HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Documento).WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<LoteDigitalizacion>(e =>
        {
            e.Property(x => x.ModoColor).HasMaxLength(20);
            e.Property(x => x.Escaner).HasMaxLength(120);
            e.ToTable("lotes_digitalizacion");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasOne(x => x.Expediente).WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Creador).WithMany().HasForeignKey(x => x.CreadoPor).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ItemLote>(e =>
        {
            e.ToTable("items_lote");
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.NombreArchivo).HasMaxLength(260);
            e.Property(x => x.TipoContenido).HasMaxLength(150);
            e.Property(x => x.HuellaSha256).HasMaxLength(64);
            e.Property(x => x.Proveedor).HasMaxLength(30);
            e.Property(x => x.Ubicacion).HasMaxLength(400);
            e.Property(x => x.DekEnvuelta).HasMaxLength(200);
            e.Property(x => x.KekId).HasMaxLength(60);
            e.Property(x => x.Alertas).HasMaxLength(500);
            e.Property(x => x.Observacion).HasMaxLength(500);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Asunto).HasMaxLength(2000);
            e.Property(x => x.Remitente).HasMaxLength(300);
            e.Property(x => x.PalabrasClave).HasMaxLength(500);
            e.Property(x => x.NotaIa).HasMaxLength(500);
            e.HasIndex(x => new { x.LoteId, x.Orden });
            e.HasOne(x => x.Lote).WithMany(l => l.Items).HasForeignKey(x => x.LoteId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<CapturaDigitalizacion>(e =>
        {
            e.ToTable("capturas_digitalizacion");
            e.Property(x => x.Origen).HasMaxLength(20);
            e.Property(x => x.Modo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Dispositivo).HasMaxLength(200);
            e.Property(x => x.Detalle).HasMaxLength(1000);
            e.HasIndex(x => new { x.LoteId, x.CreadoEn });
            e.HasOne(x => x.Lote).WithMany().HasForeignKey(x => x.LoteId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<SesionEscaneo>(e =>
        {
            e.ToTable("sesiones_escaneo");
            e.Property(x => x.HuellaToken).HasMaxLength(64);
            e.Property(x => x.Codigo).HasMaxLength(10);
            e.HasIndex(x => x.HuellaToken).IsUnique();
            e.HasOne<LoteDigitalizacion>().WithMany().HasForeignKey(x => x.LoteId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<ReglaAccesoTipo>(e =>
        {
            e.ToTable("reglas_acceso_tipo", t =>
                t.HasCheckConstraint("ck_reglas_acceso_tipo_sujeto", "(CASE WHEN usuario_id IS NULL THEN 0 ELSE 1 END + CASE WHEN unidad_id IS NULL THEN 0 ELSE 1 END + CASE WHEN rol_id IS NULL THEN 0 ELSE 1 END) = 1"));
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Nivel).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Motivo).HasMaxLength(500);
            e.HasIndex(x => x.TipoDocumental);
            e.HasIndex(x => x.UsuarioId);
            e.HasIndex(x => x.UnidadId);
            e.HasIndex(x => x.RolId);
            e.HasOne(x => x.UnidadDocumento).WithMany().HasForeignKey(x => x.UnidadDocumentoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Rol).WithMany().HasForeignKey(x => x.RolId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<PermisoRecurso>(e =>
        {
            e.ToTable("permisos_recurso", t =>
            {
                t.HasCheckConstraint("ck_permisos_recurso_recurso", "(documento_id IS NULL) <> (expediente_id IS NULL)");
                t.HasCheckConstraint("ck_permisos_recurso_sujeto", "(CASE WHEN usuario_id IS NULL THEN 0 ELSE 1 END + CASE WHEN unidad_id IS NULL THEN 0 ELSE 1 END + CASE WHEN rol_id IS NULL THEN 0 ELSE 1 END) = 1");
            });
            e.Property(x => x.Nivel).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Motivo).HasMaxLength(500);
            e.HasIndex(x => x.DocumentoId);
            e.HasIndex(x => x.ExpedienteId);
            e.HasIndex(x => x.UsuarioId);
            e.HasOne(x => x.Documento).WithMany(d => d.Permisos).HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Expediente).WithMany(d => d.Permisos).HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Rol).WithMany().HasForeignKey(x => x.RolId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<VistaGuardada>(e =>
        {
            e.ToTable("vistas_guardadas");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.HasIndex(x => x.UsuarioId);
            e.HasIndex(x => new { x.UnidadId, x.Compartida });
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<Delegacion>(e =>
        {
            e.ToTable("delegaciones");
            e.Property(x => x.Motivo).HasMaxLength(300);
            e.HasOne(x => x.Titular).WithMany().HasForeignKey(x => x.TitularId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Suplente).WithMany().HasForeignKey(x => x.SuplenteId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.SuplenteId, x.Hasta });
            e.HasIndex(x => new { x.TitularId, x.Hasta });
        });

        m.Entity<PlantillaNotificacion>(e =>
        {
            e.ToTable("plantillas_notificacion");
            e.HasKey(x => x.Tipo);
            e.Property(x => x.Tipo).HasMaxLength(60);
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Mensaje).HasMaxLength(1000);
        });

        m.Entity<AcuseUnidad>(e =>
        {
            e.ToTable("acuses_unidad");
            e.HasIndex(x => new { x.DocumentoId, x.UnidadId }).IsUnique();
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Unidad>().WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<SuscripcionPush>(e =>
        {
            e.ToTable("suscripciones_push");
            e.Property(x => x.Endpoint).HasMaxLength(1000);
            e.Property(x => x.P256dh).HasMaxLength(200);
            e.Property(x => x.Auth).HasMaxLength(100);
            e.Property(x => x.Dispositivo).HasMaxLength(120);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => x.UsuarioId);
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ClaveVapid>(e =>
        {
            e.ToTable("claves_vapid");
            e.Property(x => x.ClavePublica).HasMaxLength(120);
            e.Property(x => x.ClavePrivadaProtegida).HasMaxLength(1000);
        });
        m.Entity<Notificacion>(e =>
        {
            e.ToTable("notificaciones");
            e.Property(x => x.Tipo).HasMaxLength(60);
            e.Property(x => x.AdjuntoNombre).HasMaxLength(200);
            e.Property(x => x.AdjuntoTipo).HasMaxLength(100);
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Mensaje).HasMaxLength(1000);
            e.Property(x => x.Enlace).HasMaxLength(300);
            e.Property(x => x.ErrorCorreo).HasMaxLength(500);
            e.Property(x => x.IdCorreoExterno).HasMaxLength(60);
            e.Property(x => x.CorreoDestino).HasMaxLength(254);
            e.HasIndex(x => x.CreadoEn);
            e.HasIndex(x => x.IdCorreoExterno).HasFilter("id_correo_externo IS NOT NULL");
            e.HasIndex(x => x.CreadoEn, "ix_notificaciones_push_pendiente").HasFilter("push_pendiente = true");
            e.Property(x => x.Correo).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => new { x.UsuarioId, x.Leida, x.CreadoEn });
            e.HasIndex(x => new { x.Correo, x.ProximoIntento }).HasFilter("correo = 'Pendiente'");
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<VinculoExterno>(e =>
        {
            e.ToTable("vinculos_externos");
            e.Property(x => x.Proveedor).HasMaxLength(40);
            e.Property(x => x.Sujeto).HasMaxLength(200);
            e.Property(x => x.Correo).HasMaxLength(200);
            e.HasIndex(x => new { x.Proveedor, x.Sujeto }).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<Dominio.FirmaDigital.SesionFirmaDigital>(e =>
        {
            e.ToTable("sesiones_firma_digital");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.HuellaToken).HasMaxLength(64);
            e.HasIndex(x => x.HuellaToken).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(12);
            e.Property(x => x.Origen).HasMaxLength(200);
            e.Property(x => x.Calidad).HasMaxLength(20);
            e.Property(x => x.Desafio).HasMaxLength(100);
            e.Property(x => x.HuellaNavegador).HasMaxLength(64);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.Ip).HasMaxLength(60);
            e.Property(x => x.Accion).HasMaxLength(60);
            e.Property(x => x.HuellaCambio).HasMaxLength(64);
            e.Property(x => x.Descripcion).HasMaxLength(300);
            e.HasIndex(x => x.VenceEn);
        });

        m.Entity<Dominio.FirmaDigital.FirmaCertificada>(e =>
        {
            e.ToTable("firmas_certificadas");
            e.Property(x => x.Calidad).HasMaxLength(20);
            e.Property(x => x.NombreCertificado).HasMaxLength(300);
            e.Property(x => x.Identificacion).HasMaxLength(30);
            e.Property(x => x.SerieCertificado).HasMaxLength(80);
            e.Property(x => x.EmisorCertificado).HasMaxLength(400);
            e.Property(x => x.Nivel).HasMaxLength(40);
            e.Property(x => x.Indicacion).HasMaxLength(40);
            e.HasIndex(x => new { x.DocumentoId, x.VersionResultado });
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Dominio.FirmaDigital.SelloArchivo>(e =>
        {
            e.ToTable("sellos_archivo");
            e.HasKey(x => x.DocumentoId);
            e.Property(x => x.UltimoError).HasMaxLength(500);
            e.HasIndex(x => x.SelloVence);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Dominio.Integraciones.ClienteApi>(e =>
        {
            e.ToTable("clientes_api");
            e.Property(x => x.Nombre).HasMaxLength(160);
            e.Property(x => x.Descripcion).HasMaxLength(500);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Prefijo).HasMaxLength(10);
            e.HasIndex(x => x.Prefijo).IsUnique();
            e.Property(x => x.HuellaClave).HasMaxLength(64);
            e.Property(x => x.IpsPermitidas).HasMaxLength(500);
            e.Property(x => x.UltimaIp).HasMaxLength(60);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioServicioId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<Dominio.Integraciones.SuscripcionWebhook>(e =>
        {
            e.ToTable("suscripciones_webhook");
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Eventos).HasMaxLength(1000);
            e.Property(x => x.SecretoCifrado).HasMaxLength(1000);
            e.HasOne(x => x.Cliente).WithMany().HasForeignKey(x => x.ClienteApiId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<Dominio.Integraciones.EntregaWebhook>(e =>
        {
            e.ToTable("entregas_webhook");
            e.Property(x => x.Evento).HasMaxLength(60);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.UltimoError).HasMaxLength(400);
            e.HasIndex(x => new { x.Estado, x.ProximoIntento });
            e.HasIndex(x => x.SuscripcionId);
            e.HasOne<Dominio.Integraciones.SuscripcionWebhook>().WithMany().HasForeignKey(x => x.SuscripcionId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<NivelEstructura>(e =>
        {
            e.ToTable("niveles_estructura");
            e.Property(x => x.Dimension).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Nombre).HasMaxLength(80);
            e.HasIndex(x => new { x.Dimension, x.Orden }).IsUnique();
        });
        m.Entity<NodoProductor>(e =>
        {
            e.ToTable("nodos_productores");
            e.Property(x => x.Dimension).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.HasIndex(x => new { x.Dimension, x.Codigo }).IsUnique();
            e.HasOne(x => x.Nivel).WithMany().HasForeignKey(x => x.NivelId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Padre).WithMany().HasForeignKey(x => x.PadreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Series).WithOne(s => s.Nodo).HasForeignKey(s => s.NodoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SerieProductor>(e =>
        {
            e.ToTable("series_productores");
            e.HasKey(x => new { x.NodoId, x.SerieId });
            e.HasOne(x => x.Serie).WithMany().HasForeignKey(x => x.SerieId).OnDelete(DeleteBehavior.Cascade);
        });
        foreach (var tipo in new[] { typeof(Expediente), typeof(Documento) })
        {
            m.Entity(tipo).HasOne(typeof(NodoProductor), "AreaProductora").WithMany().HasForeignKey("AreaProductoraId").OnDelete(DeleteBehavior.Restrict);
            m.Entity(tipo).HasOne(typeof(NodoProductor), "ProcesoProductor").WithMany().HasForeignKey("ProcesoProductorId").OnDelete(DeleteBehavior.Restrict);
            m.Entity(tipo).HasIndex("AreaProductoraId");
            m.Entity(tipo).HasIndex("ProcesoProductorId");
        }

        m.Entity<ImportacionMigracion>(e =>
        {
            e.ToTable("importaciones_migracion");
            e.Property(x => x.NombreArchivo).HasMaxLength(200);
            e.Property(x => x.HuellaSha256).HasMaxLength(64);
            e.Property(x => x.Estado).HasMaxLength(40);
        });
        m.Entity<InventarioMigracion>(e =>
        {
            e.ToTable("inventarios_migracion");
            e.Property(x => x.Origen).HasMaxLength(20);
            e.Property(x => x.Descripcion).HasMaxLength(400);
            e.HasIndex(x => new { x.CreadoPor, x.CreadoEn });
        });
        m.Entity<MigracionProgramada>(e =>
        {
            e.ToTable("migraciones_programadas");
            e.Property(x => x.Origen).HasMaxLength(20);
            e.Property(x => x.Descripcion).HasMaxLength(400);
            e.Property(x => x.Biblioteca).HasMaxLength(200);
            e.Property(x => x.Raiz).HasMaxLength(1000);
            e.Property(x => x.UltimoEstado).HasMaxLength(40);
            e.Property(x => x.UltimoResumen).HasMaxLength(1000);
            e.Property(x => x.UltimasImportaciones).HasMaxLength(2000);
        });
        m.Entity<SuscripcionPushCiudadana>(e =>
        {
            e.ToTable("suscripciones_push_ciudadanas");
            e.Property(x => x.Endpoint).HasMaxLength(1000);
            e.Property(x => x.P256dh).HasMaxLength(200);
            e.Property(x => x.Auth).HasMaxLength(100);
            e.Property(x => x.Dispositivo).HasMaxLength(120);
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasIndex(x => x.CuentaCiudadanaId);
            e.HasOne(x => x.Cuenta).WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<LlaveAccesoCiudadana>(e =>
        {
            e.ToTable("llaves_acceso_ciudadanas");
            e.Property(x => x.CredencialId).HasMaxLength(1024);
            e.Property(x => x.Nombre).HasMaxLength(100);
            e.HasIndex(x => x.CredencialId).IsUnique();
            e.HasIndex(x => x.CuentaCiudadanaId);
            e.HasOne(x => x.Cuenta).WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Expediente>().Property(x => x.ReferenciaMigracion).HasMaxLength(120);
        m.Entity<Expediente>().HasIndex(x => x.ReferenciaMigracion).IsUnique().HasFilter("referencia_migracion IS NOT NULL");
        m.Entity<Documento>().Property(x => x.ReferenciaMigracion).HasMaxLength(120);
        m.Entity<Documento>().HasIndex(x => x.ReferenciaMigracion).IsUnique().HasFilter("referencia_migracion IS NOT NULL");

        m.Entity<AjusteIntegracion>(e =>
        {
            e.ToTable("ajustes_integracion");
            e.HasKey(x => x.Clave);
            e.Property(x => x.Clave).HasMaxLength(200);
            e.Property(x => x.Valor).HasMaxLength(8000);
        });

        m.Entity<CorreoPortal>(e =>
        {
            e.ToTable("correos_portal");
            e.Property(x => x.Para).HasMaxLength(254);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Asunto).HasMaxLength(300);
            e.Property(x => x.Tipo).HasMaxLength(40);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.IdCorreoExterno).HasMaxLength(200);
            e.HasIndex(x => x.CreadoEn);
            e.HasIndex(x => x.Para);
            e.HasOne<CuentaCiudadana>().WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<SolicitudInformacion>().WithMany().HasForeignKey(x => x.SolicitudId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<PendientePospuesto>(e =>
        {
            e.ToTable("pendientes_pospuestos");
            e.HasKey(x => new { x.UsuarioId, x.Clave });
            e.Property(x => x.Clave).HasMaxLength(60);
            e.HasOne<Sgdi.Dominio.Seguridad.Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<TareaProgramada>(e =>
        {
            e.ToTable("tareas_programadas");
            e.HasKey(x => x.Codigo);
            e.Property(x => x.Codigo).HasMaxLength(60);
        });

        m.Entity<Consecutivo>(e =>
        {
            e.ToTable("consecutivos");
            e.HasKey(x => new { x.Clave, x.Anio });
            e.Property(x => x.Clave).HasMaxLength(80);
        });

        m.Entity<NumeracionDocumental>(e =>
        {
            e.ToTable("numeraciones");
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Identificador).HasMaxLength(30);
            e.Property(x => x.Formato).HasMaxLength(80);
            e.HasIndex(x => new { x.TipoDocumental, x.UnidadId }).IsUnique().AreNullsDistinct(false);
        });

        m.Entity<DataProtectionKey>().ToTable("claves_proteccion");

        m.Entity<Dominio.Integraciones.PerfilArchivado>(e =>
        {
            e.ToTable("perfiles_archivado");
            e.HasIndex(x => x.ClienteApiId).IsUnique();
            e.HasOne(x => x.Cliente).WithMany().HasForeignKey(x => x.ClienteApiId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.TiposPermitidos).HasMaxLength(1000);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.SeriesPermitidas).HasMaxLength(2000);
            e.Property(x => x.SerieExpediente).HasMaxLength(60);
            e.Property(x => x.ModoExpediente).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Metadatos).HasMaxLength(8000);
        });
        m.Entity<Dominio.Integraciones.RecepcionAutomatica>(e =>
        {
            e.ToTable("recepciones_automaticas");
            e.Property(x => x.Referencia).HasMaxLength(120);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(14);
            e.Property(x => x.CodigoDocumento).HasMaxLength(30);
            e.Property(x => x.CodigoExpediente).HasMaxLength(30);
            e.Property(x => x.NombreArchivo).HasMaxLength(260);
            e.Property(x => x.HuellaSha256).HasMaxLength(64);
            e.Property(x => x.Errores).HasMaxLength(4000);
            e.Property(x => x.Ip).HasMaxLength(60);
            e.HasIndex(x => new { x.ClienteApiId, x.RecibidoEn });
        });
        m.Entity<DocumentoMetadato>(e =>
        {
            e.ToTable("documentos_metadatos");
            e.HasKey(x => new { x.DocumentoId, x.Clave });
            e.Property(x => x.Clave).HasMaxLength(60);
            e.Property(x => x.Valor).HasMaxLength(500);
            e.HasIndex(x => new { x.Clave, x.Valor });
            e.HasOne<Documento>().WithMany(d => d.Metadatos).HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<FlujoDefinicion>(e =>
        {
            e.ToTable("flujos_definiciones");
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(40);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Serie).HasMaxLength(60);
        });
        m.Entity<FlujoInstancia>(e =>
        {
            e.ToTable("flujos_instancias");
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.PasoActual).HasMaxLength(40);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => new { x.DocumentoId, x.Estado });
            e.HasMany(x => x.Tareas).WithOne(x => x.Instancia).HasForeignKey(x => x.InstanciaId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<FlujoTarea>(e =>
        {
            e.ToTable("flujos_tareas");
            e.Property(x => x.PasoId).HasMaxLength(40);
            e.Property(x => x.PasoNombre).HasMaxLength(120);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Comentario).HasMaxLength(2000);
            e.HasIndex(x => new { x.Estado, x.UsuarioId });
        });
        m.Entity<Edicion.SesionEdicion>(e =>
        {
            e.ToTable("sesiones_edicion");
            e.Property(x => x.ItemId).HasMaxLength(200);
            e.Property(x => x.UrlEdicion).HasMaxLength(2000);
            e.Property(x => x.NombreArchivo).HasMaxLength(260);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => new { x.DocumentoId, x.Estado });
        });
        m.Entity<Ia.FragmentoSemantico>(e =>
        {
            e.ToTable("fragmentos_semanticos");
            e.Property(x => x.EntidadTipo).HasMaxLength(12);
            e.Property(x => x.Modelo).HasMaxLength(160);
            e.Property(x => x.Texto).HasMaxLength(2000);
            e.HasIndex(x => new { x.EntidadTipo, x.EntidadId });
            e.HasIndex(x => x.Modelo);
        });
        m.Entity<DescripcionArchivistica>(e =>
        {
            e.ToTable("descripciones_archivisticas");
            e.HasIndex(x => new { x.Nivel, x.EntidadId }).IsUnique();
            e.Property(x => x.Nivel).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            foreach (var p in new[] { nameof(DescripcionArchivistica.Titulo), nameof(DescripcionArchivistica.Fechas), nameof(DescripcionArchivistica.VolumenSoporte),
                nameof(DescripcionArchivistica.Lengua), nameof(DescripcionArchivistica.ReglasNormas), nameof(DescripcionArchivistica.FechasDescripcion) })
                e.Property(p).HasMaxLength(500);
        });
        m.Entity<RegistroAutoridad>(e =>
        {
            e.ToTable("registros_autoridad");
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(60);
            e.Property(x => x.FormaAutorizada).HasMaxLength(300);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.FechasExistencia).HasMaxLength(200);
            e.Property(x => x.NivelDetalle).HasMaxLength(60);
        });
        m.Entity<VerificacionIntegridad>(e =>
        {
            e.ToTable("verificaciones_integridad");
            e.Property(x => x.Origen).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.IniciadaEn);
        });
        m.Entity<FalloIntegridad>(e =>
        {
            e.ToTable("fallos_integridad");
            e.Property(x => x.CodigoDocumento).HasMaxLength(30);
            e.Property(x => x.HuellaRegistrada).HasMaxLength(64);
            e.Property(x => x.HuellaCalculada).HasMaxLength(64);
            e.Property(x => x.Detalle).HasMaxLength(1000);
            e.Property(x => x.Resolucion).HasMaxLength(2000);
            e.HasIndex(x => new { x.AtendidoEn, x.DetectadoEn });
        });
        m.Entity<EntregaArchivoNacional>(e =>
        {
            e.ToTable("entregas_archivo_nacional");
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.Property(x => x.Institucion).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(2000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Expedientes).HasMaxLength(40000);
            e.Property(x => x.HuellaPaquete).HasMaxLength(64);
            e.Property(x => x.MedioEntrega).HasMaxLength(120);
            e.Property(x => x.OficioRemision).HasMaxLength(120);
            e.Property(x => x.RecibidoPor).HasMaxLength(200);
            e.Property(x => x.NumeroRecibo).HasMaxLength(120);
            e.Property(x => x.Observaciones).HasMaxLength(4000);
        });
        m.Entity<NodoClasificacion>().Property(x => x.EventoRetencion).HasMaxLength(120);
        m.Entity<Expediente>().Property(x => x.EventoNota).HasMaxLength(500);
        m.Entity<VersionDocumento>().Property(x => x.FormatoPuid).HasMaxLength(20);
        m.Entity<VersionDocumento>().Property(x => x.FormatoNombre).HasMaxLength(120);
        m.Entity<VersionDocumento>().Property(x => x.FormatoVersion).HasMaxLength(20);
        m.Entity<VersionDocumento>().Property(x => x.FormatoRiesgo).HasMaxLength(12);
        m.Entity<VersionDocumento>().HasIndex(x => x.VerificadaEn);
        m.Entity<Documento>().Property(x => x.ReferenciaExterna).HasMaxLength(120);
        m.Entity<Documento>().HasIndex(x => new { x.SistemaOrigenId, x.ReferenciaExterna }).IsUnique().HasFilter("referencia_externa IS NOT NULL");
        m.Entity<Expediente>().Property(x => x.ClaveExterna).HasMaxLength(120);
        m.Entity<Expediente>().HasIndex(x => new { x.SistemaOrigenId, x.ClaveExterna }).IsUnique().HasFilter("clave_externa IS NOT NULL");

        m.Entity<Feriado>(e =>
        {
            e.ToTable("feriados");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.HasIndex(x => x.Fecha).IsUnique();
        });
        m.Entity<BusquedaGuardada>(e =>
        {
            e.ToTable("busquedas_guardadas");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Filtros).HasMaxLength(2000);
            e.HasIndex(x => x.UsuarioId);
            e.HasIndex(x => x.Alerta);
        });
        m.Entity<RespuestaTipo>(e =>
        {
            e.ToTable("respuestas_tipo");
            e.Property(x => x.Uso).HasMaxLength(20);
            e.Property(x => x.Titulo).HasMaxLength(80);
            e.Property(x => x.Texto).HasMaxLength(2000);
            e.HasIndex(x => x.UsuarioId);
        });
        m.Entity<EncuestaSatisfaccion>(e =>
        {
            e.ToTable("encuestas_satisfaccion");
            e.Property(x => x.Comentario).HasMaxLength(1000);
            e.HasIndex(x => x.SolicitudId).IsUnique().HasFilter("solicitud_id IS NOT NULL");
            e.HasIndex(x => x.DocumentoId).IsUnique().HasFilter("documento_id IS NOT NULL");
            e.HasIndex(x => x.CreadoEn);
        });
        m.Entity<AdjuntoSolicitud>(e =>
        {
            e.ToTable("adjuntos_solicitud");
            e.Property(x => x.NombreArchivo).HasMaxLength(200);
            e.Property(x => x.TipoContenido).HasMaxLength(100);
            e.OwnsOne(x => x.Archivo, a => Archivo(a, "archivo_"));
            e.HasIndex(x => x.PresentacionId);
            e.HasIndex(x => x.SolicitudId);
        });
        m.Entity<PresentacionPortal>(e =>
        {
            e.ToTable("presentaciones_portal");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Identificacion).HasMaxLength(40);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Telefono).HasMaxLength(40);
            e.Property(x => x.CanalAvisoMovil).HasMaxLength(10);
            e.Property(x => x.Asunto).HasMaxLength(300);
            e.Property(x => x.Detalle).HasMaxLength(4000);
            e.Property(x => x.MedioNotificacion).HasMaxLength(300);
            e.Property(x => x.CodigoHuella).HasMaxLength(64);
            e.HasIndex(x => new { x.Correo, x.CreadaEn });
        });
        m.Entity<Sgdi.Dominio.Privacidad.AvisoPrivacidad>(e =>
        {
            e.ToTable("avisos_privacidad");
            e.HasIndex(x => x.Version).IsUnique();
            e.Property(x => x.Texto).HasMaxLength(20000);
        });
        m.Entity<Sgdi.Dominio.Privacidad.ConsentimientoDatos>(e =>
        {
            e.ToTable("consentimientos_datos");
            e.Property(x => x.Correo).HasMaxLength(254);
            e.HasIndex(x => x.Correo);
            e.Property(x => x.Finalidad).HasMaxLength(200);
            e.Property(x => x.Ip).HasMaxLength(64);
        });
        m.Entity<Sgdi.Dominio.Privacidad.NotificacionFormal>(e =>
        {
            e.ToTable("notificaciones_formales");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.HasIndex(x => x.DocumentoId);
            e.Property(x => x.HuellaDocumento).HasMaxLength(64);
            e.Property(x => x.Destinatario).HasMaxLength(200);
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.Mensaje).HasMaxLength(2000);
            e.Property(x => x.IdExterno).HasMaxLength(200);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.HuellaToken).HasMaxLength(64);
            e.HasIndex(x => x.HuellaToken).IsUnique();
            e.Property(x => x.AbiertaIp).HasMaxLength(64);
        });
        m.Entity<Sgdi.Dominio.Integraciones.BuzonCaptura>(e =>
        {
            e.ToTable("buzones_captura");
            e.Property(x => x.Nombre).HasMaxLength(120);
            e.Property(x => x.Servidor).HasMaxLength(200);
            e.Property(x => x.Usuario).HasMaxLength(254);
            e.Property(x => x.ContrasenaCifrada).HasMaxLength(2000);
            e.Property(x => x.Carpeta).HasMaxLength(200);
            e.Property(x => x.CarpetaCapturados).HasMaxLength(200);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.Property(x => x.TipoDocumental).HasMaxLength(60);
            e.Property(x => x.Remitentes).HasMaxLength(1000);
            e.Property(x => x.UltimoError).HasMaxLength(500);
        });
        m.Entity<Sgdi.Dominio.Privacidad.ReporteProgramado>(e =>
        {
            e.ToTable("reportes_programados");
            e.HasIndex(x => x.UsuarioId);
            e.Property(x => x.Seccion).HasMaxLength(30);
            e.Property(x => x.Frecuencia).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.UltimoError).HasMaxLength(500);
        });
        m.Entity<Sgdi.Dominio.Privacidad.IncidenteDatos>(e =>
        {
            e.ToTable("incidentes_datos");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Descripcion).HasMaxLength(4000);
            e.Property(x => x.DatosAfectados).HasMaxLength(1000);
            e.Property(x => x.Medidas).HasMaxLength(4000);
            e.Property(x => x.Cierre).HasMaxLength(2000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
        });
        m.Entity<SolicitudInformacion>(e =>
        {
            e.ToTable("solicitudes_informacion");
            e.Property(x => x.Codigo).HasMaxLength(30);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.SolicitanteNombre).HasMaxLength(200);
            e.Property(x => x.SolicitanteIdentificacion).HasMaxLength(40);
            e.Property(x => x.SolicitanteCorreo).HasMaxLength(200);
            e.Property(x => x.SolicitanteTelefono).HasMaxLength(40);
            e.Property(x => x.CanalAvisoMovil).HasMaxLength(10);
            e.Property(x => x.MedioNotificacion).HasMaxLength(300);
            e.Property(x => x.Canal).HasMaxLength(60);
            e.Property(x => x.Prevencion).HasMaxLength(2000);
            e.Property(x => x.Subsanacion).HasMaxLength(4000);
            e.Property(x => x.Asunto).HasMaxLength(300);
            e.Property(x => x.Detalle).HasMaxLength(4000);
            e.Property(x => x.MotivoProrroga).HasMaxLength(1000);
            e.Property(x => x.Respuesta).HasMaxLength(4000);
            e.Property(x => x.Fundamento).HasMaxLength(2000);
            e.Property(x => x.ClaveConsultaHuella).HasMaxLength(64);
            e.HasIndex(x => new { x.Estado, x.Vence });
            e.HasOne(x => x.DocumentoEntrada).WithMany().HasForeignKey(x => x.DocumentoEntradaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.DocumentoRespuesta).WithMany().HasForeignKey(x => x.DocumentoRespuestaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Unidad).WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Asignado).WithMany().HasForeignKey(x => x.AsignadaA).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.CuentaCiudadana).WithMany().HasForeignKey(x => x.CuentaCiudadanaId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.CuentaCiudadanaId);
        });
        m.Entity<CuentaCiudadana>(e =>
        {
            e.ToTable("cuentas_ciudadanas");
            e.Property(x => x.Correo).HasMaxLength(254);
            e.Property(x => x.CedulaFirma).HasMaxLength(20);
            e.HasIndex(x => x.CedulaFirma).IsUnique();
            e.HasIndex(x => x.Correo).IsUnique();
            e.Property(x => x.NombreCompleto).HasMaxLength(200);
            e.Property(x => x.Identificacion).HasMaxLength(40);
            e.Property(x => x.Telefono).HasMaxLength(40);
            e.Property(x => x.CanalAvisoMovil).HasMaxLength(10);
            e.Property(x => x.HashContrasena).HasMaxLength(200);
            e.Property(x => x.CodigoHuella).HasMaxLength(64);
            e.Property(x => x.CodigoProposito).HasMaxLength(20);
        });
        m.Entity<SolicitudDocumento>(e =>
        {
            e.ToTable("solicitudes_documentos");
            e.HasKey(x => new { x.SolicitudId, x.DocumentoId });
            e.HasOne<SolicitudInformacion>().WithMany(s => s.Documentos).HasForeignKey(x => x.SolicitudId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Documento).WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>Control de acuerdos de órganos colegiados.</summary>
    private static void ConfigurarAcuerdos(ModelBuilder m)
    {
        m.Entity<OrganoColegiado>(e =>
        {
            e.ToTable("organos_colegiados");
            e.Property(x => x.Codigo).HasMaxLength(12);
            e.HasIndex(x => x.Codigo).IsUnique();
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Descripcion).HasMaxLength(1000);
            e.Property(x => x.Serie).HasMaxLength(60);
            e.HasOne<Unidad>().WithMany().HasForeignKey(x => x.UnidadSecretariaId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<MiembroOrgano>(e =>
        {
            e.ToTable("miembros_organo");
            e.Property(x => x.Rol).HasConversion<string>().HasMaxLength(14);
            e.HasIndex(x => new { x.OrganoId, x.UsuarioId }).IsUnique();
            e.HasIndex(x => x.UsuarioId);
            e.HasOne<OrganoColegiado>().WithMany().HasForeignKey(x => x.OrganoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<SesionOrgano>(e =>
        {
            e.ToTable("sesiones_organo");
            e.Property(x => x.Numero).HasMaxLength(20);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(14);
            e.HasIndex(x => new { x.OrganoId, x.Numero }).IsUnique();
            e.HasOne<OrganoColegiado>().WithMany().HasForeignKey(x => x.OrganoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.ActaDocumentoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<TemaAcuerdo>(e =>
        {
            e.ToTable("temas_acuerdo");
            e.Property(x => x.Nombre).HasMaxLength(100);
            e.HasIndex(x => x.Nombre).IsUnique();
        });
        m.Entity<Acuerdo>(e =>
        {
            e.ToTable("acuerdos");
            e.Property(x => x.Numero).HasMaxLength(60);
            e.HasIndex(x => x.Numero).IsUnique();
            e.Property(x => x.Articulo).HasMaxLength(20);
            e.Property(x => x.Titulo).HasMaxLength(200);
            e.Property(x => x.Texto).HasMaxLength(20000);
            e.Property(x => x.Considerandos).HasMaxLength(20000);
            e.Property(x => x.VotantesContra).HasMaxLength(500);
            e.Property(x => x.ExcepcionFirmeza).HasMaxLength(1000);
            e.Property(x => x.NivelAcceso).HasMaxLength(10);
            e.Property(x => x.UltimoAvisoAutomatico).HasMaxLength(10);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(22);
            e.Property(x => x.Aprobacion).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(18);
            e.Property(x => x.PlazoTipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Origen).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.MotivoSuspension).HasMaxLength(1000);
            e.Property(x => x.EstadoAntesDeSuspender).HasConversion<string>().HasMaxLength(18);
            e.Property(x => x.Periodicidad).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.MotivoRetiroPortal).HasMaxLength(1000);
            e.HasIndex(x => new { x.OrganoId, x.Estado });
            e.HasIndex(x => x.SesionId);
            e.HasIndex(x => x.VenceEn);
            e.HasOne<OrganoColegiado>().WithMany().HasForeignKey(x => x.OrganoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TemaAcuerdo>().WithMany().HasForeignKey(x => x.TemaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Expediente>().WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.OficioDocumentoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.CreadoPorId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<AsignacionAcuerdo>(e =>
        {
            e.ToTable("asignaciones_acuerdo");
            e.HasIndex(x => new { x.UsuarioId, x.Activa });
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unidad>().WithMany().HasForeignKey(x => x.UnidadId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<VinculoAcuerdo>(e =>
        {
            e.ToTable("vinculos_acuerdo");
            e.Property(x => x.Relacion).HasConversion<string>().HasMaxLength(14);
            e.HasIndex(x => new { x.AcuerdoId, x.DocumentoId, x.Relacion }).IsUnique();
            e.HasIndex(x => x.DocumentoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<AvanceAcuerdo>(e =>
        {
            e.ToTable("avances_acuerdo");
            e.Property(x => x.Comentario).HasMaxLength(2000);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<ProrrogaAcuerdo>(e =>
        {
            e.ToTable("prorrogas_acuerdo");
            e.Property(x => x.Motivo).HasMaxLength(1000);
            e.Property(x => x.MotivoResolucion).HasMaxLength(1000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ValidacionAcuerdo>(e =>
        {
            e.ToTable("validaciones_acuerdo");
            e.Property(x => x.Motivo).HasMaxLength(1000);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<RecordatorioAcuerdo>(e =>
        {
            e.ToTable("recordatorios_acuerdo");
            e.Property(x => x.Mensaje).HasMaxLength(2000);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(14);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<RecursoAcuerdo>(e =>
        {
            e.ToTable("recursos_acuerdo");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Recurrente).HasMaxLength(200);
            e.Property(x => x.Detalle).HasMaxLength(2000);
            e.Property(x => x.Resolucion).HasMaxLength(2000);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.ResolucionDocumentoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<RelacionAcuerdo>(e =>
        {
            e.ToTable("relaciones_acuerdo");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Nota).HasMaxLength(500);
            e.HasIndex(x => new { x.AcuerdoId, x.AnteriorId }).IsUnique();
            e.HasIndex(x => x.AnteriorId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AnteriorId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<VersionAcuerdo>(e =>
        {
            e.ToTable("versiones_acuerdo");
            e.Property(x => x.Titulo).HasMaxLength(200);
            e.Property(x => x.Texto).HasMaxLength(20000);
            e.Property(x => x.Considerandos).HasMaxLength(20000);
            e.Property(x => x.Justificacion).HasMaxLength(1000);
            e.HasIndex(x => new { x.AcuerdoId, x.Version }).IsUnique();
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<TrasladoAcuerdo>(e =>
        {
            e.ToTable("traslados_acuerdo");
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Motivo).HasMaxLength(1000);
            e.Property(x => x.MotivoResolucion).HasMaxLength(1000);
            e.HasIndex(x => x.AcuerdoId);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.DestinoId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<InformePeriodico>(e =>
        {
            e.ToTable("informes_periodicos_acuerdo");
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Comentario).HasMaxLength(2000);
            e.Property(x => x.Observacion).HasMaxLength(1000);
            e.HasIndex(x => new { x.AcuerdoId, x.Numero }).IsUnique();
            e.HasIndex(x => x.Vence);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<ImportacionActa>(e =>
        {
            e.ToTable("importaciones_acta");
            e.Property(x => x.NombreArchivo).HasMaxLength(255);
            e.Property(x => x.ModeloIa).HasMaxLength(100);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.SesionDetectada).HasMaxLength(500);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.OrganoId);
            e.HasOne<OrganoColegiado>().WithMany().HasForeignKey(x => x.OrganoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<BorradorAcuerdo>(e =>
        {
            e.ToTable("borradores_acuerdo");
            e.Property(x => x.Articulo).HasMaxLength(20);
            e.Property(x => x.Titulo).HasMaxLength(200);
            e.Property(x => x.Texto).HasMaxLength(20000);
            e.Property(x => x.Votacion).HasMaxLength(200);
            e.Property(x => x.Cita).HasMaxLength(1000);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(22);
            e.HasIndex(x => x.ImportacionId);
            e.HasOne<ImportacionActa>().WithMany().HasForeignKey(x => x.ImportacionId).OnDelete(DeleteBehavior.Cascade);
        });
    }
    /// <summary>
    /// Enum guardado como texto que tolera el valor vacío: las columnas nuevas llegan vacías a las filas que ya existían
    /// (sesiones y órganos registrados antes del módulo de actas) y se leen con el valor indicado.
    /// </summary>
    private static ValueConverter<T, string> Tolerante<T>(T vacio) where T : struct, Enum
        => new(v => v.ToString(), s => string.IsNullOrEmpty(s) ? vacio : Enum.Parse<T>(s));

    /// <summary>Sesiones, orden del día, asistencia, votaciones, actas y libro de actas legalizado.</summary>
    private static void ConfigurarActas(ModelBuilder m)
    {
        m.Entity<OrganoColegiado>(e => e.Property(x => x.ModalidadActa).HasConversion(Tolerante(ModalidadActa.TranscripcionLiteral)).HasMaxLength(22));
        m.Entity<MiembroOrgano>(e => e.Property(x => x.Cargo).HasMaxLength(80));
        m.Entity<SesionOrgano>(e =>
        {
            e.Property(x => x.Modalidad).HasConversion(Tolerante(ModalidadSesion.Presencial)).HasMaxLength(12);
            e.Property(x => x.Estado).HasConversion(Tolerante(EstadoSesionOrgano.Finalizada)).HasMaxLength(12);
            e.Property(x => x.EstadoActa).HasConversion(Tolerante(EstadoActaSesion.SinIniciar)).HasMaxLength(12);
            e.Property(x => x.Lugar).HasMaxLength(300);
            e.Property(x => x.EnlaceVirtual).HasMaxLength(500);
            e.Property(x => x.MotivoCancelacion).HasMaxLength(1000);
            e.Property(x => x.NotaCorreccion).HasMaxLength(4000);
            e.HasIndex(x => new { x.OrganoId, x.Fecha });
            e.HasOne<Expediente>().WithMany().HasForeignKey(x => x.ExpedienteId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<LibroActas>().WithMany().HasForeignKey(x => x.LibroId).OnDelete(DeleteBehavior.Restrict);
            e.OwnsOne(x => x.ActaDocx, a => Archivo(a, "acta_docx_"));
            e.OwnsOne(x => x.ActaPublica, a => Archivo(a, "acta_publica_"));
        });
        m.Entity<PuntoSesion>(e =>
        {
            e.ToTable("puntos_sesion");
            e.Property(x => x.Numero).HasMaxLength(12);
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Descripcion).HasMaxLength(4000);
            e.Property(x => x.Expositor).HasMaxLength(200);
            e.Property(x => x.Deliberacion).HasMaxLength(200000);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(22);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => new { x.SesionId, x.Orden });
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<IntervencionPunto>(e =>
        {
            e.ToTable("intervenciones_punto");
            e.Property(x => x.Orador).HasMaxLength(200);
            e.Property(x => x.Texto).HasMaxLength(50000);
            e.Property(x => x.MarcaTiempo).HasMaxLength(12);
            e.HasIndex(x => new { x.PuntoId, x.Orden });
            e.HasOne<PuntoSesion>().WithMany().HasForeignKey(x => x.PuntoId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<AsistenteSesion>(e =>
        {
            e.ToTable("asistentes_sesion");
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Cargo).HasMaxLength(120);
            e.Property(x => x.Justificacion).HasMaxLength(500);
            e.Property(x => x.Ubicacion).HasMaxLength(200);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(22);
            e.Property(x => x.Modalidad).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.SesionId);
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<VotacionSesion>(e =>
        {
            e.ToTable("votaciones_sesion");
            e.Property(x => x.Objeto).HasMaxLength(500);
            e.Property(x => x.TextoPropuesto).HasMaxLength(20000);
            e.Property(x => x.ActasAprobadas).HasMaxLength(500);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Mayoria).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Resultado).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => x.SesionId);
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PuntoSesion>().WithMany().HasForeignKey(x => x.PuntoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Acuerdo>().WithMany().HasForeignKey(x => x.AcuerdoId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<VotoSesion>(e =>
        {
            e.ToTable("votos_sesion");
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Razonamiento).HasMaxLength(10000);
            e.Property(x => x.Sentido).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => new { x.VotacionId, x.UsuarioId }).IsUnique();
            e.HasOne<VotacionSesion>().WithMany().HasForeignKey(x => x.VotacionId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ActaReunion>(e =>
        {
            e.ToTable("actas_reunion");
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.HoraInicio).HasMaxLength(5);
            e.Property(x => x.HoraFin).HasMaxLength(5);
            e.Property(x => x.Lugar).HasMaxLength(300);
            e.Property(x => x.Modalidad).HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.GrabacionNombre).HasMaxLength(200);
            e.Property(x => x.GrabacionTipo).HasMaxLength(100);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.OwnsOne(x => x.Grabacion, a => Archivo(a, "grabacion_"));
            e.HasOne(x => x.Borrador).WithMany().HasForeignKey(x => x.BorradorId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.BorradorId).IsUnique();
            e.HasIndex(x => x.Estado);
            e.HasIndex(x => x.CreadoPor);
        });
        m.Entity<ObservacionMinuta>(e =>
        {
            e.ToTable("observaciones_minuta");
            e.Property(x => x.Nombre).HasMaxLength(200);
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.TextoOriginal).HasMaxLength(8000);
            e.Property(x => x.TextoPropuesto).HasMaxLength(8000);
            e.Property(x => x.TextoAplicado).HasMaxLength(8000);
            e.Property(x => x.Motivo).HasMaxLength(2000);
            e.Property(x => x.Respuesta).HasMaxLength(2000);
            e.Property(x => x.ResueltoPorNombre).HasMaxLength(200);
            e.HasOne<ActaReunion>().WithMany().HasForeignKey(x => x.ActaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ActaId, x.Estado });
        });
        m.Entity<ParteGrabacionActa>(e =>
        {
            e.ToTable("partes_grabacion_acta");
            e.OwnsOne(x => x.Archivo, a => Archivo(a, "archivo_"));
            e.HasIndex(x => new { x.ActaId, x.Indice }).IsUnique();
        });
        m.Entity<TranscripcionSesion>(e =>
        {
            e.ToTable("transcripciones_sesion");
            e.Property(x => x.Proveedor).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasIndex(x => x.SesionId);
            e.HasIndex(x => x.Estado);
        });
        m.Entity<ObservacionActa>(e =>
        {
            e.ToTable("observaciones_acta");
            e.Property(x => x.Texto).HasMaxLength(4000);
            e.Property(x => x.Respuesta).HasMaxLength(2000);
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.SesionId);
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<DocumentoSesion>(e =>
        {
            e.ToTable("documentos_sesion");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => new { x.SesionId, x.DocumentoId, x.Tipo }).IsUnique();
            e.HasOne<SesionOrgano>().WithMany().HasForeignKey(x => x.SesionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PuntoSesion>().WithMany().HasForeignKey(x => x.PuntoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<LibroActas>(e =>
        {
            e.ToTable("libros_actas");
            e.Property(x => x.Estado).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.HuellaIndice).HasMaxLength(64);
            e.Property(x => x.Observaciones).HasMaxLength(1000);
            e.HasIndex(x => new { x.OrganoId, x.Tomo }).IsUnique();
            e.HasOne<OrganoColegiado>().WithMany().HasForeignKey(x => x.OrganoId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<AsientoLibro>(e =>
        {
            e.ToTable("asientos_libro_actas");
            e.Property(x => x.Titulo).HasMaxLength(300);
            e.Property(x => x.Huella).HasMaxLength(64);
            e.HasIndex(x => new { x.LibroId, x.Numero }).IsUnique();
            e.HasIndex(x => x.SesionId).IsUnique().HasFilter("anulado = false");
            e.HasOne<LibroActas>().WithMany().HasForeignKey(x => x.LibroId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<NotaAsiento>(e =>
        {
            e.ToTable("notas_asiento_libro");
            e.Property(x => x.Tipo).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Texto).HasMaxLength(2000);
            e.HasIndex(x => new { x.LibroId, x.AsientoNumero });
            e.HasOne<LibroActas>().WithMany().HasForeignKey(x => x.LibroId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Documento>().WithMany().HasForeignKey(x => x.DocumentoId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
