package sgdi.firma;

import eu.europa.esig.dss.model.DSSException;
import eu.europa.esig.dss.service.http.commons.CommonsDataLoader;
import eu.europa.esig.dss.service.http.commons.OCSPDataLoader;

import java.net.URI;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Lista de hosts a los que el servicio puede conectarse para descargar emisores (AIA), CRL, OCSP y sellos de tiempo.
 * Las direcciones vienen dentro de los certificados, y en la verificación pública cualquiera puede subir un documento
 * con un certificado que apunte a la red interna: sin esta lista el servicio haría solicitudes a donde el atacante
 * quisiera (SSRF). Por defecto, solo la jerarquía nacional de Costa Rica; se amplía con SGDI_FIRMA_HOSTS.
 */
final class HostsPermitidos {
    private static final List<String> SUFIJOS = new ArrayList<>();

    static {
        String v = System.getenv("SGDI_FIRMA_HOSTS");
        for (String s : (v == null || v.isBlank() ? "sinpe.fi.cr,firmadigital.go.cr,bccr.fi.cr" : v).split(",")) agregar(s);
    }

    private HostsPermitidos() { }

    static synchronized void agregar(String hostOSufijo) {
        if (hostOSufijo == null) return;
        String s = hostOSufijo.trim().toLowerCase(Locale.ROOT);
        if (s.startsWith("*.")) s = s.substring(2);
        if (!s.isEmpty() && !SUFIJOS.contains(s)) SUFIJOS.add(s);
    }

    static void agregarDeUrl(String url) {
        try { agregar(URI.create(url).getHost()); } catch (IllegalArgumentException e) { /* sin host */ }
    }

    static synchronized List<String> lista() { return List.copyOf(SUFIJOS); }

    static void comprobar(String url) {
        String host;
        try {
            URI u = URI.create(url);
            if (!"http".equalsIgnoreCase(u.getScheme()) && !"https".equalsIgnoreCase(u.getScheme())) throw new DSSException("Esquema no permitido: " + u.getScheme());
            host = u.getHost() == null ? "" : u.getHost().toLowerCase(Locale.ROOT);
        } catch (IllegalArgumentException e) {
            throw new DSSException("Dirección no válida en el certificado.");
        }
        synchronized (HostsPermitidos.class) {
            for (String s : SUFIJOS) if (host.equals(s) || host.endsWith("." + s)) return;
        }
        throw new DSSException("Host no permitido para descargas de certificados o revocación: " + host);
    }

    /** Cargador HTTP para AIA y CRL (y TSA) que solo se conecta a los hosts permitidos. */
    static final class Cargador extends CommonsDataLoader {
        @Override public byte[] get(String url) { comprobar(url); return super.get(url); }
        @Override public byte[] post(String url, byte[] contenido) { comprobar(url); return super.post(url, contenido); }
    }

    /** Cargador de OCSP restringido a los hosts permitidos. */
    static final class CargadorOcsp extends OCSPDataLoader {
        @Override public byte[] get(String url) { comprobar(url); return super.get(url); }
        @Override public byte[] post(String url, byte[] contenido) { comprobar(url); return super.post(url, contenido); }
    }
}
