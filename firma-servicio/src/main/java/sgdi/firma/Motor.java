package sgdi.firma;

import java.nio.file.Files;
import java.nio.file.Path;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Comparator;
import java.util.Date;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.stream.Stream;

import eu.europa.esig.dss.alert.ExceptionOnStatusAlert;
import eu.europa.esig.dss.diagnostic.CertificateRevocationWrapper;
import eu.europa.esig.dss.diagnostic.CertificateWrapper;
import eu.europa.esig.dss.diagnostic.DiagnosticData;
import eu.europa.esig.dss.diagnostic.SignatureWrapper;
import eu.europa.esig.dss.diagnostic.TimestampWrapper;
import eu.europa.esig.dss.enumerations.DigestAlgorithm;
import eu.europa.esig.dss.enumerations.Indication;
import eu.europa.esig.dss.enumerations.SignatureAlgorithm;
import eu.europa.esig.dss.enumerations.SignatureLevel;
import eu.europa.esig.dss.jaxb.object.Message;
import eu.europa.esig.dss.model.DSSDocument;
import eu.europa.esig.dss.model.InMemoryDocument;
import eu.europa.esig.dss.model.SignatureValue;
import eu.europa.esig.dss.model.ToBeSigned;
import eu.europa.esig.dss.model.x509.CertificateToken;
import eu.europa.esig.dss.pades.PAdESSignatureParameters;
import eu.europa.esig.dss.pades.signature.PAdESService;
import eu.europa.esig.dss.service.crl.OnlineCRLSource;
import eu.europa.esig.dss.service.http.commons.CommonsDataLoader;
import eu.europa.esig.dss.service.http.commons.OCSPDataLoader;
import eu.europa.esig.dss.service.ocsp.OnlineOCSPSource;
import eu.europa.esig.dss.service.tsp.OnlineTSPSource;
import eu.europa.esig.dss.simplecertificatereport.SimpleCertificateReport;
import eu.europa.esig.dss.simplereport.SimpleReport;
import eu.europa.esig.dss.spi.DSSUtils;
import eu.europa.esig.dss.spi.validation.CommonCertificateVerifier;
import eu.europa.esig.dss.spi.x509.CommonCertificateSource;
import eu.europa.esig.dss.spi.x509.CommonTrustedCertificateSource;
import eu.europa.esig.dss.spi.x509.aia.DefaultAIASource;
import eu.europa.esig.dss.spi.x509.tsp.KeyEntityTSPSource;
import eu.europa.esig.dss.spi.x509.tsp.TSPSource;
import eu.europa.esig.dss.validation.CertificateValidator;
import eu.europa.esig.dss.validation.SignedDocumentValidator;
import eu.europa.esig.dss.validation.reports.CertificateReports;
import eu.europa.esig.dss.validation.reports.Reports;

/**
 * Operaciones de firma y validación sobre DSS. La firma es en dos pasos: el servidor calcula lo que se firma
 * (preparar), el agente del firmante lo firma con su tarjeta y el servidor arma el PAdES B-LTA (completar).
 * Las direcciones de CRL, OCSP y emisores se toman siempre de las extensiones de cada certificado.
 */
final class Motor {
    private final CommonTrustedCertificateSource anclas = new CommonTrustedCertificateSource();
    private final List<String> huellasAnclas = new ArrayList<>();
    private final CommonsDataLoader cargador = new CommonsDataLoader();
    private final OCSPDataLoader cargadorOcsp = new OCSPDataLoader();
    private final TSPSource tsp;
    private final int reservaFirma;
    private final String tsaDescripcion;

    Motor(Path carpetaAnclas, PkiPruebas pruebas, String urlTsa, int reservaFirma) throws Exception {
        this.reservaFirma = reservaFirma;
        if (Files.isDirectory(carpetaAnclas)) {
            try (Stream<Path> s = Files.list(carpetaAnclas)) {
                for (Path p : s.filter(x -> x.toString().matches("(?i).*\\.(cer|crt|der|pem)$")).sorted().toList()) agregarAncla(DSSUtils.loadCertificate(Files.readAllBytes(p)));
            }
        }
        if (pruebas != null) agregarAncla(new CertificateToken(pruebas.raiz));
        if (urlTsa != null && !urlTsa.isBlank()) {
            tsp = new OnlineTSPSource(urlTsa, cargador);
            tsaDescripcion = urlTsa;
        } else if (pruebas != null) {
            KeyEntityTSPSource k = new KeyEntityTSPSource(pruebas.claveTsa, pruebas.tsa, List.of(pruebas.tsa, pruebas.raiz));
            k.setTsaPolicy("2.999.188.2");
            tsp = k;
            tsaDescripcion = "TSA de PRUEBAS (local)";
        } else {
            tsp = null;
            tsaDescripcion = null;
        }
    }

    private void agregarAncla(CertificateToken t) {
        anclas.addCertificate(t);
        huellasAnclas.add(t.getCertificate().getSubjectX500Principal().getName() + " · SHA-256 " + hex(t.getDigest(DigestAlgorithm.SHA256)));
    }

    Map<String, Object> estado() {
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("anclas", huellasAnclas);
        m.put("tsa", tsaDescripcion);
        m.put("puedeFirmar", tsp != null && !huellasAnclas.isEmpty());
        return m;
    }

    /** Un verificador por solicitud (no es seguro compartir el que lleva los certificados adjuntos del cliente). */
    private CommonCertificateVerifier verificador(List<CertificateToken> adjuntos) {
        CommonCertificateVerifier v = new CommonCertificateVerifier();
        v.setTrustedCertSources(anclas);
        v.setCrlSource(new OnlineCRLSource(cargador));
        OnlineOCSPSource ocsp = new OnlineOCSPSource();
        ocsp.setDataLoader(cargadorOcsp);
        v.setOcspSource(ocsp);
        v.setAIASource(new DefaultAIASource(cargador));
        // Ante la duda, se cierra: sin datos de revocación no se firma en B-LT/LTA.
        v.setAlertOnMissingRevocationData(new ExceptionOnStatusAlert());
        v.setAlertOnRevokedCertificate(new ExceptionOnStatusAlert());
        if (adjuntos != null && !adjuntos.isEmpty()) {
            CommonCertificateSource s = new CommonCertificateSource();
            adjuntos.forEach(s::addCertificate);
            v.setAdjunctCertSources(s);
        }
        return v;
    }

    private PAdESSignatureParameters parametros(CertificateToken cert, List<CertificateToken> cadena, long fechaFirma, String motivo, String lugar, String nombre) {
        PAdESSignatureParameters p = new PAdESSignatureParameters();
        p.setSignatureLevel(SignatureLevel.PAdES_BASELINE_LTA);
        p.setDigestAlgorithm(DigestAlgorithm.SHA256);
        p.setSigningCertificate(cert);
        p.setCertificateChain(cadena);
        p.bLevel().setSigningDate(new Date(fechaFirma));
        if (motivo != null) p.setReason(motivo);
        if (lugar != null) p.setLocation(lugar);
        if (nombre != null) p.setSignerName(nombre);
        p.setAppName("SGDI");
        p.setContentSize(reservaFirma);
        return p;
    }

    private PAdESService servicio(List<CertificateToken> adjuntos) {
        if (tsp == null) throw new ErrorServicio(503, "No hay autoridad de sellado de tiempo configurada (SGDI_FIRMA_TSA_URL).");
        PAdESService s = new PAdESService(verificador(adjuntos));
        s.setTspSource(tsp);
        return s;
    }

    /** Paso 1: lo que el firmante debe firmar con su certificado de firma (bytes de los atributos firmados). */
    Map<String, Object> preparar(byte[] pdf, byte[] certificado, List<byte[]> cadena, long fecha, String motivo, String lugar, String nombre) {
        CertificateToken cert = DSSUtils.loadCertificate(certificado);
        List<CertificateToken> chain = cadenaDe(cert, cadena);
        ToBeSigned tbs = servicio(chain).getDataToSign(new InMemoryDocument(pdf, "documento.pdf"), parametros(cert, chain, fecha, motivo, lugar, nombre));
        return Map.of("datosAFirmar", Base64.getEncoder().encodeToString(tbs.getBytes()), "algoritmo", "RSA_SHA256");
    }

    /** Paso 2: con el valor de firma del agente arma el PAdES, pide el sello de tiempo e incrusta la validación (B-LTA). */
    Map<String, Object> completar(byte[] pdf, byte[] certificado, List<byte[]> cadena, long fecha, String motivo, String lugar, String nombre, byte[] valorFirma) {
        CertificateToken cert = DSSUtils.loadCertificate(certificado);
        List<CertificateToken> chain = cadenaDe(cert, cadena);
        DSSDocument firmado = servicio(chain).signDocument(new InMemoryDocument(pdf, "documento.pdf"), parametros(cert, chain, fecha, motivo, lugar, nombre),
                new SignatureValue(SignatureAlgorithm.RSA_SHA256, valorFirma));
        return Map.of("documento", Base64.getEncoder().encodeToString(DSSUtils.toByteArray(firmado)));
    }

    /** Re-sellado: agrega la validación del último sello y un sello de archivo nuevo (B-LTA). */
    Map<String, Object> extender(byte[] pdf) {
        PAdESSignatureParameters p = new PAdESSignatureParameters();
        p.setSignatureLevel(SignatureLevel.PAdES_BASELINE_LTA);
        p.setContentSize(reservaFirma);
        DSSDocument ext = servicio(List.of()).extendDocument(new InMemoryDocument(pdf, "documento.pdf"), p);
        return Map.of("documento", Base64.getEncoder().encodeToString(DSSUtils.toByteArray(ext)));
    }

    private static List<CertificateToken> cadenaDe(CertificateToken cert, List<byte[]> cadena) {
        List<CertificateToken> l = new ArrayList<>();
        l.add(cert);
        if (cadena != null) for (byte[] b : cadena) {
            CertificateToken t = DSSUtils.loadCertificate(b);
            if (!t.equals(cert)) l.add(t);
        }
        return l;
    }

    /** Validación de un certificado AHORA (para el ingreso): cadena, vigencia y revocación. */
    Map<String, Object> validarCertificado(byte[] certificado, List<byte[]> cadena) {
        CertificateToken cert = DSSUtils.loadCertificate(certificado);
        List<CertificateToken> chain = cadenaDe(cert, cadena);
        CommonCertificateVerifier v = verificador(chain);
        // Para el ingreso no se lanza excepción: se informa y quien llama niega el acceso.
        v.setAlertOnMissingRevocationData(new eu.europa.esig.dss.alert.SilentOnStatusAlert());
        v.setAlertOnRevokedCertificate(new eu.europa.esig.dss.alert.SilentOnStatusAlert());
        CertificateValidator cv = CertificateValidator.fromCertificate(cert);
        cv.setCertificateVerifier(v);
        CertificateReports r = cv.validate();
        SimpleCertificateReport s = r.getSimpleReport();
        String id = cert.getDSSIdAsString();
        CertificateWrapper w = r.getDiagnosticData().getUsedCertificateById(id);
        Map<String, Object> m = datosCertificado(cert.getCertificate(), w);
        Indication ind = s.getCertificateIndication(id);
        m.put("indicacion", ind == null ? "INDETERMINATE" : ind.name());
        m.put("subindicacion", s.getCertificateSubIndication(id) == null ? null : s.getCertificateSubIndication(id).name());
        m.put("errores", textos(s.getX509ValidationErrors(id)));
        return m;
    }

    private static Map<String, Object> datosCertificado(X509Certificate x, CertificateWrapper w) {
        Map<String, Object> m = new LinkedHashMap<>();
        boolean[] ku = x.getKeyUsage();
        List<String> usos = new ArrayList<>();
        if (ku != null) {
            if (ku.length > 0 && ku[0]) usos.add("digitalSignature");
            if (ku.length > 1 && ku[1]) usos.add("nonRepudiation");
        }
        m.put("usos", usos);
        m.put("sujeto", x.getSubjectX500Principal().getName());
        m.put("emisor", x.getIssuerX500Principal().getName());
        m.put("serie", x.getSerialNumber().toString(16));
        m.put("vence", x.getNotAfter().toInstant().toString());
        m.put("inicio", x.getNotBefore().toInstant().toString());
        if (w != null) {
            m.put("nombreComun", w.getCommonName());
            m.put("numeroSerieSujeto", w.getSubjectSerialNumber());
            m.put("nombres", w.getGivenName());
            m.put("apellidos", w.getSurname());
            m.put("confiable", w.isTrustedListReached() || cadenaConfiable(w));
            List<CertificateRevocationWrapper> rev = w.getCertificateRevocationData();
            m.put("revocacion", rev == null || rev.isEmpty() ? "DESCONOCIDA" : rev.stream().anyMatch(CertificateRevocationWrapper::isRevoked) ? "REVOCADO" : "VIGENTE");
        }
        return m;
    }

    private static boolean cadenaConfiable(CertificateWrapper w) {
        if (w.isTrusted()) return true;
        List<CertificateWrapper> c = w.getCertificateChain();
        return c != null && c.stream().anyMatch(CertificateWrapper::isTrusted);
    }

    /** Valida todas las firmas de un PDF con la política de validación (por omisión, la de DSS; configurable). */
    Map<String, Object> validar(byte[] pdf, Path politica) throws Exception {
        SignedDocumentValidator v = SignedDocumentValidator.fromDocument(new InMemoryDocument(pdf, "documento.pdf"));
        CommonCertificateVerifier cv = verificador(List.of());
        cv.setAlertOnMissingRevocationData(new eu.europa.esig.dss.alert.SilentOnStatusAlert());
        cv.setAlertOnRevokedCertificate(new eu.europa.esig.dss.alert.SilentOnStatusAlert());
        v.setCertificateVerifier(cv);
        Reports r = politica != null && Files.exists(politica) ? v.validateDocument(politica.toFile()) : v.validateDocument();
        SimpleReport s = r.getSimpleReport();
        DiagnosticData dd = r.getDiagnosticData();
        List<Map<String, Object>> firmas = new ArrayList<>();
        for (String id : s.getSignatureIdList()) {
            SignatureWrapper sw = dd.getSignatureById(id);
            Map<String, Object> f = new LinkedHashMap<>();
            f.put("id", id);
            f.put("indicacion", s.getIndication(id) == null ? "INDETERMINATE" : s.getIndication(id).name());
            f.put("subindicacion", s.getSubIndication(id) == null ? null : s.getSubIndication(id).name());
            f.put("firmadoPor", s.getSignedBy(id));
            f.put("fechaFirma", fecha(s.getBestSignatureTime(id)));
            f.put("fechaDeclarada", fecha(s.getSigningTime(id)));
            f.put("nivel", s.getSignatureFormat(id) == null ? null : s.getSignatureFormat(id).name());
            f.put("errores", textos(s.getAdESValidationErrors(id)));
            f.put("advertencias", textos(s.getAdESValidationWarnings(id)));
            CertificateWrapper c = sw == null ? null : sw.getSigningCertificate();
            if (c != null) {
                f.put("nombreComun", c.getCommonName());
                f.put("numeroSerieSujeto", c.getSubjectSerialNumber());
                f.put("certificadoVence", fecha(c.getNotAfter()));
                f.put("usos", c.getKeyUsages().stream().map(Enum::name).toList());
            }
            List<Map<String, Object>> sellos = new ArrayList<>();
            if (sw != null) for (TimestampWrapper t : sw.getTimestampList()) sellos.add(sello(t));
            f.put("sellos", sellos);
            firmas.add(f);
        }
        // El sello que hay que renovar es el más reciente: su certificado de TSA marca el plazo para volver a sellar.
        TimestampWrapper ultimo = dd.getTimestampList().stream().max(Comparator.comparing(TimestampWrapper::getProductionTime)).orElse(null);
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("firmas", firmas);
        m.put("ultimoSello", ultimo == null ? null : sello(ultimo));
        return m;
    }

    private static Map<String, Object> sello(TimestampWrapper t) {
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("tipo", t.getType() == null ? null : t.getType().name());
        m.put("fecha", fecha(t.getProductionTime()));
        CertificateWrapper c = t.getSigningCertificate();
        m.put("tsa", c == null ? null : c.getCommonName());
        m.put("vence", c == null ? null : fecha(c.getNotAfter()));
        return m;
    }

    private static List<String> textos(List<Message> l) { return l == null ? List.of() : l.stream().map(Message::getValue).toList(); }
    private static String fecha(Date d) { return d == null ? null : d.toInstant().toString(); }
    private static String hex(byte[] b) { StringBuilder s = new StringBuilder(); for (byte x : b) s.append(String.format("%02X", x)); return s.toString(); }

    static final class ErrorServicio extends RuntimeException {
        final int estado;
        ErrorServicio(int estado, String mensaje) { super(mensaje); this.estado = estado; }
    }
}
