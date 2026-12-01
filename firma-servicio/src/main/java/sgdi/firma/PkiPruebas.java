package sgdi.firma;

import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.math.BigInteger;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.PublicKey;
import java.security.SecureRandom;
import java.security.cert.X509CRL;
import java.security.cert.X509Certificate;
import java.time.Duration;
import java.time.Instant;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;

import org.bouncycastle.asn1.x500.X500Name;
import org.bouncycastle.asn1.x500.X500NameBuilder;
import org.bouncycastle.asn1.x500.style.BCStyle;
import org.bouncycastle.asn1.x509.AccessDescription;
import org.bouncycastle.asn1.x509.AuthorityInformationAccess;
import org.bouncycastle.asn1.x509.BasicConstraints;
import org.bouncycastle.asn1.x509.CRLDistPoint;
import org.bouncycastle.asn1.x509.CRLNumber;
import org.bouncycastle.asn1.x509.CRLReason;
import org.bouncycastle.asn1.x509.CertificatePolicies;
import org.bouncycastle.asn1.x509.DistributionPoint;
import org.bouncycastle.asn1.x509.DistributionPointName;
import org.bouncycastle.asn1.x509.ExtendedKeyUsage;
import org.bouncycastle.asn1.x509.Extension;
import org.bouncycastle.asn1.x509.GeneralName;
import org.bouncycastle.asn1.x509.GeneralNames;
import org.bouncycastle.asn1.x509.KeyPurposeId;
import org.bouncycastle.asn1.x509.KeyUsage;
import org.bouncycastle.asn1.x509.PolicyInformation;
import org.bouncycastle.asn1.ASN1ObjectIdentifier;
import org.bouncycastle.cert.X509v2CRLBuilder;
import org.bouncycastle.cert.X509v3CertificateBuilder;
import org.bouncycastle.cert.jcajce.JcaX509CRLConverter;
import org.bouncycastle.cert.jcajce.JcaX509CertificateConverter;
import org.bouncycastle.cert.jcajce.JcaX509ExtensionUtils;
import org.bouncycastle.cert.jcajce.JcaX509v3CertificateBuilder;
import org.bouncycastle.operator.ContentSigner;
import org.bouncycastle.operator.jcajce.JcaContentSignerBuilder;

/**
 * PKI de PRUEBAS que imita la forma de la jerarquía nacional (raíz › CA de persona física, TSA, CRL), para desarrollar y
 * probar sin tarjetas reales. Nada de esto vale como firma digital certificada: la raíz no es la nacional y la política
 * usa el arco 2.999 (reservado para ejemplos). Solo se activa con SGDI_FIRMA_PRUEBAS=true.
 */
final class PkiPruebas {
    /** OID de política de PRUEBAS (arco 2.999, reservado para documentación y ejemplos; no es un OID nacional). */
    static final String POLITICA_PRUEBAS = "2.999.188.1";

    record Persona(String archivo, String cedula, String nombres, String apellidos, boolean revocada) { }

    static final List<Persona> PERSONAS = List.of(
            new Persona("ana-mora", "CPF-01-0234-0567", "ANA", "MORA SOLIS", false),
            new Persona("luis-vargas", "CPF-01-0987-0654", "LUIS", "VARGAS ROJAS", false),
            new Persona("carla-revocada", "CPF-03-0111-0222", "CARLA", "PEREZ ARIAS", true));

    private final Path carpeta;
    private final String urlBase;
    private final char[] clave;
    private final SecureRandom azar = new SecureRandom();

    X509Certificate raiz, ca, tsa;
    PrivateKey claveRaiz, claveCa, claveTsa;
    private final List<BigInteger> revocados = new ArrayList<>();

    PkiPruebas(Path carpeta, String urlBase, char[] clave) {
        this.carpeta = carpeta;
        this.urlBase = urlBase.endsWith("/") ? urlBase.substring(0, urlBase.length() - 1) : urlBase;
        this.clave = clave;
    }

    /** Crea la PKI la primera vez; después la carga. En cada inicio vuelve a emitir las CRL con fechas vigentes. */
    void preparar() throws Exception {
        Files.createDirectories(carpeta.resolve("personas"));
        Path almacen = carpeta.resolve("pki.p12");
        if (Files.exists(almacen)) cargar(almacen); else crear(almacen);
        emitirCrl();
    }

    private void cargar(Path almacen) throws Exception {
        KeyStore ks = KeyStore.getInstance("PKCS12");
        try (var in = new FileInputStream(almacen.toFile())) { ks.load(in, clave); }
        raiz = (X509Certificate) ks.getCertificate("raiz"); claveRaiz = (PrivateKey) ks.getKey("raiz", clave);
        ca = (X509Certificate) ks.getCertificate("ca"); claveCa = (PrivateKey) ks.getKey("ca", clave);
        tsa = (X509Certificate) ks.getCertificate("tsa"); claveTsa = (PrivateKey) ks.getKey("tsa", clave);
        Path lista = carpeta.resolve("revocados.txt");
        if (Files.exists(lista)) for (String l : Files.readAllLines(lista)) if (!l.isBlank()) revocados.add(new BigInteger(l.trim(), 16));
    }

    private void crear(Path almacen) throws Exception {
        Instant ahora = Instant.now().minus(Duration.ofDays(1));
        KeyPair kr = par(), kc = par(), kt = par();
        X500Name nRaiz = new X500Name("CN=CA RAIZ DE PRUEBAS SGDI, OU=SOLO PRUEBAS, O=SGDI, C=CR");
        X500Name nCa = new X500Name("CN=CA PERSONA FISICA DE PRUEBAS SGDI, OU=SOLO PRUEBAS, O=SGDI, C=CR");
        raiz = emitir(nRaiz, kr.getPublic(), nRaiz, kr.getPrivate(), null, ahora, 20, b -> {
            b.addExtension(Extension.basicConstraints, true, new BasicConstraints(true));
            b.addExtension(Extension.keyUsage, true, new KeyUsage(KeyUsage.keyCertSign | KeyUsage.cRLSign));
        });
        claveRaiz = kr.getPrivate();
        ca = emitir(nCa, kc.getPublic(), nRaiz, kr.getPrivate(), raiz, ahora, 12, b -> {
            b.addExtension(Extension.basicConstraints, true, new BasicConstraints(0));
            b.addExtension(Extension.keyUsage, true, new KeyUsage(KeyUsage.keyCertSign | KeyUsage.cRLSign));
            b.addExtension(Extension.cRLDistributionPoints, false, crlDp(urlBase + "/pki/raiz.crl"));
            b.addExtension(Extension.authorityInfoAccess, false, aia(urlBase + "/pki/raiz.cer"));
        });
        claveCa = kc.getPrivate();
        tsa = emitir(new X500Name("CN=TSA DE PRUEBAS SGDI, OU=SOLO PRUEBAS, O=SGDI, C=CR"), kt.getPublic(), nRaiz, kr.getPrivate(), raiz, ahora, 10, b -> {
            b.addExtension(Extension.keyUsage, true, new KeyUsage(KeyUsage.digitalSignature | KeyUsage.nonRepudiation));
            b.addExtension(Extension.extendedKeyUsage, true, new ExtendedKeyUsage(KeyPurposeId.id_kp_timeStamping));
            b.addExtension(Extension.cRLDistributionPoints, false, crlDp(urlBase + "/pki/raiz.crl"));
            b.addExtension(Extension.authorityInfoAccess, false, aia(urlBase + "/pki/raiz.cer"));
        });
        claveTsa = kt.getPrivate();

        KeyStore ks = KeyStore.getInstance("PKCS12");
        ks.load(null, null);
        ks.setKeyEntry("raiz", claveRaiz, clave, new java.security.cert.Certificate[] { raiz });
        ks.setKeyEntry("ca", claveCa, clave, new java.security.cert.Certificate[] { ca, raiz });
        ks.setKeyEntry("tsa", claveTsa, clave, new java.security.cert.Certificate[] { tsa, raiz });
        try (var out = new FileOutputStream(almacen.toFile())) { ks.store(out, clave); }
        Files.write(carpeta.resolve("raiz.cer"), raiz.getEncoded());
        Files.write(carpeta.resolve("ca.cer"), ca.getEncoded());
        Files.write(carpeta.resolve("tsa.cer"), tsa.getEncoded());

        // Cada persona recibe dos certificados, como en la tarjeta: autenticación (digitalSignature) y firma (nonRepudiation).
        StringBuilder rev = new StringBuilder();
        for (Persona p : PERSONAS) {
            X509Certificate firma = persona(p, kc.getPrivate(), ahora, true);
            X509Certificate aut = persona(p, kc.getPrivate(), ahora, false);
            if (p.revocada()) { revocados.add(firma.getSerialNumber()); revocados.add(aut.getSerialNumber()); rev.append(firma.getSerialNumber().toString(16)).append('\n').append(aut.getSerialNumber().toString(16)).append('\n'); }
        }
        Files.writeString(carpeta.resolve("revocados.txt"), rev.toString());
    }

    private X509Certificate persona(Persona p, PrivateKey firmaCa, Instant desde, boolean esFirma) throws Exception {
        KeyPair kp = par();
        String nombre = p.nombres() + " " + p.apellidos() + (esFirma ? " (FIRMA)" : " (AUTENTICACION)");
        X500Name sujeto = new X500NameBuilder(BCStyle.INSTANCE)
                .addRDN(BCStyle.C, "CR").addRDN(BCStyle.O, "PERSONA FISICA").addRDN(BCStyle.OU, "CIUDADANO")
                .addRDN(BCStyle.SURNAME, p.apellidos()).addRDN(BCStyle.GIVENNAME, p.nombres())
                .addRDN(BCStyle.SERIALNUMBER, p.cedula()).addRDN(BCStyle.CN, nombre).build();
        X509Certificate c = emitir(sujeto, kp.getPublic(), X500Name.getInstance(ca.getSubjectX500Principal().getEncoded()), firmaCa, ca, desde, 4, b -> {
            b.addExtension(Extension.basicConstraints, true, new BasicConstraints(false));
            if (esFirma) b.addExtension(Extension.keyUsage, true, new KeyUsage(KeyUsage.nonRepudiation));
            else {
                b.addExtension(Extension.keyUsage, true, new KeyUsage(KeyUsage.digitalSignature));
                b.addExtension(Extension.extendedKeyUsage, false, new ExtendedKeyUsage(KeyPurposeId.id_kp_clientAuth));
            }
            b.addExtension(Extension.cRLDistributionPoints, false, crlDp(urlBase + "/pki/ca.crl"));
            b.addExtension(Extension.authorityInfoAccess, false, aia(urlBase + "/pki/ca.cer"));
        });
        KeyStore ks = KeyStore.getInstance("PKCS12");
        ks.load(null, null);
        ks.setKeyEntry(p.archivo(), kp.getPrivate(), clave, new java.security.cert.Certificate[] { c, ca, raiz });
        Path destino = carpeta.resolve("personas").resolve(p.archivo() + (esFirma ? "-firma.p12" : "-autenticacion.p12"));
        try (var out = new FileOutputStream(destino.toFile())) { ks.store(out, clave); }
        return c;
    }

    /** CRL de la raíz (revoca CA o TSA si hiciera falta) y de la CA de persona física, vigentes 30 días. */
    void emitirCrl() throws Exception {
        Files.write(carpeta.resolve("raiz.crl"), crl(raiz, claveRaiz, List.of()).getEncoded());
        Files.write(carpeta.resolve("ca.crl"), crl(ca, claveCa, revocados).getEncoded());
    }

    private X509CRL crl(X509Certificate emisor, PrivateKey clave, List<BigInteger> series) throws Exception {
        Date ahora = new Date();
        X509v2CRLBuilder b = new X509v2CRLBuilder(X500Name.getInstance(emisor.getSubjectX500Principal().getEncoded()), ahora);
        b.setNextUpdate(Date.from(Instant.now().plus(Duration.ofDays(30))));
        for (BigInteger s : series) b.addCRLEntry(s, Date.from(Instant.now().minus(Duration.ofHours(12))), CRLReason.keyCompromise);
        b.addExtension(Extension.authorityKeyIdentifier, false, new JcaX509ExtensionUtils().createAuthorityKeyIdentifier(emisor));
        b.addExtension(Extension.cRLNumber, false, new CRLNumber(BigInteger.valueOf(System.currentTimeMillis())));
        return new JcaX509CRLConverter().getCRL(b.build(firmante(clave)));
    }

    interface Extensiones { void agregar(X509v3CertificateBuilder b) throws Exception; }

    private X509Certificate emitir(X500Name sujeto, PublicKey publica, X500Name emisor, PrivateKey claveEmisor, X509Certificate certEmisor,
                                   Instant desde, int anios, Extensiones ext) throws Exception {
        X509v3CertificateBuilder b = new JcaX509v3CertificateBuilder(emisor, new BigInteger(96, azar).abs().add(BigInteger.ONE),
                Date.from(desde), Date.from(desde.plus(Duration.ofDays(365L * anios))), sujeto, publica);
        JcaX509ExtensionUtils u = new JcaX509ExtensionUtils();
        b.addExtension(Extension.subjectKeyIdentifier, false, u.createSubjectKeyIdentifier(publica));
        if (certEmisor != null) b.addExtension(Extension.authorityKeyIdentifier, false, u.createAuthorityKeyIdentifier(certEmisor));
        b.addExtension(Extension.certificatePolicies, false, new CertificatePolicies(new PolicyInformation(new ASN1ObjectIdentifier(POLITICA_PRUEBAS))));
        ext.agregar(b);
        return new JcaX509CertificateConverter().getCertificate(b.build(firmante(claveEmisor)));
    }

    private static ContentSigner firmante(PrivateKey k) throws Exception { return new JcaContentSignerBuilder("SHA256withRSA").build(k); }

    private static KeyPair par() throws Exception {
        KeyPairGenerator g = KeyPairGenerator.getInstance("RSA");
        g.initialize(2048);
        return g.generateKeyPair();
    }

    private static CRLDistPoint crlDp(String url) {
        GeneralNames n = new GeneralNames(new GeneralName(GeneralName.uniformResourceIdentifier, url));
        return new CRLDistPoint(new DistributionPoint[] { new DistributionPoint(new DistributionPointName(n), null, null) });
    }

    private static AuthorityInformationAccess aia(String url) {
        return new AuthorityInformationAccess(AccessDescription.id_ad_caIssuers, new GeneralName(GeneralName.uniformResourceIdentifier, url));
    }

    Path carpeta() { return carpeta; }
}
